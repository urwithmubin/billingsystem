using Microsoft.EntityFrameworkCore;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.People.Domain;
using Platform.Modules.Sales.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Reports.Accounting;

public static class SourceTypes
{
    public const string Invoice = "invoice";
    public const string CreditNote = "credit-note";
    public const string Receipt = "receipt";
    public const string Expense = "expense";
    public const string VendorPayment = "vendor-payment";
    public const string Reimbursement = "reimbursement";
    public const string Advance = "advance";
    public const string AdvanceRefund = "advance-refund";
    public const string Voucher = "voucher";
}

/// <summary>One side of a voucher. <see cref="Ledger"/> is null when the record has no mapping yet.</summary>
public sealed record VoucherLine(string Type, string Key, string Name, string? Ledger, decimal Debit, decimal Credit);

public sealed record Voucher(
    string SourceType, Guid SourceId, string DocumentNo, DateOnly Date, string VoucherType, string Party, string? CostCentre, string Narration,
    List<VoucherLine> Lines)
{
    public decimal Debit => Lines.Sum(l => l.Debit);
    public decimal Credit => Lines.Sum(l => l.Credit);
    public bool Balanced => Debit == Credit;
    public bool Mapped => Lines.All(l => l.Ledger is not null);
}

/// <summary>
/// Turns posted documents into double-entry vouchers using the tenant's ledger mappings (PRD section 31). The vouchers are
/// neutral: any accounting package can import the CSV/Excel layout, and the trace back from the package's voucher
/// reference is kept in <see cref="AccountingEntry"/>.
/// </summary>
public sealed class VoucherBuilder(PlatformDbContext db, IAccessControl access)
{
    private static readonly InvoiceStatus[] Posted = [InvoiceStatus.Posted, InvoiceStatus.PartiallyPaid, InvoiceStatus.Paid];
    private static readonly ClaimStatus[] Spent = [ClaimStatus.Approved, ClaimStatus.PartiallyPaid, ClaimStatus.Paid, ClaimStatus.Settled];
    private static readonly ClaimStatus[] PaidOut = [ClaimStatus.Paid, ClaimStatus.Settled];

    /// <summary>Fixed ledgers every tenant maps once.</summary>
    public static readonly (string Key, string Name)[] GeneralLedgers = [("sales", "Sales"), ("round-off", "Rounding off")];

    private Dictionary<(string, string), string> mappings = [];

    public async Task<List<Voucher>> BuildAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        mappings = await db.Set<AccountingMapping>().AsNoTracking().ToDictionaryAsync(m => (m.Type, m.Key), m => m.Ledger, ct);
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        bool Company(Guid id) => allowed is null || allowed.Contains(id);

        var projects = await db.Set<Project>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        string? CostCentre(Guid? projectId) =>
            projectId is { } id ? mappings.GetValueOrDefault((MappingTypes.Project, id.ToString())) ?? projects.GetValueOrDefault(id) : null;

        var vouchers = new List<Voucher>();

        var invoices = await db.Set<Invoice>().AsNoTracking().Include(i => i.TaxLines).Include(i => i.Customer)
            .Where(i => Posted.Contains(i.Status) && i.InvoiceDate >= from && i.InvoiceDate <= to).ToListAsync(ct);
        foreach (var i in invoices.Where(i => Company(i.CompanyId)))
        {
            var lines = new List<VoucherLine> { Party(MappingTypes.Customer, i.CustomerId, i.Customer!.LegalName, i.NetTotal, 0) };
            lines.AddRange(i.TaxLines.Where(t => t.Kind == TaxLineKind.Deduction).Select(t => Tax(t.TaxId, t.Name, t.Amount, 0)));
            lines.Add(General("sales", 0, i.TaxableTotal));
            lines.AddRange(i.TaxLines.Where(t => t.Kind == TaxLineKind.Addition).Select(t => Tax(t.TaxId, t.Name, 0, t.Amount)));
            vouchers.Add(Make(SourceTypes.Invoice, i.Id, i.InvoiceNo!, i.InvoiceDate, "Sales", i.CustomerName, CostCentre(i.ProjectId),
                $"Invoice {i.InvoiceNo} to {i.CustomerName}", lines));
        }

