using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Masters.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Services;

public enum SalesLineRule
{
    /// <summary>Every line names a material that can be sold, or a service (quotes, sales orders).</summary>
    Items = 1,

    /// <summary>A line may be a description only (the scope of a customer's PO).</summary>
    FreeText = 2,

    /// <summary>Materials only (delivery challans).</summary>
    Goods = 3,
}

/// <summary>
/// Checks the parties and lines of a quote, order or challan, copies the customer's details to it and works out its
/// discounts, taxes and totals. The same rules as an invoice, so a quote and the invoice made from it agree.
/// </summary>
public sealed class SalesPricing(PlatformDbContext db, IAccessControl access, TaxCalculator taxes)
{
    /// <summary>Writes the request to the document when it and everything already in <paramref name="v"/> is valid.</summary>
    public async Task ApplyAsync<TLine, TTax>(SalesDocument doc, List<TLine> lines, List<TTax> taxLines, ISalesHeader r, DateOnly date,
        SalesLineRule rule, Validator v, CancellationToken ct)
        where TLine : SalesDocumentLine, new()
        where TTax : SalesDocumentTax, new()
    {
        v.MaxLength("remarks", r.Remarks, 1000).MaxLength("terms", r.Terms, 2000).MaxLength("placeOfSupply", r.PlaceOfSupply, 100);
        if (r.ShippingAddress is { } to)
        {
            v.MaxLength("shippingAddress.line1", to.Line1, 200).MaxLength("shippingAddress.line2", to.Line2, 200).MaxLength("shippingAddress.city", to.City, 100)
                .MaxLength("shippingAddress.state", to.State, 100).MaxLength("shippingAddress.postalCode", to.PostalCode, 20).MaxLength("shippingAddress.country", to.Country, 2);
        }

        var company = await db.Set<Company>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == r.CompanyId, ct);
        if (company is null || !await access.CanAccessCompanyAsync(company.Id, ct))
        {
            v.Add("companyId", "Unknown company.");
            company = null;
        }

        Branch? branch = null;
        if (r.BranchId is { } branchId)
        {
            branch = await db.Set<Branch>().AsNoTracking().SingleOrDefaultAsync(b => b.Id == branchId && b.CompanyId == r.CompanyId, ct);
            if (branch is null) v.Add("branchId", "Unknown branch for this company.");
        }

