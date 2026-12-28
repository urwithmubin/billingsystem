using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Finance.Services;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Reports.Endpoints;

public sealed record InvoiceRegisterRow(
    string InvoiceNo, DateOnly InvoiceDate, DateOnly DueDate, string CustomerCode, string CustomerName, string? CustomerGstin, string? PlaceOfSupply,
    string? ProjectCode, string? OrderNo, decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst, decimal OtherTax, decimal Gross, decimal Tds,
    decimal Net, decimal Received, decimal Credited, decimal Outstanding, InvoiceStatus Status);

public sealed record ReceiptRegisterRow(
    string ReceiptNo, DateOnly ReceiptDate, string CustomerCode, string CustomerName, PaymentMode Mode, string? InstrumentNo, string? BankName,
    decimal Amount, decimal Allocated, decimal Unallocated, ReceiptStatus Status);

public sealed record ExpenseRegisterRow(
    string DocumentNo, DateOnly DocumentDate, PayeeType PayeeType, string? Payee, string? EmployeeName, string? ProjectCode, string? BillNo, string Description,
    decimal Taxable, decimal Tax, decimal Deductions, decimal Net, decimal Paid, decimal Balance, ClaimStatus Status);

public sealed record StatementLine(DateOnly Date, string Type, string? DocumentNo, string Detail, decimal Debit, decimal Credit, decimal Balance);

public sealed record StatementDto(Guid PartyId, string PartyCode, string PartyName, DateOnly From, DateOnly To, decimal Opening, decimal Debits,
    decimal Credits, decimal Closing, List<StatementLine> Lines,
    List<Guid> CompanyIds, PartyDto? Party = null, List<InvoiceBankAccountDto>? BankAccounts = null);

public sealed record TaxSummaryRow(string Section, string Code, string Name, decimal Rate, decimal BaseAmount, decimal Amount);

public sealed record EmployeeClaimsRow(
    string EmployeeCode, string EmployeeName, string? Department, int TravelRequests, decimal TravelEstimated, decimal AdvancesPaid,
    decimal AdvancesOpen, decimal ExpensesClaimed, decimal Reimbursed, decimal ReimbursementPending);

/// <summary>
/// Registers, statements and summaries (PRD section 29). Every report is JSON by default and downloads as
/// CSV or Excel with <c>format=csv|xlsx</c>; all are scoped to the caller's companies.
/// </summary>
internal static class RegisterEndpoints
{
    private static readonly InvoiceStatus[] Posted = [InvoiceStatus.Posted, InvoiceStatus.PartiallyPaid, InvoiceStatus.Paid];
    private static readonly ClaimStatus[] VendorBillLive = [ClaimStatus.Approved, ClaimStatus.PartiallyPaid, ClaimStatus.Paid];
    private static readonly ClaimStatus[] Spent = [ClaimStatus.Approved, ClaimStatus.PartiallyPaid, ClaimStatus.Paid, ClaimStatus.Settled];
    private static readonly DateOnly Beginning = new(2000, 1, 1);

