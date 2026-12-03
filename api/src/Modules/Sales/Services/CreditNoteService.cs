using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Services;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Services;

/// <summary>
/// Credit notes against posted invoices. Taxes are reversed at the rates stored on the invoice (not today's rates),
/// so the GST credited always matches the GST charged. Posting reduces the invoice's outstanding amount and releases
/// PO/WO value; cancelling a posted credit note reverses both.
/// </summary>
public sealed class CreditNoteService(
    PlatformDbContext db,
    IAccessControl access,
    DocumentPeriods periods,
    INumberGenerator numbers,
    IAuditLog audit,
    TimeProvider clock)
{
    public const string AuditEntity = "CreditNote";

    public async Task<Validator> ApplyAsync(CreditNote note, CreditNoteRequest r, CancellationToken ct)
    {
        var v = new Validator().Required("reason", r.Reason, 500);
        if (note.Status != CreditNoteStatus.Draft) v.Add("status", "Only draft credit notes can be edited.");

        var invoice = await db.Set<Invoice>().AsNoTracking().Include(i => i.Lines).Include(i => i.TaxLines).SingleOrDefaultAsync(i => i.Id == r.InvoiceId, ct);
        if (invoice is null || !await access.CanAccessCompanyAsync(invoice.CompanyId, ct)) { v.Add("invoiceId", "Unknown invoice."); return v; }
        if (!InvoiceService.IsPosted(invoice.Status)) v.Add("invoiceId", "Credit notes can only be raised against posted invoices.");
        if (note.InvoiceId != Guid.Empty && note.InvoiceId != invoice.Id) v.Add("invoiceId", "The invoice of a credit note cannot change.");
        v.Must(r.CreditNoteDate >= invoice.InvoiceDate, "creditNoteDate", "Must be on or after the invoice date.");

        var credited = await CreditedByLineAsync(invoice.Id, note.Id, ct);
        var requests = r.Lines ?? [];
        if (requests.Count == 0) v.Add("lines", "Pick at least one invoice line to credit.");
        if (requests.Select(l => l.InvoiceLineNo).Distinct().Count() != requests.Count) v.Add("lines", "Each invoice line can appear only once.");

        var lines = new List<CreditNoteLine>();
        for (var i = 0; i < requests.Count; i++)
        {
            var l = requests[i];
            var f = $"lines[{i}]";
            var source = invoice.Lines.SingleOrDefault(x => x.LineNo == l.InvoiceLineNo);
            if (source is null) { v.Add($"{f}.invoiceLineNo", "Unknown invoice line."); continue; }

            decimal quantity, taxable;
            if (l.Amount is { } amount)
            {
                taxable = TaxCalculator.Round(amount);
                quantity = l.Quantity ?? 0;
            }
            else if (l.Quantity is { } qty)
            {
                quantity = qty;
                taxable = source.Quantity == 0 ? 0 : TaxCalculator.Round(source.TaxableAmount * qty / source.Quantity);
            }
            else
            {
                v.Add($"{f}.quantity", "Enter a quantity or an amount."); continue;
            }

            v.Must(quantity >= 0 && quantity <= source.Quantity, $"{f}.quantity", $"Must be between 0 and {source.Quantity:0.###}.");
            var left = source.TaxableAmount - credited.GetValueOrDefault(source.LineNo);
            if (taxable <= 0) v.Add($"{f}.amount", "Must be greater than zero.");
            else if (taxable > left) v.Add($"{f}.amount", $"Only {left:0.00} of line {source.LineNo} is left to credit.");

            lines.Add(new CreditNoteLine
            {
                CreditNoteId = note.Id, LineNo = i + 1, InvoiceLineNo = source.LineNo, Description = source.Description, HsnSac = source.HsnSac,
                Quantity = quantity, TaxableAmount = taxable, TaxCategoryId = source.TaxCategoryId,
            });
        }

        if (!v.IsValid) return v;
        await periods.EnsureOpenAsync(invoice.CompanyId, r.CreditNoteDate, ct);

        note.InvoiceId = invoice.Id;
        note.CompanyId = invoice.CompanyId;
        note.BranchId = invoice.BranchId;
        note.CustomerId = invoice.CustomerId;
        note.ProjectId = invoice.ProjectId;
        note.SupplyType = invoice.SupplyType;
        note.CreditNoteDate = r.CreditNoteDate;
        note.Reason = r.Reason!.Trim();

        db.RemoveRange(note.Lines);
        note.Lines.Clear();
        foreach (var line in lines)
        {
            note.Lines.Add(line);
            db.Add(line);
        }

        Calculate(note, invoice);
        return v;
    }

    /// <summary>Reverses taxes in proportion to the invoice's stored tax lines.</summary>
    private void Calculate(CreditNote note, Invoice invoice)
    {
        db.RemoveRange(note.TaxLines);
        note.TaxLines.Clear();

        foreach (var line in note.Lines)
        {
            var source = invoice.Lines.Single(l => l.LineNo == line.InvoiceLineNo);
            var share = source.TaxableAmount == 0 ? 0 : line.TaxableAmount / source.TaxableAmount;
            foreach (var t in invoice.TaxLines.Where(t => t.Kind == TaxLineKind.Addition && t.LineNo == source.LineNo))
            {
                var basis = TaxCalculator.Round(t.BaseAmount * share);
                AddTax(note, line.LineNo, TaxLineKind.Addition, t, basis);
            }

            line.TaxAmount = note.TaxLines.Where(t => t.Kind == TaxLineKind.Addition && t.LineNo == line.LineNo).Sum(t => t.Amount);
            line.LineTotal = line.TaxableAmount + line.TaxAmount;
        }

        note.TaxableTotal = note.Lines.Sum(l => l.TaxableAmount);
        foreach (var d in invoice.TaxLines.Where(t => t.Kind == TaxLineKind.Deduction))
        {
            AddTax(note, 0, TaxLineKind.Deduction, d, note.TaxableTotal);
        }

        note.AdditionTotal = note.Lines.Sum(l => l.TaxAmount);
        note.GrossTotal = note.TaxableTotal + note.AdditionTotal;
        note.DeductionTotal = note.TaxLines.Where(t => t.Kind == TaxLineKind.Deduction).Sum(t => t.Amount);
        note.NetTotal = note.GrossTotal - note.DeductionTotal;
    }

    private void AddTax(CreditNote note, int lineNo, TaxLineKind kind, InvoiceTaxLine source, decimal basis)
    {
        var taxLine = new CreditNoteTaxLine
        {
            CreditNoteId = note.Id, LineNo = lineNo, Kind = kind, TaxId = source.TaxId, Code = source.Code, Name = source.Name, Rate = source.Rate,
            BaseAmount = basis, Amount = TaxCalculator.Round(basis * source.Rate / 100m),
        };
        note.TaxLines.Add(taxLine);
        db.Add(taxLine);
    }

    /// <summary>Taxable amount already credited per invoice line by other live credit notes (drafts included, so two drafts cannot over-credit).</summary>
    private async Task<Dictionary<int, decimal>> CreditedByLineAsync(Guid invoiceId, Guid exceptNoteId, CancellationToken ct) =>
        await db.Set<CreditNoteLine>().AsNoTracking()
            .Where(l => db.Set<CreditNote>().Any(n => n.Id == l.CreditNoteId && n.InvoiceId == invoiceId && n.Id != exceptNoteId && n.Status != CreditNoteStatus.Cancelled))
            .GroupBy(l => l.InvoiceLineNo)
            .Select(g => new { g.Key, Amount = g.Sum(l => l.TaxableAmount) })
            .ToDictionaryAsync(x => x.Key, x => x.Amount, ct);

    /// <summary>Posts a draft credit note. The caller owns the transaction.</summary>
    public async Task PostAsync(CreditNote note, CancellationToken ct)
    {
        Require(note.Status == CreditNoteStatus.Draft, "Only draft credit notes can be posted.");
        await periods.EnsureOpenAsync(note.CompanyId, note.CreditNoteDate, ct);
        var invoice = await LockInvoiceAsync(note.InvoiceId, ct);
        Require(InvoiceService.IsPosted(invoice.Status), "The invoice is no longer posted.");
        Require(note.NetTotal > 0, "The credit note total must be greater than zero.");
        var outstanding = invoice.NetTotal - invoice.ReceivedAmount - invoice.CreditedAmount;
        Require(note.NetTotal <= outstanding,
            $"This credit note ({note.NetTotal:0.00}) is more than the {outstanding:0.00} still due on the invoice. Reverse a receipt allocation first.");

        invoice.CreditedAmount += note.NetTotal;
        InvoiceService.ApplyPaymentStatus(invoice);
        await AdjustOrderAsync(invoice, -note.TaxableTotal, ct);

        if (note.CreditNoteNo is null)
        {
            var customerCode = await db.Set<Customer>().Where(c => c.Id == note.CustomerId).Select(c => c.Code).SingleAsync(ct);
            var context = await periods.ContextAsync(note.CompanyId, note.BranchId, note.CreditNoteDate, customerCode: customerCode, ct: ct);
            note.CreditNoteNo = await numbers.NextAsync(DocumentTypes.CreditNote, context, ct);
        }

        note.Status = CreditNoteStatus.Posted;
        note.PostedAt = clock.GetUtcNow();
        audit.Record(AuditEntity, note.Id, AuditActions.Post);
    }

    public async Task CancelAsync(CreditNote note, string? reason, CancellationToken ct)
    {
        Require(note.Status != CreditNoteStatus.Cancelled, "This credit note is already cancelled.");
        Require(!string.IsNullOrWhiteSpace(reason), "Give a reason for cancelling.", "remarks");
        if (note.Status == CreditNoteStatus.Posted)
        {
            if (!await access.HasPermissionAsync(Permissions.Sales.InvoicesCancel, ct)) throw new PermissionDeniedException(Permissions.Sales.InvoicesCancel);
            var invoice = await LockInvoiceAsync(note.InvoiceId, ct);
            invoice.CreditedAmount -= note.NetTotal;
            InvoiceService.ApplyPaymentStatus(invoice);
            await AdjustOrderAsync(invoice, note.TaxableTotal, ct);
        }

        note.Status = CreditNoteStatus.Cancelled;
        note.CancelledAt = clock.GetUtcNow();
        note.CancelReason = reason!.Trim();
        audit.Record(AuditEntity, note.Id, AuditActions.Cancel, note.CancelReason);
    }

    private async Task<Invoice> LockInvoiceAsync(Guid invoiceId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.invoices WHERE id = {invoiceId} FOR UPDATE", ct);
        var invoice = await db.Set<Invoice>().SingleAsync(i => i.Id == invoiceId, ct);
        await db.Entry(invoice).ReloadAsync(ct);
        return invoice;
    }

    private async Task AdjustOrderAsync(Invoice invoice, decimal delta, CancellationToken ct)
    {
        if (invoice.CustomerOrderId is not { } orderId) return;
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.customer_orders WHERE id = {orderId} FOR UPDATE", ct);
        var order = await db.Set<CustomerOrder>().SingleAsync(o => o.Id == orderId, ct);
        await db.Entry(order).ReloadAsync(ct);
        order.BilledAmount += delta;
    }

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
