using System.Linq.Expressions;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Endpoints;

/// <summary>E-way bills: prepare the details, download the portal's upload file, then record the number the portal gives.</summary>
internal static partial class EwayBillEndpoints
{
    private static readonly string[] CanView = [Permissions.Sales.View, Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage];
    private static readonly string[] CanManage = [Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage];

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/eway-bills").WithTags("E-way bills");
        group.MapGet("/", ListAsync).RequirePermission(CanView);
        group.MapGet("/sources", SourcesAsync).RequirePermission(CanView);
        group.MapGet("/purposes", () => EwayBillRules.SubSupplyTypes.Select(t => new { Id = t.Key, Name = t.Value })).RequirePermission(CanView);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
            await LoadAsync(db, access, id, ct) is { } bill ? Results.Ok(await DetailAsync(bill, db, clock, ct)) : Results.NotFound()).RequirePermission(CanView);
        group.MapPost("/", (EwayBillRequest r, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct) => SaveAsync(null, r, db, access, clock, ct))
            .RequirePermission(CanManage);
        group.MapPut("/{id:guid}", (Guid id, EwayBillRequest r, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
            SaveAsync(id, r, db, access, clock, ct)).RequirePermission(CanManage);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var bill = await LoadAsync(db, access, id, ct);
            if (bill is null) return Results.NotFound();
            Require(bill.Status == EwayBillStatus.Draft, "Only drafts can be deleted. Cancel the e-way bill instead.");
            db.Remove(bill);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(CanManage);

        group.MapGet("/{id:guid}/file", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var bill = await LoadAsync(db, access, id, ct);
            if (bill is null) return Results.NotFound();
            var doc = await DocumentAsync(bill.InvoiceId, bill.ChallanId, db, ct);
            var missing = EwayBillRules.Missing(bill, doc);
            Require(missing.Count == 0, $"Some details are missing: {string.Join(" ", missing)}");
            return Results.File(JsonSerializer.SerializeToUtf8Bytes(EwayBillRules.PortalFile(bill, doc), JsonSerializerOptions.Default), "application/json",
                $"eway-{NotFileName().Replace(doc.Number, "-")}.json");
        }).RequirePermission(CanManage);

        // Also corrects a number typed wrongly, or a validity extended on the portal.
        group.MapPost("/{id:guid}/number", async (Guid id, EwayBillNumberRequest r, PlatformDbContext db, IAccessControl access, IAuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            var bill = await LoadAsync(db, access, id, ct);
            if (bill is null) return Results.NotFound();
            Concurrency.Expect(db, bill, r.RowVersion);
            Require(bill.Status != EwayBillStatus.Cancelled, "This e-way bill is cancelled.");
            var number = r.EwayBillNo?.Replace(" ", "") ?? "";
            var doc = await DocumentAsync(bill.InvoiceId, bill.ChallanId, db, ct);
            var v = new Validator().Must(TwelveDigits().IsMatch(number), "ewayBillNo", "Enter the 12-digit number from the portal.")
                .Must(r.GeneratedOn >= doc.Date, "generatedOn", "Must be on or after the document date.")
                .Must(r.ValidUntil is null || r.ValidUntil >= r.GeneratedOn, "validUntil", "Must be on or after the generated date.");
            if (await db.Set<EwayBill>().AnyAsync(e => e.EwayBillNo == number && e.Id != id, ct)) v.Add("ewayBillNo", "Another e-way bill has this number.");
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            bill.EwayBillNo = number;
            bill.GeneratedOn = r.GeneratedOn;
            bill.ValidUntil = r.ValidUntil ?? EwayBillRules.ValidUntil(r.GeneratedOn, bill.DistanceKm, bill.OverDimensional);
            bill.Status = EwayBillStatus.Generated;
            audit.Record("EwayBill", bill.Id, "GENERATED", number);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await DetailAsync(bill, db, clock, ct));
        }).RequirePermission(CanManage);

        group.MapPost("/{id:guid}/cancel", async (Guid id, ActionRequest? r, PlatformDbContext db, IAccessControl access, IAuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            var bill = await LoadAsync(db, access, id, ct);
            if (bill is null) return Results.NotFound();
            Concurrency.Expect(db, bill, r?.RowVersion);
            Require(bill.Status == EwayBillStatus.Generated, "Only a generated e-way bill can be cancelled.");
            Require(SalesPricing.Clean(r?.Remarks) is { Length: <= 500 }, "Give a reason, up to 500 characters.", "remarks");
            bill.Status = EwayBillStatus.Cancelled;
            bill.CancelReason = r!.Remarks!.Trim();
            audit.Record("EwayBill", bill.Id, AuditActions.Cancel, bill.CancelReason);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await DetailAsync(bill, db, clock, ct));
        }).RequirePermission(CanManage);
    }

    /// <summary>The live e-way bill of a document, for the document's own page.</summary>
    public static Task<LinkedDocumentDto?> LinkAsync(PlatformDbContext db, Expression<Func<EwayBill, bool>> of, CancellationToken ct) =>
        db.Set<EwayBill>().AsNoTracking().Where(of).Where(e => e.Status != EwayBillStatus.Cancelled)
            .Select(e => new LinkedDocumentDto(e.Id, e.EwayBillNo, e.GeneratedOn, (int)e.Status)).FirstOrDefaultAsync(ct);

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private static async Task<EwayBill?> LoadAsync(PlatformDbContext db, IAccessControl access, Guid id, CancellationToken ct) =>
        await db.Set<EwayBill>().Include(e => e.Company).SingleOrDefaultAsync(e => e.Id == id, ct) is { } bill && await access.CanAccessCompanyAsync(bill.CompanyId, ct) ? bill : null;

    private static async Task<IResult> ListAsync([AsParameters] PageQuery page, EwayBillStatus? status, DateOnly? from, DateOnly? to, string? sort, bool? desc, Guid[]? ids,
        string? format, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct)
    {
        var today = Today(clock);
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        var q = db.Set<EwayBill>().AsNoTracking();
        if (allowed is not null) q = q.Where(e => allowed.Contains(e.CompanyId));
        if (status is EwayBillStatus.Expired) q = q.Where(e => e.Status == EwayBillStatus.Generated && e.ValidUntil < today);
        else if (status is EwayBillStatus.Generated) q = q.Where(e => e.Status == EwayBillStatus.Generated && e.ValidUntil >= today);
        else if (status is not null) q = q.Where(e => e.Status == status);
        if (from is not null) q = q.Where(e => (e.Invoice != null ? e.Invoice.InvoiceDate : e.Challan!.ChallanDate) >= from);
        if (to is not null) q = q.Where(e => (e.Invoice != null ? e.Invoice.InvoiceDate : e.Challan!.ChallanDate) <= to);
        if (ids is { Length: > 0 }) q = q.Where(e => ids.Contains(e.Id));
        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            var term = $"%{page.Search.Trim()}%";
            q = q.Where(e => EF.Functions.ILike(e.EwayBillNo ?? "", term) || EF.Functions.ILike(e.VehicleNo ?? "", term)
                || EF.Functions.ILike((e.Invoice != null ? e.Invoice.InvoiceNo : e.Challan!.ChallanNo) ?? "", term)
                || EF.Functions.ILike(e.Invoice != null ? e.Invoice.CustomerName : e.Challan!.CustomerName, term));
        }

        var rows = (sort switch
        {
            "number" => q.Sorted(e => e.EwayBillNo, desc),
            "customer" => q.Sorted(e => e.Invoice != null ? e.Invoice.CustomerName : e.Challan!.CustomerName, desc),
            "amount" => q.Sorted(e => e.Invoice != null ? e.Invoice.GrossTotal : e.Challan!.GrossTotal, desc),
            "validUntil" => q.Sorted(e => e.ValidUntil, desc),
            "created" => q.Sorted(e => e.CreatedAt, desc),
            _ => q.Sorted(e => e.Invoice != null ? e.Invoice.InvoiceDate : e.Challan!.ChallanDate, desc ?? true),
        }).Select(e => new EwayBillSummaryDto(e.Id, (e.Invoice != null ? e.Invoice.InvoiceNo : e.Challan!.ChallanNo)!,
            e.Invoice != null ? e.Invoice.InvoiceDate : e.Challan!.ChallanDate, e.Invoice != null ? e.Invoice.CustomerName : e.Challan!.CustomerName, e.EwayBillNo,
            e.GeneratedOn, e.ValidUntil, e.VehicleNo, e.Invoice != null ? e.Invoice.GrossTotal : e.Challan!.GrossTotal,
            e.Status == EwayBillStatus.Generated && e.ValidUntil < today ? EwayBillStatus.Expired : e.Status));
        return format is null ? Results.Ok(await rows.ToPagedAsync(page, ct)) : await rows.ExportAsync(format, "eway-bills", ct);
    }

    /// <summary>
    /// Posted invoices and issued challans with goods and no e-way bill, newest first. With <paramref name="due"/>, only
    /// those above the value that needs one. An invoice made from challans moved its goods on those challans.
    /// </summary>
    private static async Task<IResult> SourcesAsync(bool? due, string? search, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct)
    {
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        var oldest = Today(clock).AddDays(-EwayBillRules.MaxDocumentAgeDays);
        var least = due == true ? EwayBillRules.Threshold : -1;
        var term = $"%{search?.Trim()}%";
        var live = db.Set<EwayBill>().Where(e => e.Status != EwayBillStatus.Cancelled);
        var invoices = db.Set<Invoice>().AsNoTracking().Where(i => i.InvoiceDate >= oldest && i.GrossTotal > least
            && (i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.PartiallyPaid || i.Status == InvoiceStatus.Paid)
            && i.Lines.Any(l => l.MaterialId != null) && !live.Any(e => e.InvoiceId == i.Id) && !db.Set<DeliveryChallan>().Any(c => c.InvoiceId == i.Id)
            && (EF.Functions.ILike(i.InvoiceNo!, term) || EF.Functions.ILike(i.CustomerName, term)));
        var challans = db.Set<DeliveryChallan>().AsNoTracking().Where(c => c.ChallanDate >= oldest && c.GrossTotal > least
            && (c.Status == ChallanStatus.Issued || c.Status == ChallanStatus.Delivered) && !live.Any(e => e.ChallanId == c.Id)
            && (EF.Functions.ILike(c.ChallanNo!, term) || EF.Functions.ILike(c.CustomerName, term)));
        if (allowed is not null)
        {
            invoices = invoices.Where(i => allowed.Contains(i.CompanyId));
            challans = challans.Where(c => allowed.Contains(c.CompanyId));
        }

        var total = await invoices.CountAsync(ct) + await challans.CountAsync(ct);
        var rows = await invoices.OrderByDescending(i => i.InvoiceDate).Take(50)
            .Select(i => new EwayBillSourceDto(i.Id, null, i.InvoiceNo!, i.InvoiceDate, i.CustomerName, i.GrossTotal)).ToListAsync(ct);
        rows.AddRange(await challans.OrderByDescending(c => c.ChallanDate).Take(50)
            .Select(c => new EwayBillSourceDto(null, c.Id, c.ChallanNo!, c.ChallanDate, c.CustomerName, c.GrossTotal)).ToListAsync(ct));
        return Results.Ok(new { Total = total, Items = rows.OrderByDescending(r => r.DocumentDate).Take(50) });
    }

    private static async Task<IResult> SaveAsync(Guid? id, EwayBillRequest r, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct)
    {
        var bill = id is { } existing ? await LoadAsync(db, access, existing, ct) : new EwayBill();
        if (bill is null) return Results.NotFound();
        if (id is not null) Concurrency.Expect(db, bill, r.RowVersion);
        var v = new Validator().MaxLength("subSupplyDescription", r.SubSupplyDescription, 20).MaxLength("transporterId", r.TransporterId, 15)
            .MaxLength("transporterName", r.TransporterName, 100).MaxLength("vehicleNo", r.VehicleNo, 15).MaxLength("transportDocNo", r.TransportDocNo, 15)
            .Must(r.SubSupplyType is null || EwayBillRules.SubSupplyTypes.ContainsKey(r.SubSupplyType.Value), "subSupplyType", "Pick a purpose.")
            .Must(r.TransportMode is null || Enum.IsDefined(r.TransportMode.Value), "transportMode", "Pick a transport mode.")
            .Must(r.DistanceKm is >= 0 and <= 4000, "distanceKm", "Must be 0 to 4,000 km.");
        foreach (var (name, a) in new[] { ("dispatchAddress", r.DispatchAddress), ("deliveryAddress", r.DeliveryAddress) })
        {
            v.MaxLength($"{name}.line1", a?.Line1, 200).MaxLength($"{name}.line2", a?.Line2, 200).MaxLength($"{name}.city", a?.City, 100).MaxLength($"{name}.state", a?.State, 100)
                .MaxLength($"{name}.postalCode", a?.PostalCode, 20).MaxLength($"{name}.country", a?.Country, 2);
        }

        if (!v.IsValid) return Results.ValidationProblem(v.Errors);
        Require(bill.Status == EwayBillStatus.Draft, "The number is already recorded. Change the vehicle or addresses on the portal.");
        if (id is null)
        {
            Require((r.InvoiceId is null) != (r.ChallanId is null), "Pick the invoice or challan.", "document");
            var source = r.InvoiceId is not null
                ? await db.Set<Invoice>().Where(i => i.Id == r.InvoiceId).Select(i => new { i.CompanyId, i.BranchId, i.CustomerId, Challan = (DeliveryChallan?)null,
                    Ready = i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.PartiallyPaid || i.Status == InvoiceStatus.Paid }).SingleOrDefaultAsync(ct)
                : await db.Set<DeliveryChallan>().Where(c => c.Id == r.ChallanId).Select(c => new { c.CompanyId, c.BranchId, c.CustomerId, Challan = (DeliveryChallan?)c,
                    Ready = c.Status == ChallanStatus.Issued || c.Status == ChallanStatus.Delivered }).SingleOrDefaultAsync(ct);
            if (source is null || !await access.CanAccessCompanyAsync(source.CompanyId, ct)) return Results.NotFound();
            Require(source.Ready, r.InvoiceId is not null ? "Post the invoice first." : "Issue the challan first.");
            Require(!await db.Set<EwayBill>().AnyAsync(e => (r.InvoiceId != null ? e.InvoiceId == r.InvoiceId : e.ChallanId == r.ChallanId) && e.Status != EwayBillStatus.Cancelled, ct),
                "This document already has an e-way bill.");
            bill.CompanyId = source.CompanyId;
            bill.InvoiceId = r.InvoiceId;
            bill.ChallanId = r.ChallanId;

            // Start from what the documents already say; the page then shows it for checking.
            var company = await db.Set<Company>().AsNoTracking().SingleAsync(c => c.Id == source.CompanyId, ct);
            var branch = await db.Set<Branch>().AsNoTracking().SingleOrDefaultAsync(b => b.Id == source.BranchId, ct);
            SalesPricing.Copy(branch is not null && branch.Address.PostalCode is not null ? branch.Address : company.Address, bill.DispatchAddress);
            bill.DispatchAddress.State ??= company.Address.State;
            if (source.Challan is { } challan)
            {
                SalesPricing.Copy(challan.ShippingAddress, bill.DeliveryAddress);
                bill.TransportMode = challan.TransportMode;
                bill.TransporterName = challan.TransporterName;
                bill.VehicleNo = Plate(challan.VehicleNo);
                bill.TransportDocNo = challan.TransportDocNo is { Length: <= 15 } no ? no : null;
                (bill.SubSupplyType, bill.SubSupplyDescription) = challan.ChallanType switch
                {
                    ChallanType.JobWork => (4, null),
                    ChallanType.SupplyOnApproval => (EwayBillRules.Others, "Supply on approval"),
                    ChallanType.Supply => (EwayBillRules.Others, "Invoice to follow"),
                    _ => (EwayBillRules.Others, (string?)null),
                };
            }
            else
            {
                var customer = await db.Set<Platform.Modules.Masters.Domain.Customer>().AsNoTracking().SingleAsync(c => c.Id == source.CustomerId, ct);
                SalesPricing.Copy(SalesPricing.HasContent(customer.ShippingAddress) ? customer.ShippingAddress : customer.BillingAddress, bill.DeliveryAddress);
            }

            db.Add(bill);
        }

        if (r.SubSupplyType is { } purpose)
        {
            bill.SubSupplyType = purpose;
            bill.SubSupplyDescription = purpose == EwayBillRules.Others ? SalesPricing.Clean(r.SubSupplyDescription) : null;
        }

        if (r.DispatchAddress is { } from) SalesPricing.Copy(ToAddress(from), bill.DispatchAddress);
        if (r.DeliveryAddress is { } to) SalesPricing.Copy(ToAddress(to), bill.DeliveryAddress);
        // A create call that names only the document keeps the challan's transport details.
        if (id is not null || r.TransportMode is not null || r.TransporterId is not null || r.VehicleNo is not null)
        {
            bill.TransportMode = r.TransportMode;
            bill.TransporterId = SalesPricing.Clean(r.TransporterId)?.ToUpperInvariant();
            bill.TransporterName = SalesPricing.Clean(r.TransporterName);
            bill.VehicleNo = Plate(r.VehicleNo);
            bill.TransportDocNo = SalesPricing.Clean(r.TransportDocNo);
            bill.TransportDocDate = r.TransportDocDate;
        }

        bill.DistanceKm = r.DistanceKm;
        bill.OverDimensional = r.OverDimensional;
        await db.SaveChangesAsync(ct);
        bill = (await LoadAsync(db, access, bill.Id, ct))!;
        return id is null ? Results.Created($"/api/v1/eway-bills/{bill.Id}", await DetailAsync(bill, db, clock, ct)) : Results.Ok(await DetailAsync(bill, db, clock, ct));
    }

    private static async Task<EwayBillDto> DetailAsync(EwayBill e, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var doc = await DocumentAsync(e.InvoiceId, e.ChallanId, db, ct);
        return new EwayBillDto(e.Id, e.InvoiceId, e.ChallanId, doc.Number, doc.Date, e.CompanyId, e.Company!.LegalName, doc.BuyerName, doc.BuyerTaxNo, doc.GrossTotal,
            e.SubSupplyType, e.SubSupplyDescription, SalesPricing.Model(e.DispatchAddress), SalesPricing.Model(e.DeliveryAddress), e.TransportMode, e.DistanceKm,
            e.TransporterId, e.TransporterName, e.VehicleNo, e.OverDimensional, e.TransportDocNo, e.TransportDocDate, e.EwayBillNo, e.GeneratedOn, e.ValidUntil,
            e.Status == EwayBillStatus.Generated && e.ValidUntil < Today(clock) ? EwayBillStatus.Expired : e.Status, e.CancelReason,
            e.Status == EwayBillStatus.Draft ? Missing(e, doc, clock) : [], e.RowVersion);
    }

    private static List<string> Missing(EwayBill e, EwayDocument doc, TimeProvider clock)
    {
        var missing = EwayBillRules.Missing(e, doc);
        if (doc.Date < Today(clock).AddDays(-EwayBillRules.MaxDocumentAgeDays))
            missing.Add($"The document is more than {EwayBillRules.MaxDocumentAgeDays} days old. The portal refuses it.");
        return missing;
    }

    private static async Task<EwayDocument> DocumentAsync(Guid? invoiceId, Guid? challanId, PlatformDbContext db, CancellationToken ct)
    {
        async Task<string?> TaxNoAsync(Company company, Guid? branchId) =>
            SalesPricing.Clean(await db.Set<Branch>().Where(b => b.Id == branchId).Select(b => b.TaxRegistrationNo).SingleOrDefaultAsync(ct) ?? company.TaxRegistrationNo)?.ToUpperInvariant();

        async Task<Address> SellerAsync(Company company, Guid? branchId) =>
            await db.Set<Branch>().AsNoTracking().SingleOrDefaultAsync(b => b.Id == branchId, ct) is { Address.PostalCode: not null } branch ? branch.Address : company.Address;

        if (invoiceId is not null)
        {
            var i = await db.Set<Invoice>().AsNoTracking().Include(x => x.Company).Include(x => x.Lines).ThenInclude(l => l.Uom).Include(x => x.TaxLines).AsSplitQuery()
                .SingleAsync(x => x.Id == invoiceId, ct);
            return new EwayDocument("INV", i.InvoiceNo!, i.InvoiceDate, await TaxNoAsync(i.Company!, i.BranchId), i.Company!.LegalName, await SellerAsync(i.Company, i.BranchId),
                i.CustomerName, SalesPricing.Clean(i.CustomerTaxNo)?.ToUpperInvariant(), i.BillingAddress, i.GrossTotal,
                i.Lines.OrderBy(l => l.LineNo).Select(l => new EwayItem(l.LineNo, l.MaterialId is not null, l.Description, l.HsnSac, l.Quantity, l.Uom?.Code, l.TaxableAmount, l.LineTotal)).ToList(),
                i.TaxLines.Where(t => t.Kind == TaxLineKind.Addition).Select(t => new EwayTax(t.LineNo, t.Code, t.Rate, t.Amount)).ToList());
        }

        var c = await db.Set<DeliveryChallan>().AsNoTracking().Include(x => x.Company).Include(x => x.Lines).ThenInclude(l => l.Uom).Include(x => x.TaxLines).AsSplitQuery()
            .SingleAsync(x => x.Id == challanId, ct);
        return new EwayDocument("CHL", c.ChallanNo!, c.ChallanDate, await TaxNoAsync(c.Company!, c.BranchId), c.Company!.LegalName, await SellerAsync(c.Company, c.BranchId),
            c.CustomerName, SalesPricing.Clean(c.CustomerTaxNo)?.ToUpperInvariant(), c.BillingAddress, c.GrossTotal,
            c.Lines.OrderBy(l => l.LineNo).Select(l => new EwayItem(l.LineNo, true, l.Description, l.HsnSac, l.Quantity, l.Uom?.Code, l.TaxableAmount, l.LineTotal)).ToList(),
            c.TaxLines.Select(t => new EwayTax(t.LineNo, t.Code, t.Rate, t.Amount)).ToList());
    }

    /// <summary>The portal wants a vehicle number without spaces or dashes.</summary>
    private static string? Plate(string? vehicle) => SalesPricing.Clean(NotPlate().Replace(vehicle ?? "", "")) is { } plate ? plate.ToUpperInvariant()[..Math.Min(plate.Length, 15)] : null;

    private static Address ToAddress(AddressModel a) => new()
    {
        Line1 = SalesPricing.Clean(a.Line1), Line2 = SalesPricing.Clean(a.Line2), City = SalesPricing.Clean(a.City), State = SalesPricing.Clean(a.State),
        PostalCode = SalesPricing.Clean(a.PostalCode), Country = SalesPricing.Clean(a.Country),
    };

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }

    [GeneratedRegex(@"^\d{12}$")]
    private static partial Regex TwelveDigits();

    [GeneratedRegex(@"[^0-9A-Za-z]")]
    private static partial Regex NotPlate();

    [GeneratedRegex(@"[^0-9A-Za-z-]+")]
    private static partial Regex NotFileName();
}