        var notes = await db.Set<CreditNote>().AsNoTracking().Include(n => n.TaxLines).Include(n => n.Customer)
            .Where(n => n.Status == CreditNoteStatus.Posted && n.CreditNoteNo != null && n.CreditNoteDate >= from && n.CreditNoteDate <= to).ToListAsync(ct);
        foreach (var n in notes.Where(n => Company(n.CompanyId)))
        {
            var lines = new List<VoucherLine> { General("sales", n.TaxableTotal, 0) };
            lines.AddRange(n.TaxLines.Where(t => t.Kind == TaxLineKind.Addition).Select(t => Tax(t.TaxId, t.Name, t.Amount, 0)));
            lines.Add(Party(MappingTypes.Customer, n.CustomerId, n.Customer!.LegalName, 0, n.NetTotal));
            lines.AddRange(n.TaxLines.Where(t => t.Kind == TaxLineKind.Deduction).Select(t => Tax(t.TaxId, t.Name, 0, t.Amount)));
            vouchers.Add(Make(SourceTypes.CreditNote, n.Id, n.CreditNoteNo!, n.CreditNoteDate, "Credit note", n.Customer.LegalName, CostCentre(n.ProjectId),
                $"Credit note {n.CreditNoteNo}: {n.Reason}", lines));
        }

        var receipts = await db.Set<Receipt>().AsNoTracking().Include(r => r.Customer)
            .Where(r => r.Status == ReceiptStatus.Posted && r.ReceiptDate >= from && r.ReceiptDate <= to).ToListAsync(ct);
        foreach (var r in receipts.Where(r => Company(r.CompanyId)))
        {
            vouchers.Add(Make(SourceTypes.Receipt, r.Id, r.ReceiptNo, r.ReceiptDate, "Receipt", r.Customer!.LegalName, CostCentre(r.ProjectId),
                $"Receipt {r.ReceiptNo} from {r.Customer.LegalName}{(r.InstrumentNo is null ? "" : $", {r.Mode} {r.InstrumentNo}")}",
                [Mode(r.Mode.ToString(), r.Amount, 0), Party(MappingTypes.Customer, r.CustomerId, r.Customer.LegalName, 0, r.Amount)]));
        }

        var expenses = await db.Set<Expense>().AsNoTracking().Include(e => e.Lines).ThenInclude(l => l.Category).Include(e => e.TaxLines)
            .Include(e => e.Vendor).Include(e => e.Employee)
            .Where(e => e.DocumentNo != null && Spent.Contains(e.Status) && e.DocumentDate >= from && e.DocumentDate <= to).ToListAsync(ct);
        foreach (var e in expenses.Where(e => Company(e.CompanyId)))
        {
            var lines = e.Lines.OrderBy(l => l.LineNo).GroupBy(l => (l.CategoryId, l.Category!.Name))
                .Select(g => Line(MappingTypes.ExpenseCategory, g.Key.CategoryId.ToString(), g.Key.Name, g.Sum(l => l.Amount), 0)).ToList();
            lines.AddRange(e.TaxLines.Where(t => t.Kind == ExpenseTaxKind.Addition).Select(t => Tax(t.TaxId, t.Name, t.Amount, 0)));
            var (payeeType, payeeId, payee) = Payee(e);
            lines.Add(Party(payeeType, payeeId, payee, 0, e.NetTotal));
            lines.AddRange(e.TaxLines.Where(t => t.Kind == ExpenseTaxKind.Deduction).Select(t => Tax(t.TaxId, t.Name, 0, t.Amount)));
            vouchers.Add(Make(SourceTypes.Expense, e.Id, e.DocumentNo!, e.DocumentDate, "Purchase", payee, CostCentre(e.ProjectId),
                e.BillNo is null ? $"Expense {e.DocumentNo}" : $"Expense {e.DocumentNo}, bill {e.BillNo}", lines));

        }