    public static void Map(RouteGroupBuilder reports)
    {
        reports.MapGet("/invoice-register", async (DateOnly? from, DateOnly? to, Guid? customerId, Guid? projectId, InvoiceStatus? status, string? format,
            PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = await Scoped(db.Set<Invoice>(), access, i => i.CompanyId, ct);
            q = q.Where(i => i.InvoiceNo != null && i.Status != InvoiceStatus.Draft);
            if (from is not null) q = q.Where(i => i.InvoiceDate >= from);
            if (to is not null) q = q.Where(i => i.InvoiceDate <= to);
            if (customerId is not null) q = q.Where(i => i.CustomerId == customerId);
            if (projectId is not null) q = q.Where(i => i.ProjectId == projectId);
            if (status is not null) q = q.Where(i => i.Status == status);
            var invoices = await q.OrderBy(i => i.InvoiceDate).ThenBy(i => i.InvoiceNo).Take(20_000)
                .Select(i => new
                {
                    i.Id, i.InvoiceNo, i.InvoiceDate, i.DueDate, Customer = i.Customer!.Code, i.CustomerName, i.CustomerTaxNo, i.PlaceOfSupply,
                    Project = i.Project == null ? null : i.Project.Code, Order = i.CustomerOrder == null ? null : i.CustomerOrder.OrderNo,
                    i.TaxableTotal, i.GrossTotal, i.DeductionTotal, i.NetTotal, i.ReceivedAmount, i.CreditedAmount, i.Status,
                })
                .ToListAsync(ct);

            // GST split in one grouped pass over the tax lines. Four correlated subqueries per invoice took about a
            // second for 20,000 invoices.
            var taxes = await db.Set<InvoiceTaxLine>().AsNoTracking()
                .Where(t => t.Kind == TaxLineKind.Addition && q.Select(i => i.Id).Contains(t.InvoiceId))
                .GroupBy(t => t.InvoiceId)
                .Select(g => new
                {
                    g.Key,
                    Cgst = g.Sum(t => t.Code.StartsWith("CGST") ? t.Amount : 0),
                    Sgst = g.Sum(t => t.Code.StartsWith("SGST") ? t.Amount : 0),
                    Igst = g.Sum(t => t.Code.StartsWith("IGST") ? t.Amount : 0),
                    All = g.Sum(t => t.Amount),
                })
                .ToDictionaryAsync(x => x.Key, ct);

            var rows = invoices.Select(i =>
            {
                taxes.TryGetValue(i.Id, out var t);
                var (cgst, sgst, igst) = (t?.Cgst ?? 0, t?.Sgst ?? 0, t?.Igst ?? 0);
                return new InvoiceRegisterRow(i.InvoiceNo!, i.InvoiceDate, i.DueDate, i.Customer, i.CustomerName, i.CustomerTaxNo, i.PlaceOfSupply,
                    i.Project, i.Order, i.TaxableTotal, cgst, sgst, igst, (t?.All ?? 0) - cgst - sgst - igst, i.GrossTotal, i.DeductionTotal, i.NetTotal,
                    i.ReceivedAmount, i.CreditedAmount, i.Status == InvoiceStatus.Cancelled ? 0 : i.NetTotal - i.ReceivedAmount - i.CreditedAmount, i.Status);
            }).ToList();
            return Export.File(rows, format, "invoice-register") ?? Results.Ok(rows);
        }).RequirePermission(Permissions.Reports.View, Permissions.Sales.View);

        reports.MapGet("/receipt-register", async (DateOnly? from, DateOnly? to, Guid? customerId, string? format, PlatformDbContext db, IAccessControl access,
            CancellationToken ct) =>
        {
            var q = await Scoped(db.Set<Receipt>(), access, r => r.CompanyId, ct);
            if (from is not null) q = q.Where(r => r.ReceiptDate >= from);
            if (to is not null) q = q.Where(r => r.ReceiptDate <= to);
            if (customerId is not null) q = q.Where(r => r.CustomerId == customerId);
            var rows = await q.OrderBy(r => r.ReceiptDate).ThenBy(r => r.ReceiptNo)
                .Select(r => new ReceiptRegisterRow(r.ReceiptNo, r.ReceiptDate, r.Customer!.Code, r.Customer.LegalName, r.Mode, r.InstrumentNo, r.BankName,
                    r.Amount, r.AllocatedAmount, r.Status == ReceiptStatus.Cancelled ? 0 : r.Amount - r.AllocatedAmount, r.Status))
                .Take(20_000).ToListAsync(ct);
            return Export.File(rows, format, "receipt-register") ?? Results.Ok(rows);
        }).RequirePermission(Permissions.Reports.View, Permissions.Sales.View);

        reports.MapGet("/expense-register", async (DateOnly? from, DateOnly? to, Guid? projectId, Guid? vendorId, Guid? employeeId, PayeeType? payeeType,
            ClaimStatus? status, string? format, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = await Scoped(db.Set<Expense>(), access, e => e.CompanyId, ct);
            q = q.Where(e => e.DocumentNo != null && e.Status != ClaimStatus.Draft);
            if (from is not null) q = q.Where(e => e.DocumentDate >= from);
            if (to is not null) q = q.Where(e => e.DocumentDate <= to);
            if (projectId is not null) q = q.Where(e => e.ProjectId == projectId);
            if (vendorId is not null) q = q.Where(e => e.VendorId == vendorId);
            if (employeeId is not null) q = q.Where(e => e.EmployeeId == employeeId);
            if (payeeType is not null) q = q.Where(e => e.PayeeType == payeeType);
            if (status is not null) q = q.Where(e => e.Status == status);
            var rows = await q.OrderBy(e => e.DocumentDate).ThenBy(e => e.DocumentNo)
                .Select(e => new ExpenseRegisterRow(
                    e.DocumentNo!, e.DocumentDate, e.PayeeType, e.Vendor != null ? e.Vendor.LegalName : e.Employee == null ? null : e.Employee.Name,
                    e.Employee == null ? null : e.Employee.Name, e.Project == null ? null : e.Project.Code, e.BillNo,
                    e.Lines.OrderBy(l => l.LineNo).Select(l => l.Description).FirstOrDefault() ?? "",
                    e.TaxableTotal, e.TaxTotal, e.DeductionTotal, e.NetTotal,
                    e.PayeeType == PayeeType.Vendor ? e.PaidAmount : e.Status == ClaimStatus.Paid || e.Status == ClaimStatus.Settled ? e.NetTotal : 0,
                    e.Status == ClaimStatus.Cancelled || e.Status == ClaimStatus.Rejected ? 0
                        : e.PayeeType == PayeeType.Vendor ? e.NetTotal - e.PaidAmount
                        : e.Status == ClaimStatus.Paid || e.Status == ClaimStatus.Settled ? 0 : e.NetTotal,
                    e.Status))
                .Take(20_000).ToListAsync(ct);
            return Export.File(rows, format, "expense-register") ?? Results.Ok(rows);
        }).RequirePermission(Permissions.Reports.View, Permissions.Expenses.View);

        reports.MapGet("/customer-statement", async (Guid customerId, DateOnly? from, DateOnly? to, string? format, PlatformDbContext db, IAccessControl access,
            TimeProvider clock, CancellationToken ct) =>
        {
            var customer = await db.Set<Customer>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct);
            if (customer is null) return Results.NotFound();
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            var invoices = db.Set<Invoice>().AsNoTracking().Where(i => i.CustomerId == customerId && Posted.Contains(i.Status));
            var notes = db.Set<CreditNote>().AsNoTracking().Where(n => n.CustomerId == customerId && n.Status == CreditNoteStatus.Posted);
            var receipts = db.Set<Receipt>().AsNoTracking().Where(r => r.CustomerId == customerId && r.Status == ReceiptStatus.Posted);
            if (allowed is not null)
            {
                invoices = invoices.Where(i => allowed.Contains(i.CompanyId));
                notes = notes.Where(n => allowed.Contains(n.CompanyId));
                receipts = receipts.Where(r => allowed.Contains(r.CompanyId));
            }

            // Debit: what the customer owes us (invoice net after TDS); credit: receipts and credit notes.
            var entries = new List<Entry>();
            entries.AddRange((await invoices.Select(i => new { i.InvoiceDate, i.InvoiceNo, i.DueDate, i.NetTotal, i.CompanyId }).ToListAsync(ct))
                .Select(i => new Entry(i.InvoiceDate, 1, "Invoice", i.InvoiceNo, $"Due {i.DueDate:dd MMM yyyy}", i.NetTotal, 0, i.CompanyId)));
            entries.AddRange((await notes.Select(n => new { n.CreditNoteDate, n.CreditNoteNo, n.Reason, n.NetTotal, InvoiceNo = n.Invoice!.InvoiceNo, n.CompanyId }).ToListAsync(ct))
                .Select(n => new Entry(n.CreditNoteDate, 2, "Credit note", n.CreditNoteNo, $"Against {n.InvoiceNo}: {n.Reason}", 0, n.NetTotal, n.CompanyId)));
            entries.AddRange((await receipts.Select(r => new { r.ReceiptDate, r.ReceiptNo, r.Mode, r.InstrumentNo, r.Amount, r.CompanyId }).ToListAsync(ct))
                .Select(r => new Entry(r.ReceiptDate, 3, "Receipt", r.ReceiptNo, $"{r.Mode}{(r.InstrumentNo is null ? "" : $" {r.InstrumentNo}")}", 0, r.Amount, r.CompanyId)));
            entries.AddRange(await VoucherEntriesAsync(db, customerId, allowed, ct));
            var statement = Build(customer.Id, customer.Code, customer.LegalName, from, to ?? Today(clock), entries);
            if (Export.File(statement.Lines, format, $"statement-{customer.Code}") is { } file) return file;
            var accounts = await db.Set<CompanyBankAccount>().AsNoTracking()
                .Where(b => statement.CompanyIds.Contains(b.CompanyId) && b.UseForReceipts && b.Status == RecordStatus.Active).OrderBy(b => b.CreatedAt)
                .Select(b => new InvoiceBankAccountDto(b.Id, b.BankName, b.BranchName, b.AccountName, b.AccountNo, b.Ifsc)).ToListAsync(ct);
            return Results.Ok(statement with { Party = await PartyDetails.CustomerAsync(db, customerId, ct), BankAccounts = accounts });
        }).RequirePermission(Permissions.Reports.View, Permissions.Sales.View, Permissions.Sales.ReceiptsManage);

