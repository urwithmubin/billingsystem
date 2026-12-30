using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Services;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Workflow.Domain;
using Platform.Modules.Workflow.Services;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Services;

/// <summary>
/// Invoice rules (PRD section 18): totals and taxes are always calculated here, stored with the rates used,
/// and recalculated before submitting and posting. Workflow: draft → submitted → approved (one or more levels)
/// → posted → partially paid → paid, or cancelled.
/// </summary>
public sealed class InvoiceService(
    PlatformDbContext db,
    IAccessControl access,
    TaxCalculator taxes,
    DocumentPeriods periods,
    INumberGenerator numbers,
    ApprovalEngine approvals,
    SalesLinks links,
    IAuditLog audit,
    TimeProvider clock)
{
    public const string AuditEntity = "Invoice";

    public static bool IsPosted(InvoiceStatus s) => s is InvoiceStatus.Posted or InvoiceStatus.PartiallyPaid or InvoiceStatus.Paid;

    public async Task<Validator> ApplyAsync(Invoice invoice, InvoiceRequest r, CancellationToken ct)
    {
        var v = new Validator().MaxLength("remarks", r.Remarks, 1000).MaxLength("terms", r.Terms, 2000).MaxLength("placeOfSupply", r.PlaceOfSupply, 100);
        if (invoice.Status != InvoiceStatus.Draft) v.Add("status", "Only draft invoices can be edited.");

        var company = await db.Set<Company>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == r.CompanyId, ct);
        if (company is null || !await access.CanAccessCompanyAsync(company.Id, ct)) { v.Add("companyId", "Unknown company."); return v; }
        Branch? branch = null;
        if (r.BranchId is { } branchId)
        {
            branch = await db.Set<Branch>().AsNoTracking().SingleOrDefaultAsync(b => b.Id == branchId && b.CompanyId == company.Id, ct);
            if (branch is null) v.Add("branchId", "Unknown branch for this company.");
        }

        var customer = await db.Set<Customer>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == r.CustomerId, ct);
        if (customer is null) { v.Add("customerId", "Unknown customer."); return v; }
        if (customer.Status != RecordStatus.Active) v.Add("customerId", "This customer is inactive.");

        if (invoice.CustomerId != Guid.Empty && (invoice.CustomerId != customer.Id || invoice.CompanyId != company.Id)
            && (invoice.QuoteId is not null || await db.Set<DeliveryChallan>().AnyAsync(c => c.InvoiceId == invoice.Id, ct)))
        {
            v.Add("customerId", "This invoice was made from a quote or delivery challans, so its customer and company cannot change.");
        }

        if (r.ProjectId is { } projectId)
        {
            var project = await db.Set<Project>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId, ct);
            if (project is null || project.CompanyId != company.Id) v.Add("projectId", "Unknown project for this company.");
            else if (project.ProjectStatus == ProjectStatus.Cancelled) v.Add("projectId", "This project is cancelled.");
        }

        if (r.CustomerOrderId is { } orderId)
        {
            var order = await db.Set<CustomerOrder>().AsNoTracking().SingleOrDefaultAsync(o => o.Id == orderId, ct);
            if (order is null || order.CustomerId != customer.Id || order.CompanyId != company.Id) v.Add("customerOrderId", "Pick an order of this customer.");
            else if (order.Status != CustomerOrderStatus.Active) v.Add("customerOrderId", "This order is not active.");
        }
        else if (customer.RequiresPurchaseOrder)
        {
            v.Add("customerOrderId", $"{customer.Code} requires a PO or work order on every invoice.");
        }

        var dueDate = r.DueDate ?? r.InvoiceDate.AddDays(customer.PaymentTermsDays);
        v.Must(dueDate >= r.InvoiceDate, "dueDate", "Must be on or after the invoice date.");

        var lines = r.Lines ?? [];
        if (lines.Count == 0) v.Add("lines", "Add at least one line.");
        var materialIds = lines.Where(l => l.MaterialId != null).Select(l => l.MaterialId!.Value).ToList();
        var serviceIds = lines.Where(l => l.ServiceId != null).Select(l => l.ServiceId!.Value).ToList();
        var materials = await db.Set<Material>().AsNoTracking().Where(m => materialIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        var services = await db.Set<Service>().AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);

        var newLines = new List<InvoiceLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var f = $"lines[{i}]";
            string? description = l.Description?.Trim(), hsn = null;
            Guid? uom = l.UomId, taxCategory = l.TaxCategoryId;
            if (l.ItemKind == InvoiceItemKind.Material)
            {
                if (l.MaterialId is null || !materials.TryGetValue(l.MaterialId.Value, out var m)) { v.Add($"{f}.materialId", "Pick a material."); continue; }
                if (!m.CanSell || m.Status != RecordStatus.Active) v.Add($"{f}.materialId", $"{m.Code} cannot be sold.");
                description = string.IsNullOrEmpty(description) ? m.Name : description;
                hsn = m.HsnCode; uom ??= m.BaseUomId; taxCategory ??= m.TaxCategoryId;
            }
            else if (l.ItemKind == InvoiceItemKind.Service)
            {
                if (l.ServiceId is null || !services.TryGetValue(l.ServiceId.Value, out var s)) { v.Add($"{f}.serviceId", "Pick a service."); continue; }
                if (s.Status != RecordStatus.Active) v.Add($"{f}.serviceId", $"{s.Code} is inactive.");
                description = string.IsNullOrEmpty(description) ? s.Name : description;
                hsn = s.SacCode; uom ??= s.DefaultUomId; taxCategory ??= s.TaxCategoryId;
            }
            else
            {
                v.Add($"{f}.itemKind", "Pick material or service."); continue;
            }

            v.MaxLength($"{f}.description", description, 500)
                .Must(l.Quantity > 0, $"{f}.quantity", "Must be greater than zero.")
                .Must(l.Rate >= 0, $"{f}.rate", "Cannot be negative.")
                .Must(l.DiscountPercent is null or (>= 0 and <= 100), $"{f}.discountPercent", "Must be between 0 and 100.");

            newLines.Add(new InvoiceLine
            {
                InvoiceId = invoice.Id,
                LineNo = i + 1,
                ItemKind = l.ItemKind,
                MaterialId = l.ItemKind == InvoiceItemKind.Material ? l.MaterialId : null,
                ServiceId = l.ItemKind == InvoiceItemKind.Service ? l.ServiceId : null,
                BrandId = l.ItemKind == InvoiceItemKind.Material ? l.BrandId : null,
                Description = description ?? "",
                HsnSac = hsn,
                UomId = uom,
                Quantity = l.Quantity,
                Rate = l.Rate,
                DiscountPercent = l.DiscountPercent ?? 0,
                TaxCategoryId = taxCategory,
            });
        }

        if (!v.IsValid) return v;
        await periods.EnsureOpenAsync(company.Id, r.InvoiceDate, ct);

        invoice.InvoiceDate = r.InvoiceDate;
        invoice.DueDate = dueDate;
        invoice.CompanyId = company.Id;
        invoice.BranchId = branch?.Id;
        invoice.CustomerId = customer.Id;
        invoice.CustomerOrderId = r.CustomerOrderId;
        invoice.ProjectId = r.ProjectId;
        invoice.CustomerName = customer.LegalName;
        invoice.CustomerTaxNo = customer.TaxRegistrationNo;
        invoice.BillingAddress = new Address
        {
            Line1 = customer.BillingAddress.Line1, Line2 = customer.BillingAddress.Line2, City = customer.BillingAddress.City,
            State = customer.BillingAddress.State, PostalCode = customer.BillingAddress.PostalCode, Country = customer.BillingAddress.Country,
        };
        invoice.PlaceOfSupply = string.IsNullOrWhiteSpace(r.PlaceOfSupply) ? customer.BillingAddress.State : r.PlaceOfSupply.Trim();
        invoice.SupplyType = TaxCalculator.DetermineSupplyType(branch?.Address.State ?? company.Address.State, invoice.PlaceOfSupply);
        invoice.Remarks = r.Remarks?.Trim();
        invoice.Terms = r.Terms?.Trim();

        db.RemoveRange(invoice.Lines);
        invoice.Lines.Clear();
        invoice.Lines.AddRange(newLines);
        foreach (var line in newLines) db.Add(line);

        IReadOnlyList<Guid> deductionIds = r.DeductionIds ?? (invoice.TaxLines.Count == 0 && customer.DefaultTaxDeductionId is { } d ? [d] : CurrentDeductions(invoice));
        await CalculateAsync(invoice, deductionIds, ct);
        return v;
    }

    /// <summary>Recomputes line amounts, taxes and totals, replacing the stored tax lines.</summary>
    public async Task CalculateAsync(Invoice invoice, IReadOnlyList<Guid> deductionIds, CancellationToken ct)
    {
        foreach (var line in invoice.Lines)
        {
            var gross = TaxCalculator.Round(line.Quantity * line.Rate);
            line.DiscountAmount = TaxCalculator.Round(gross * line.DiscountPercent / 100m);
            line.TaxableAmount = gross - line.DiscountAmount;
        }

        var result = await taxes.CalculateAsync(invoice.InvoiceDate, invoice.SupplyType, TaxApplicability.Sales,
            invoice.Lines.Select(l => new TaxLineInput(l.LineNo, l.TaxableAmount, l.TaxCategoryId)).ToList(), deductionIds.Distinct().ToList(), ct);

        db.RemoveRange(invoice.TaxLines);
        invoice.TaxLines.Clear();
        foreach (var (applied, kind) in result.Additions.Select(a => (a, TaxLineKind.Addition)).Concat(result.Deductions.Select(d => (d, TaxLineKind.Deduction))))
        {
            var taxLine = new InvoiceTaxLine
            {
                InvoiceId = invoice.Id, LineNo = applied.LineNo, Kind = kind, TaxId = applied.TaxId, Code = applied.Code, Name = applied.Name,
                Rate = applied.Rate, BaseAmount = applied.BaseAmount, Amount = applied.Amount,
            };
            invoice.TaxLines.Add(taxLine);
            db.Add(taxLine);
        }

        foreach (var line in invoice.Lines)
        {
            line.TaxAmount = result.Additions.Where(a => a.LineNo == line.LineNo).Sum(a => a.Amount);
            line.LineTotal = line.TaxableAmount + line.TaxAmount;
        }

        invoice.Subtotal = invoice.Lines.Sum(l => l.TaxableAmount + l.DiscountAmount);
        invoice.DiscountTotal = invoice.Lines.Sum(l => l.DiscountAmount);
        invoice.TaxableTotal = invoice.Lines.Sum(l => l.TaxableAmount);
        invoice.AdditionTotal = result.TotalAdditions;
        invoice.GrossTotal = invoice.TaxableTotal + invoice.AdditionTotal;
        invoice.DeductionTotal = result.TotalDeductions;
        invoice.NetTotal = invoice.GrossTotal - invoice.DeductionTotal;
    }

    public async Task SubmitAsync(Invoice invoice, CancellationToken ct)
    {
        Require(invoice.Status == InvoiceStatus.Draft, "Only draft invoices can be submitted.");
        await periods.EnsureOpenAsync(invoice.CompanyId, invoice.InvoiceDate, ct);
        await CalculateAsync(invoice, CurrentDeductions(invoice), ct);
        Require(invoice.NetTotal > 0, "The invoice total must be greater than zero.");
        await CheckOrderAsync(invoice, lockOrder: false, ct);

        if (invoice.InvoiceNo is null)
        {
            var customerCode = await db.Set<Customer>().Where(c => c.Id == invoice.CustomerId).Select(c => c.Code).SingleAsync(ct);
            var projectCode = invoice.ProjectId is null ? null : await db.Set<Project>().Where(p => p.Id == invoice.ProjectId).Select(p => p.Code).SingleAsync(ct);
            var context = await periods.ContextAsync(invoice.CompanyId, invoice.BranchId, invoice.InvoiceDate, projectCode, customerCode, ct);
            invoice.InvoiceNo = await numbers.NextAsync(DocumentTypes.Invoice, context, ct);
        }

        await approvals.SubmitAsync(ApprovalKind.Invoice, invoice, await SubjectAsync(invoice, ct), ct);
        invoice.Status = invoice.PendingApprovalLevel is null ? InvoiceStatus.Approved : InvoiceStatus.Submitted;
        if (invoice.Status == InvoiceStatus.Approved) invoice.ApprovedAt = clock.GetUtcNow();
        audit.Record(AuditEntity, invoice.Id, AuditActions.Submit);
    }

    public async Task ApproveAsync(Invoice invoice, string? remarks, CancellationToken ct)
    {
        Require(invoice.Status == InvoiceStatus.Submitted, "Only submitted invoices can be approved.");
        if (await approvals.ApproveAsync(ApprovalKind.Invoice, invoice, await SubjectAsync(invoice, ct), remarks, ct))
        {
            invoice.Status = InvoiceStatus.Approved;
            invoice.ApprovedAt = clock.GetUtcNow();
        }

        audit.Record(AuditEntity, invoice.Id, AuditActions.Approve, remarks);
    }

    public async Task ReturnAsync(Invoice invoice, string? remarks, CancellationToken ct)
    {
        Require(invoice.Status == InvoiceStatus.Submitted, "Only submitted invoices can be returned.");
        await approvals.ReturnAsync(ApprovalKind.Invoice, invoice, remarks, ct);
        invoice.Status = InvoiceStatus.Draft;
        audit.Record(AuditEntity, invoice.Id, AuditActions.Return, remarks);
    }

    /// <summary>Posts an approved invoice after recalculating it. The caller owns the transaction.</summary>
    public async Task PostAsync(Invoice invoice, CancellationToken ct)
    {
        Require(invoice.Status == InvoiceStatus.Approved, "Only approved invoices can be posted.");
        if (!await access.HasPermissionAsync(Permissions.Sales.InvoicesApprove, ct)) throw new PermissionDeniedException(Permissions.Sales.InvoicesApprove);
        await periods.EnsureOpenAsync(invoice.CompanyId, invoice.InvoiceDate, ct);

        var approvedNet = invoice.NetTotal;
        await CalculateAsync(invoice, CurrentDeductions(invoice), ct);
        Require(invoice.NetTotal == approvedNet,
            $"Tax rates changed since approval: the total is now {invoice.NetTotal:0.00} instead of {approvedNet:0.00}. Return the invoice for review.");

        var order = await CheckOrderAsync(invoice, lockOrder: true, ct);
        if (order is not null) order.BilledAmount += invoice.TaxableTotal;
        invoice.Status = InvoiceStatus.Posted;
        invoice.PostedAt = clock.GetUtcNow();
        audit.Record(AuditEntity, invoice.Id, AuditActions.Post);
    }

    public async Task CancelAsync(Invoice invoice, string? reason, CancellationToken ct)
    {
        Require(invoice.Status != InvoiceStatus.Cancelled, "This invoice is already cancelled.");
        Require(!string.IsNullOrWhiteSpace(reason), "Give a reason for cancelling.", "remarks");
        if (IsPosted(invoice.Status))
        {
            if (!await access.HasPermissionAsync(Permissions.Sales.InvoicesCancel, ct)) throw new PermissionDeniedException(Permissions.Sales.InvoicesCancel);
            Require(invoice.ReceivedAmount == 0, "Receipts are allocated to this invoice. Reverse those allocations first.");
            Require(invoice.CreditedAmount == 0, "Credit notes are posted against this invoice. Cancel them first.");
            if (invoice.CustomerOrderId is { } orderId)
            {
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.customer_orders WHERE id = {orderId} FOR UPDATE", ct);
                var order = await db.Set<CustomerOrder>().SingleAsync(o => o.Id == orderId, ct);
                order.BilledAmount -= invoice.TaxableTotal;
            }
        }
        else
        {
            await approvals.CloseAsync(ApprovalKind.Invoice, invoice, reason, ct);
        }

        await links.ReleaseQuoteAsync(invoice.QuoteId, QuoteStatus.Invoiced, ct);
        await links.ReleaseChallansAsync(invoice.Id, ct);
        invoice.Status = InvoiceStatus.Cancelled;
        invoice.CancelledAt = clock.GetUtcNow();
        invoice.CancelReason = reason!.Trim();
        audit.Record(AuditEntity, invoice.Id, AuditActions.Cancel, invoice.CancelReason);
    }

    /// <summary>Sets Posted / PartiallyPaid / Paid from the amount received.</summary>
    public static void ApplyPaymentStatus(Invoice invoice) =>
        invoice.Status = invoice.ReceivedAmount + invoice.CreditedAmount <= 0 ? InvoiceStatus.Posted
            : invoice.ReceivedAmount + invoice.CreditedAmount < invoice.NetTotal ? InvoiceStatus.PartiallyPaid
            : InvoiceStatus.Paid;

    private static List<Guid> CurrentDeductions(Invoice invoice) =>
        invoice.TaxLines.Where(t => t.Kind == TaxLineKind.Deduction).Select(t => t.TaxId).Distinct().ToList();

    /// <summary>Invoices route by their project's department and the project itself.</summary>
    private async Task<ApprovalSubject> SubjectAsync(Invoice invoice, CancellationToken ct)
    {
        var department = invoice.ProjectId is null ? null
            : await db.Set<Project>().Where(p => p.Id == invoice.ProjectId).Select(p => p.Department).SingleOrDefaultAsync(ct);
        return new(invoice.InvoiceNo, $"Invoice to {invoice.CustomerName}", invoice.NetTotal, invoice.CompanyId, department, invoice.ProjectId);
    }

    /// <summary>PO/WO billing control (PRD section 17): validity dates and remaining value unless the user may over-bill.</summary>
    private async Task<CustomerOrder?> CheckOrderAsync(Invoice invoice, bool lockOrder, CancellationToken ct)
    {
        if (invoice.CustomerOrderId is not { } orderId) return null;
        if (lockOrder) await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.customer_orders WHERE id = {orderId} FOR UPDATE", ct);
        var order = await db.Set<CustomerOrder>().SingleAsync(o => o.Id == orderId, ct);
        if (lockOrder) await db.Entry(order).ReloadAsync(ct);

        Require(order.Status == CustomerOrderStatus.Active, "The PO or work order is no longer active.", "customerOrderId");
        Require(order.ValidFrom is null || invoice.InvoiceDate >= order.ValidFrom, "The invoice date is before the PO or work order is valid.", "invoiceDate");
        Require(order.ValidTo is null || invoice.InvoiceDate <= order.ValidTo, "The PO or work order expired before the invoice date.", "invoiceDate");

        var remaining = order.ApprovedValue - order.BilledAmount;
        if (order.EnforceValue && invoice.TaxableTotal > remaining && !await access.HasPermissionAsync(Permissions.Sales.OverBill, ct))
        {
            throw new BusinessRuleException(
                $"This invoice ({invoice.TaxableTotal:0.00} before tax) is more than the {remaining:0.00} left on {order.OrderNo ?? order.CustomerReference}.",
                "customerOrderId");
        }

        return order;
    }

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