        // Payments are vouchers of the period they were made in, whatever the bill's date.
        var payments = await db.Set<VendorPayment>().AsNoTracking()
            .Where(p => p.PaidOn >= from && p.PaidOn <= to)
            .Join(db.Set<Expense>().Where(e => e.PayeeType == PayeeType.Vendor), p => p.ExpenseId, e => e.Id,
                (p, e) => new { p, e.CompanyId, e.DocumentNo, e.ProjectId, e.VendorId, Vendor = e.Vendor!.LegalName })
            .ToListAsync(ct);
        foreach (var x in payments.Where(x => Company(x.CompanyId) && x.VendorId is not null))
        {
            vouchers.Add(Make(SourceTypes.VendorPayment, x.p.Id, x.p.PaymentNo, x.p.PaidOn, "Payment", x.Vendor, CostCentre(x.ProjectId),
                $"Payment {x.p.PaymentNo} for {x.DocumentNo}{(x.p.Reference is null ? "" : $", {x.p.Mode} {x.p.Reference}")}",
                [Party(MappingTypes.Vendor, x.VendorId!.Value, x.Vendor, x.p.Amount, 0), Mode(x.p.Mode.ToString(), 0, x.p.Amount)]));
        }

        var reimbursements = await db.Set<Reimbursement>().AsNoTracking().Include(r => r.Employee)
            .Where(r => r.DocumentNo != null && PaidOut.Contains(r.Status) && r.PaidOn >= from && r.PaidOn <= to).ToListAsync(ct);
        foreach (var r in reimbursements.Where(r => Company(r.CompanyId) && r.EmployeeId is not null))
        {
            var mode = (r.PaymentMode ?? PayoutMode.Bank).ToString();
            vouchers.Add(Make(SourceTypes.Reimbursement, r.Id, r.DocumentNo!, r.PaidOn!.Value, "Payment", r.Employee!.Name, CostCentre(r.ProjectId),
                $"Reimbursement {r.DocumentNo} to {r.Employee.Name}",
                [Party(MappingTypes.Employee, r.EmployeeId!.Value, r.Employee.Name, r.Amount, 0), Mode(mode, 0, r.Amount)]));
        }

        var advances = await db.Set<Advance>().AsNoTracking().Include(a => a.Employee)
            .Where(a => a.DocumentNo != null && PaidOut.Contains(a.Status) && a.EmployeeId != null
                && ((a.PaidOn >= from && a.PaidOn <= to) || (a.RefundAmount > 0 && a.SettledOn >= from && a.SettledOn <= to)))
            .ToListAsync(ct);
        foreach (var a in advances.Where(a => Company(a.CompanyId)))
        {
            var mode = (a.PaymentMode ?? PayoutMode.Bank).ToString();
            if (a.PaidOn >= from && a.PaidOn <= to)
            {
                vouchers.Add(Make(SourceTypes.Advance, a.Id, a.DocumentNo!, a.PaidOn.Value, "Payment", a.Employee!.Name, CostCentre(a.ProjectId),
                    $"Advance {a.DocumentNo} to {a.Employee.Name}: {a.Purpose}",
                    [Party(MappingTypes.Employee, a.EmployeeId!.Value, a.Employee.Name, a.Amount, 0), Mode(mode, 0, a.Amount)]));
            }

            if (a.RefundAmount > 0 && a.SettledOn >= from && a.SettledOn <= to)
            {
                vouchers.Add(Make(SourceTypes.AdvanceRefund, a.Id, $"{a.DocumentNo}-R", a.SettledOn.Value, "Receipt", a.Employee!.Name, CostCentre(a.ProjectId),
                    $"Unspent balance of advance {a.DocumentNo} returned{(a.RefundReference is null ? "" : $", {a.RefundReference}")}",
                    [Mode(mode, a.RefundAmount, 0), Party(MappingTypes.Employee, a.EmployeeId!.Value, a.Employee.Name, 0, a.RefundAmount)]));
            }
        }