        reports.MapGet("/vendor-statement", async (Guid vendorId, DateOnly? from, DateOnly? to, string? format, PlatformDbContext db, IAccessControl access,
            TimeProvider clock, CancellationToken ct) =>
        {
            var vendor = await db.Set<Vendor>().AsNoTracking().SingleOrDefaultAsync(v => v.Id == vendorId, ct);
            if (vendor is null) return Results.NotFound();
            var bills = await Scoped(db.Set<Expense>(), access, e => e.CompanyId, ct);
            bills = bills.Where(e => e.VendorId == vendorId && e.PayeeType == PayeeType.Vendor && VendorBillLive.Contains(e.Status));

            // Credit: bills we owe the vendor (net of TDS); debit: payments made.
            var list = await bills.Select(e => new
            {
                e.DocumentDate, e.DocumentNo, e.BillNo, e.NetTotal, e.CompanyId,
                Payments = e.Payments.Select(p => new { p.PaidOn, p.PaymentNo, p.Mode, p.Reference, p.Amount }).ToList(),
            }).ToListAsync(ct);
            var entries = new List<Entry>();
            foreach (var b in list)
            {
                entries.Add(new Entry(b.DocumentDate, 1, "Bill", b.DocumentNo, b.BillNo is null ? "Vendor bill" : $"Vendor bill {b.BillNo}", 0, b.NetTotal, b.CompanyId));
                entries.AddRange(b.Payments.Select(p => new Entry(p.PaidOn, 2, "Payment", p.PaymentNo, $"{p.Mode}{(p.Reference is null ? "" : $" {p.Reference}")} for {b.DocumentNo}", p.Amount, 0, b.CompanyId)));
            }

            entries.AddRange(await VoucherEntriesAsync(db, vendorId, await access.AllowedCompanyIdsAsync(ct), ct));
            var statement = Build(vendor.Id, vendor.Code, vendor.LegalName, from, to ?? Today(clock), entries, creditNormal: true);
            return Export.File(statement.Lines, format, $"statement-{vendor.Code}") ?? Results.Ok(statement with { Party = await PartyDetails.VendorAsync(db, vendorId, ct) });
        }).RequirePermission(Permissions.Reports.View, Permissions.Expenses.View, Permissions.Expenses.Pay);