        var customer = await db.Set<Customer>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == r.CustomerId, ct);
        if (customer is null) v.Add("customerId", "Unknown customer.");
        else if (customer.Status != RecordStatus.Active && doc.CustomerId != customer.Id) v.Add("customerId", "This customer is inactive.");

        if (r.ProjectId is { } projectId && !await db.Set<Project>().AnyAsync(p => p.Id == projectId && p.CompanyId == r.CompanyId, ct))
            v.Add("projectId", "Unknown project for this company.");

        var newLines = await LinesAsync<TLine>(r.Lines ?? [], rule, v, ct);
        if (!v.IsValid) return;

        doc.CompanyId = company!.Id;
        doc.BranchId = branch?.Id;
        doc.CustomerId = customer!.Id;
        doc.ProjectId = r.ProjectId;
        doc.CustomerName = customer.LegalName;
        doc.CustomerTaxNo = customer.TaxRegistrationNo;
        Copy(customer.BillingAddress, doc.BillingAddress);
        if (r.ShippingAddress is { } s)
            Copy(new Address { Line1 = Clean(s.Line1), Line2 = Clean(s.Line2), City = Clean(s.City), State = Clean(s.State), PostalCode = Clean(s.PostalCode), Country = Clean(s.Country) }, doc.ShippingAddress);
        else
            Copy(HasContent(customer.ShippingAddress) ? customer.ShippingAddress : customer.BillingAddress, doc.ShippingAddress);
        doc.PlaceOfSupply = Clean(r.PlaceOfSupply) ?? customer.BillingAddress.State;
        doc.SupplyType = TaxCalculator.DetermineSupplyType(branch?.Address.State ?? company.Address.State, doc.PlaceOfSupply);
        doc.Remarks = Clean(r.Remarks);
        doc.Terms = Clean(r.Terms);

        if (db.Entry(doc).State == EntityState.Detached) db.Add(doc);
        db.RemoveRange(lines);
        lines.Clear();
        db.RemoveRange(taxLines);
        taxLines.Clear();
        foreach (var line in newLines)
        {
            line.DocumentId = doc.Id;
            var gross = TaxCalculator.Round(line.Quantity * line.Rate);
            line.DiscountAmount = TaxCalculator.Round(gross * line.DiscountPercent / 100m);
            line.TaxableAmount = gross - line.DiscountAmount;
        }

        var result = await taxes.CalculateAsync(date, doc.SupplyType, TaxApplicability.Sales,
            newLines.Select(l => new TaxLineInput(l.LineNo, l.TaxableAmount, l.TaxCategoryId)).ToList(), [], ct);
        foreach (var line in newLines)
        {
            line.TaxAmount = result.Additions.Where(a => a.LineNo == line.LineNo).Sum(a => a.Amount);
            line.LineTotal = line.TaxableAmount + line.TaxAmount;
            lines.Add(line);
            db.Add(line);
        }

        foreach (var a in result.Additions)
        {
            var tax = new TTax
            {
                DocumentId = doc.Id, LineNo = a.LineNo, TaxId = a.TaxId, Code = a.Code, Name = a.Name, Rate = a.Rate, BaseAmount = a.BaseAmount, Amount = a.Amount,
            };
            taxLines.Add(tax);
            db.Add(tax);
        }

        doc.Subtotal = newLines.Sum(l => l.TaxableAmount + l.DiscountAmount);
        doc.DiscountTotal = newLines.Sum(l => l.DiscountAmount);
        doc.TaxableTotal = newLines.Sum(l => l.TaxableAmount);
        doc.AdditionTotal = result.TotalAdditions;
        doc.GrossTotal = doc.TaxableTotal + doc.AdditionTotal;
    }

    private async Task<List<TLine>> LinesAsync<TLine>(List<SalesLineRequest> requests, SalesLineRule rule, Validator v, CancellationToken ct)
        where TLine : SalesDocumentLine, new()
    {
        if (requests.Count == 0 && rule != SalesLineRule.FreeText) v.Add("lines", "Add at least one line.");
        var materialIds = requests.Where(l => l.MaterialId != null).Select(l => l.MaterialId!.Value).ToList();
        var serviceIds = requests.Where(l => l.ServiceId != null).Select(l => l.ServiceId!.Value).ToList();
        var uomIds = requests.Where(l => l.UomId != null).Select(l => l.UomId!.Value).ToList();
        var materials = await db.Set<Material>().AsNoTracking().Where(m => materialIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        var services = await db.Set<Service>().AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var uoms = (await db.Set<Uom>().AsNoTracking().Where(u => uomIds.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct)).ToHashSet();

        var lines = new List<TLine>();
        for (var i = 0; i < requests.Count; i++)
        {
            var l = requests[i];
            var f = $"lines[{i}]";
            Material? m = null;
            Service? s = null;
            if (l.MaterialId is { } materialId && !materials.TryGetValue(materialId, out m)) v.Add($"{f}.materialId", "Unknown material.");
            if (l.ServiceId is { } serviceId && !services.TryGetValue(serviceId, out s)) v.Add($"{f}.serviceId", "Unknown service.");
            if (l.UomId is { } uom && !uoms.Contains(uom)) v.Add($"{f}.uomId", "Unknown unit.");
            if (rule == SalesLineRule.Goods && l.MaterialId is null) v.Add($"{f}.materialId", "Pick a material. A challan is for goods only.");
            if (rule == SalesLineRule.Items && l.MaterialId is null && l.ServiceId is null) v.Add($"{f}.item", "Pick a material or service.");
            if (rule != SalesLineRule.Goods && m is { } sold && (!sold.CanSell || sold.Status != RecordStatus.Active)) v.Add($"{f}.materialId", $"{sold.Code} cannot be sold.");
            if (s is { } service && service.Status != RecordStatus.Active) v.Add($"{f}.serviceId", $"{service.Code} is inactive.");

            var description = Clean(l.Description) ?? m?.Name ?? s?.Name;
            v.Required($"{f}.description", description, 500)
                .Must(l.Quantity > 0, $"{f}.quantity", "Must be greater than zero.")
                .Must(l.Rate >= 0, $"{f}.rate", "Cannot be negative.")
                .Must(l.DiscountPercent is null or (>= 0 and <= 100), $"{f}.discountPercent", "Must be between 0 and 100.");
            lines.Add(new TLine
            {
                LineNo = i + 1, MaterialId = l.MaterialId, ServiceId = l.MaterialId is null ? l.ServiceId : null, Description = description ?? "",
                HsnSac = m?.HsnCode ?? s?.SacCode, UomId = l.UomId ?? m?.BaseUomId ?? s?.DefaultUomId, Quantity = l.Quantity, Rate = l.Rate,
                DiscountPercent = l.DiscountPercent ?? 0, TaxCategoryId = l.TaxCategoryId ?? m?.TaxCategoryId ?? s?.TaxCategoryId,
            });
        }

        return lines;
    }

    /// <summary>Fills the shared part of a document's response from an entity loaded with its lines, units, taxes, customer and project.</summary>
    public async Task<T> ToDtoAsync<T>(T dto, SalesDocument d, IEnumerable<SalesDocumentLine> lines, IEnumerable<SalesDocumentTax> taxLines, CancellationToken ct)
        where T : SalesDocumentDto
    {
        var party = await PartyDetails.CustomerAsync(db, d.CustomerId, ct);
        return dto with
        {
            Id = d.Id, CompanyId = d.CompanyId, BranchId = d.BranchId, CustomerId = d.CustomerId, CustomerCode = d.Customer!.Code, CustomerName = d.CustomerName,
            ProjectId = d.ProjectId, ProjectCode = d.Project?.Code, ShippingAddress = Model(d.ShippingAddress), PlaceOfSupply = d.PlaceOfSupply, SupplyType = d.SupplyType,
            Subtotal = d.Subtotal, DiscountTotal = d.DiscountTotal, TaxableTotal = d.TaxableTotal, AdditionTotal = d.AdditionTotal, GrossTotal = d.GrossTotal,
            Remarks = d.Remarks, Terms = d.Terms, RowVersion = d.RowVersion,
            Lines = lines.OrderBy(l => l.LineNo).Select(l => new SalesLineDto(l.LineNo,
                l.MaterialId is not null ? InvoiceItemKind.Material : l.ServiceId is not null ? InvoiceItemKind.Service : null, l.MaterialId, l.ServiceId, l.Description,
                l.HsnSac, l.UomId, l.Uom?.Code, l.Quantity, l.Rate, l.DiscountPercent, l.DiscountAmount, l.TaxableAmount, l.TaxCategoryId, l.TaxAmount, l.LineTotal)).ToList(),
            TaxLines = taxLines.OrderBy(t => t.LineNo).ThenBy(t => t.Code)
                .Select(t => new InvoiceTaxLineDto(t.LineNo, TaxLineKind.Addition, t.TaxId, t.Code, t.Name, t.Rate, t.BaseAmount, t.Amount)).ToList(),
            Customer = party is null ? null : party with
            {
                Name = d.CustomerName, TaxRegistrationNo = d.CustomerTaxNo, Address = Model(d.BillingAddress), ShippingAddress = Model(d.ShippingAddress),
            },
        };
    }

    public static AddressModel Model(Address a) => new(a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.Country);

    public static bool HasContent(Address a) => !string.IsNullOrWhiteSpace($"{a.Line1}{a.Line2}{a.City}{a.PostalCode}");

    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public static void Copy(Address from, Address to)
    {
        to.Line1 = from.Line1;
        to.Line2 = from.Line2;
        to.City = from.City;
        to.State = from.State;
        to.PostalCode = from.PostalCode;
        to.Country = from.Country;
    }
}