        // Vouchers entered by hand. A control account's line goes to the customer's, vendor's or employee's own ledger.
        var journals = await db.Set<JournalVoucher>().AsNoTracking().Include(j => j.Lines).ThenInclude(l => l.Account)
            .Where(j => j.Status == VoucherStatus.Posted && j.VoucherDate >= from && j.VoucherDate <= to).ToListAsync(ct);
        var partyIds = journals.SelectMany(j => j.Lines).Select(l => l.PartyId).OfType<Guid>().Distinct().ToList();
        var parties = partyIds.Count == 0 ? [] : (await db.Set<Customer>().Where(c => partyIds.Contains(c.Id)).Select(c => new { c.Id, Name = c.LegalName }).ToListAsync(ct))
            .Concat(await db.Set<Vendor>().Where(v => partyIds.Contains(v.Id)).Select(v => new { v.Id, Name = v.LegalName }).ToListAsync(ct))
            .Concat(await db.Set<Employee>().Where(e => partyIds.Contains(e.Id)).Select(e => new { e.Id, e.Name }).ToListAsync(ct)).ToDictionary(p => p.Id, p => p.Name);
        foreach (var j in journals.Where(j => Company(j.CompanyId)))
        {
            var lines = j.Lines.OrderBy(l => l.LineNo).Select(l => l.PartyId is { } partyId
                ? Party(l.Account!.PartyKind switch { PartyKind.Customer => MappingTypes.Customer, PartyKind.Vendor => MappingTypes.Vendor, _ => MappingTypes.Employee },
                    partyId, parties.GetValueOrDefault(partyId, l.Account.Name), l.Debit, l.Credit)
                : Line(MappingTypes.Account, l.AccountId.ToString(), l.Account!.Name, l.Debit, l.Credit)).ToList();
            var projectIds = j.Lines.Select(l => l.ProjectId).Distinct().ToList();
            vouchers.Add(Make(SourceTypes.Voucher, j.Id, j.VoucherNo!, j.VoucherDate, j.VoucherType == VoucherType.Opening ? "Journal" : j.VoucherType.ToString(),
                lines.FirstOrDefault(l => l.Type != MappingTypes.Account)?.Name ?? lines[0].Name, projectIds.Count == 1 ? CostCentre(projectIds[0]) : null,
                j.Narration ?? j.Reference ?? $"{j.VoucherType} {j.VoucherNo}", lines));
        }

        return [.. vouchers.OrderBy(v => v.Date).ThenBy(v => v.VoucherType).ThenBy(v => v.DocumentNo)];
    }

    private static (string Type, Guid Id, string Name) Payee(Expense e) => e.PayeeType == PayeeType.Vendor && e.VendorId is { } v
        ? (MappingTypes.Vendor, v, e.Vendor!.LegalName)
        : (MappingTypes.Employee, e.EmployeeId ?? Guid.Empty, e.Employee?.Name ?? "Employee");

    private VoucherLine Line(string type, string key, string name, decimal debit, decimal credit) =>
        new(type, key, name, mappings.GetValueOrDefault((type, key)), debit, credit);

    private VoucherLine Party(string type, Guid id, string name, decimal debit, decimal credit) => Line(type, id.ToString(), name, debit, credit);
    private VoucherLine Tax(Guid taxId, string name, decimal debit, decimal credit) => Line(MappingTypes.Tax, taxId.ToString(), name, debit, credit);
    private VoucherLine Mode(string mode, decimal debit, decimal credit) => Line(MappingTypes.PaymentMode, mode, mode, debit, credit);

    private VoucherLine General(string key, decimal debit, decimal credit) =>
        Line(MappingTypes.General, key, GeneralLedgers.First(g => g.Key == key).Name, debit, credit);

    /// <summary>Drops zero lines and books a paisa-level rounding difference to the round-off ledger.</summary>
    private Voucher Make(string sourceType, Guid id, string no, DateOnly date, string voucherType, string party, string? costCentre, string narration,
        List<VoucherLine> lines)
    {
        lines = [.. lines.Where(l => l.Debit != 0 || l.Credit != 0)];
        var diff = lines.Sum(l => l.Debit) - lines.Sum(l => l.Credit);
        if (diff != 0 && Math.Abs(diff) <= 1) lines.Add(General("round-off", diff < 0 ? -diff : 0, diff > 0 ? diff : 0));
        return new Voucher(sourceType, id, no, date, voucherType, party, costCentre, narration, lines);
    }
}