        // Claims we owe the employee less advances and payments made to them, from the general ledger.
        reports.MapGet("/employee-statement", async (Guid employeeId, DateOnly? from, DateOnly? to, string? format, PlatformDbContext db, Books books, TimeProvider clock,
            CancellationToken ct) =>
        {
            var employee = await db.Set<Platform.Modules.People.Domain.Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == employeeId, ct);
            if (employee is null) return Results.NotFound();
            var account = (await books.ChartAsync(ct))[AccountKeys.Employees].Id;
            var postings = await (await books.PostingsAsync(null, ct)).Where(p => p.AccountId == account && p.PartyId == employeeId).ToListAsync(ct);
            var entries = postings.Select(p => new Entry(p.Date, p.Credit > 0 ? 1 : 2, p.SourceType switch
            {
                "expense" => "Expense", "advance" => "Advance", "advance-refund" => "Advance returned", "reimbursement" => "Reimbursement", _ => p.VoucherType,
            }, p.DocumentNo, p.Narration ?? "", p.Debit, p.Credit, p.CompanyId)).ToList();
            var statement = Build(employee.Id, employee.Code, employee.Name, from, to ?? Today(clock), entries, creditNormal: true);
            return Export.File(statement.Lines, format, $"statement-{employee.Code}") ?? Results.Ok(statement);
        }).RequirePermission(Permissions.Reports.View, Permissions.Expenses.View, Permissions.Expenses.Pay);

        reports.MapGet("/tax-summary", async (DateOnly? from, DateOnly? to, string? format, PlatformDbContext db, IAccessControl access, TimeProvider clock,
            CancellationToken ct) =>
        {
            var end = to ?? Today(clock);
            var start = from ?? new DateOnly(end.Year, end.Month, 1);
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            var invoices = db.Set<Invoice>().AsNoTracking().Where(i => Posted.Contains(i.Status) && i.InvoiceDate >= start && i.InvoiceDate <= end);
            var notes = db.Set<CreditNote>().AsNoTracking().Where(n => n.Status == CreditNoteStatus.Posted && n.CreditNoteDate >= start && n.CreditNoteDate <= end);
            var bills = db.Set<Expense>().AsNoTracking().Where(e => Spent.Contains(e.Status) && e.DocumentDate >= start && e.DocumentDate <= end);
            if (allowed is not null)
            {
                invoices = invoices.Where(i => allowed.Contains(i.CompanyId));
                notes = notes.Where(n => allowed.Contains(n.CompanyId));
                bills = bills.Where(e => allowed.Contains(e.CompanyId));
            }

            var sales = await invoices.SelectMany(i => i.TaxLines).GroupBy(t => new { t.Kind, t.Code, t.Name, t.Rate })
                .Select(g => new Tax(g.Key.Kind == TaxLineKind.Addition, g.Key.Code, g.Key.Name, g.Key.Rate, g.Sum(t => t.BaseAmount), g.Sum(t => t.Amount))).ToListAsync(ct);
            var credits = await notes.SelectMany(n => n.TaxLines).GroupBy(t => new { t.Kind, t.Code, t.Name, t.Rate })
                .Select(g => new Tax(g.Key.Kind == TaxLineKind.Addition, g.Key.Code, g.Key.Name, g.Key.Rate, g.Sum(t => t.BaseAmount), g.Sum(t => t.Amount))).ToListAsync(ct);
            var purchases = await bills.SelectMany(e => e.TaxLines).GroupBy(t => new { t.Kind, t.Code, t.Name, t.Rate })
                .Select(g => new Tax(g.Key.Kind == ExpenseTaxKind.Addition, g.Key.Code, g.Key.Name, g.Key.Rate, g.Sum(t => t.BaseAmount), g.Sum(t => t.Amount))).ToListAsync(ct);

            var rows = new List<TaxSummaryRow>();
            void Section(string name, IEnumerable<Tax> plus, IEnumerable<Tax> minus)
            {
                foreach (var g in plus.Select(t => (t, sign: 1m)).Concat(minus.Select(t => (t, sign: -1m))).GroupBy(x => (x.t.Code, x.t.Name, x.t.Rate)).OrderBy(g => g.Key.Code))
                {
                    rows.Add(new TaxSummaryRow(name, g.Key.Code, g.Key.Name, g.Key.Rate, g.Sum(x => x.sign * x.t.Base), g.Sum(x => x.sign * x.t.Amount)));
                }
            }

            Section("Output tax on sales (less credit notes)", sales.Where(t => t.Addition), credits.Where(t => t.Addition));
            Section("Input tax on expenses", purchases.Where(t => t.Addition), []);
            Section("Deducted by customers (TDS receivable)", sales.Where(t => !t.Addition), credits.Where(t => !t.Addition));
            Section("Deducted from vendors and payees (TDS payable)", purchases.Where(t => !t.Addition), []);
            return Export.File(rows, format, "tax-summary") ?? Results.Ok(rows);
        }).RequirePermission(Permissions.Reports.View);

        reports.MapGet("/employee-claims", async (DateOnly? from, DateOnly? to, string? format, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var start = from ?? Beginning;
            var end = to ?? DateOnly.MaxValue;
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            IQueryable<T> Docs<T>() where T : ClaimDocument
            {
                var q = db.Set<T>().AsNoTracking().Where(d => d.EmployeeId != null && d.DocumentDate >= start && d.DocumentDate <= end);
                return allowed is null ? q : q.Where(d => allowed.Contains(d.CompanyId));
            }

            var travel = await Docs<TravelRequest>().Where(t => t.Status != ClaimStatus.Draft && t.Status != ClaimStatus.Cancelled && t.Status != ClaimStatus.Rejected)
                .GroupBy(t => t.EmployeeId!.Value).Select(g => new { g.Key, Count = g.Count(), Cost = g.Sum(t => t.EstimatedCost) }).ToDictionaryAsync(x => x.Key, ct);
            var advances = await Docs<Advance>().Where(a => a.Status == ClaimStatus.Paid || a.Status == ClaimStatus.Settled)
                .GroupBy(a => a.EmployeeId!.Value)
                .Select(g => new { g.Key, Paid = g.Sum(a => a.Amount), Open = g.Where(a => a.Status == ClaimStatus.Paid).Sum(a => a.Amount) }).ToDictionaryAsync(x => x.Key, ct);
            var expenses = await Docs<Expense>().Where(e => e.PayeeType == PayeeType.Employee && Spent.Contains(e.Status))
                .GroupBy(e => e.EmployeeId!.Value).Select(g => new { g.Key, Value = g.Sum(e => e.NetTotal) }).ToDictionaryAsync(x => x.Key, x => x.Value, ct);
            var claims = await Docs<Reimbursement>().Where(r => r.Status == ClaimStatus.Submitted || r.Status == ClaimStatus.Approved || r.Status == ClaimStatus.Paid)
                .GroupBy(r => r.EmployeeId!.Value)
                .Select(g => new { g.Key, Paid = g.Where(r => r.Status == ClaimStatus.Paid).Sum(r => r.Amount), Pending = g.Where(r => r.Status != ClaimStatus.Paid).Sum(r => r.Amount) })
                .ToDictionaryAsync(x => x.Key, ct);

            var ids = travel.Keys.Union(advances.Keys).Union(expenses.Keys).Union(claims.Keys).ToList();
            var employees = await db.Set<Platform.Modules.People.Domain.Employee>().AsNoTracking().Where(e => ids.Contains(e.Id))
                .Select(e => new { e.Id, e.Code, e.Name, e.Department }).ToListAsync(ct);
            var rows = employees.OrderBy(e => e.Name).Select(e => new EmployeeClaimsRow(e.Code, e.Name, e.Department,
                travel.GetValueOrDefault(e.Id)?.Count ?? 0, travel.GetValueOrDefault(e.Id)?.Cost ?? 0,
                advances.GetValueOrDefault(e.Id)?.Paid ?? 0, advances.GetValueOrDefault(e.Id)?.Open ?? 0, expenses.GetValueOrDefault(e.Id),
                claims.GetValueOrDefault(e.Id)?.Paid ?? 0, claims.GetValueOrDefault(e.Id)?.Pending ?? 0)).ToList();
            return Export.File(rows, format, "employee-claims") ?? Results.Ok(rows);
        }).RequirePermission(Permissions.Reports.View, Permissions.Expenses.View);
    }

    private sealed record Entry(DateOnly Date, int Order, string Type, string? DocumentNo, string Detail, decimal Debit, decimal Credit, Guid CompanyId);

    /// <summary>What posted vouchers put on the party's account: opening balances, write-offs, adjustments.</summary>
    private static async Task<IEnumerable<Entry>> VoucherEntriesAsync(PlatformDbContext db, Guid partyId, IReadOnlySet<Guid>? allowed, CancellationToken ct)
    {
        var vouchers = db.Set<JournalVoucher>().AsNoTracking().Where(v => v.Status == VoucherStatus.Posted);
        if (allowed is not null) vouchers = vouchers.Where(v => allowed.Contains(v.CompanyId));
        var lines = await db.Set<JournalVoucherLine>().AsNoTracking().Where(l => l.PartyId == partyId)
            .Join(vouchers, l => l.VoucherId, v => v.Id, (l, v) => new { v.VoucherDate, v.VoucherType, v.VoucherNo, v.CompanyId, l.Debit, l.Credit, Text = l.Narration ?? v.Narration ?? v.Reference })
            .ToListAsync(ct);
        // Dated like the books: an opening voucher holds the balances at the start of its day.
        return lines.Select(l => new Entry(l.VoucherType == VoucherType.Opening ? l.VoucherDate.AddDays(-1) : l.VoucherDate, l.VoucherType == VoucherType.Opening ? 0 : 4, l.VoucherType == VoucherType.Opening ? "Opening balance" : l.VoucherType.ToString(),
            l.VoucherNo, l.Text ?? "", l.Debit, l.Credit, l.CompanyId));
    }

    private sealed record Tax(bool Addition, string Code, string Name, decimal Rate, decimal Base, decimal Amount);

    /// <summary>
    /// Opening balance from entries before <paramref name="from"/>, then dated lines with a running balance.
    /// Customer statements run debit-minus-credit (what they owe us); vendor statements credit-minus-debit (what we owe).
    /// </summary>
    private static StatementDto Build(Guid id, string code, string name, DateOnly? from, DateOnly to, List<Entry> entries, bool creditNormal = false)
    {
        decimal Signed(Entry e) => creditNormal ? e.Credit - e.Debit : e.Debit - e.Credit;
        var start = from ?? (entries.Count == 0 ? to : entries.Min(e => e.Date));
        var opening = entries.Where(e => e.Date < start).Sum(Signed);
        var running = opening;
        var lines = new List<StatementLine>();
        if (from is not null) lines.Add(new StatementLine(start, "Opening", null, "Balance brought forward", 0, 0, opening));
        foreach (var e in entries.Where(e => e.Date >= start && e.Date <= to).OrderBy(e => e.Date).ThenBy(e => e.Order).ThenBy(e => e.DocumentNo))
        {
            running += Signed(e);
            lines.Add(new StatementLine(e.Date, e.Type, e.DocumentNo, e.Detail, e.Debit, e.Credit, running));
        }

        var period = lines.Where(l => l.Type != "Opening").ToList();
        return new StatementDto(id, code, name, start, to, opening, period.Sum(l => l.Debit), period.Sum(l => l.Credit), running, lines,
            entries.Select(e => e.CompanyId).Distinct().ToList());
    }

    private static async Task<IQueryable<T>> Scoped<T>(DbSet<T> set, IAccessControl access, System.Linq.Expressions.Expression<Func<T, Guid>> company, CancellationToken ct)
        where T : class
    {
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        var q = set.AsNoTracking();
        if (allowed is null) return q;
        var param = company.Parameters[0];
        var contains = System.Linq.Expressions.Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(Guid)],
            System.Linq.Expressions.Expression.Constant(allowed.ToList()), company.Body);
        return q.Where(System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(contains, param));
    }

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
}
