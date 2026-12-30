using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Finance.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Finance.Services;

public static class LedgerSources
{
    public const string Voucher = "voucher", Stock = "stock", StockReversal = "stock-reversal";
}

/// <summary>One debit or credit in the general ledger.</summary>
public sealed class Posting
{
    /// <summary>What was posted: invoice, receipt, voucher, …</summary>
    public required string SourceType { get; set; }
    public Guid SourceId { get; set; }

    /// <summary>The record to open for it; a vendor payment opens its bill.</summary>
    public Guid OpenId { get; set; }
    public required string DocumentNo { get; set; }
    public DateOnly Date { get; set; }
    public required string VoucherType { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? PartyId { get; set; }
    public int LineNo { get; set; }
    public Guid AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Narration { get; set; }
}

/// <summary>
/// The general ledger. It is read from the posted documents themselves (invoices, credit notes, receipts, expenses, payments,
/// advances, stock movements) and the posted vouchers, not copied into a second table, so the books cannot drift from the
/// documents and cover everything entered before this module existed. The posting rules decide the accounts at the time of reading.
/// </summary>
/// <remarks>
/// Stock is kept on the periodic method: bills are charged to the expense category's account as purchases, and every stock
/// movement moves its value between "Stock in hand" and "Change in stock". Purchases less the change in stock is what was used.
/// Status numbers in the SQL are the values of the documents' status enums.
/// </remarks>
public sealed class Books(PlatformDbContext db, ChartOfAccounts charts, IAccessControl access, ITenantContext tenant)
{
    // The order of the arguments to the SQL. {0} is the tenant.
    private static readonly string[] Keys =
    [
        AccountKeys.Cash, AccountKeys.Bank, AccountKeys.Receivables, AccountKeys.Payables, AccountKeys.Employees, AccountKeys.Stock, AccountKeys.StockChange,
        AccountKeys.InputCgst, AccountKeys.InputSgst, AccountKeys.InputIgst, AccountKeys.InputOther, AccountKeys.OutputCgst, AccountKeys.OutputSgst,
        AccountKeys.OutputIgst, AccountKeys.OutputOther, AccountKeys.TdsReceivable, AccountKeys.TdsPayable, AccountKeys.OpeningDifference, AccountKeys.Sales,
        AccountKeys.RoundOff, AccountKeys.GeneralExpenses,
    ];

    private static readonly string Sql = BuildSql();

    public Task<Chart> ChartAsync(CancellationToken ct) => charts.LoadAsync(ct);

    /// <summary>
    /// Every posting the user may see, for one company or all of theirs. Filter by date before reading: the database applies the
    /// filter to each document table.
    /// </summary>
    public async Task<IQueryable<Posting>> PostingsAsync(Guid? companyId, CancellationToken ct)
    {
        var chart = await charts.LoadAsync(ct);
        object[] args = [tenant.TenantId ?? throw new TenantIsolationException("No tenant context."), .. Keys.Select(k => (object)chart[k].Id)];
        var q = db.Database.SqlQueryRaw<Posting>(Sql, args);
        if (companyId is { } id) q = q.Where(p => p.CompanyId == id);
        if (await access.AllowedCompanyIdsAsync(ct) is { } allowed)
        {
            var ids = allowed.ToList();
            q = q.Where(p => ids.Contains(p.CompanyId));
        }

        return q;
    }

    /// <summary>First day of the financial year that <paramref name="date"/> falls in; 1 April when none is set up.</summary>
    public async Task<DateOnly> YearStartAsync(Guid? companyId, DateOnly date, CancellationToken ct)
    {
        var years = db.Set<FinancialYear>().AsNoTracking().Where(y => y.StartDate <= date && y.EndDate >= date);
        if (companyId is not null) years = years.Where(y => y.CompanyId == companyId);
        else if (await access.AllowedCompanyIdsAsync(ct) is { } allowed)
        {
            var ids = allowed.ToList();
            years = years.Where(y => ids.Contains(y.CompanyId));
        }

        // Companies normally share a year. When they do not, the most common start is used for the combined books.
        var starts = await years.GroupBy(y => y.StartDate).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return starts.Count > 0
            ? starts.OrderByDescending(s => s.Count).ThenBy(s => s.Key).First().Key
            : new DateOnly(date.Month >= 4 ? date.Year : date.Year - 1, 4, 1);
    }

    private static string BuildSql()
    {
        string K(string key) => $"{{{Array.IndexOf(Keys, key) + 1}}}";
        const string tenantId = "{0}";

        // The account for a payment mode: the company's own rule, else the general one, else cash for cash and bank for the rest.
        string Money(string kind, string mode, string company) => $"""
            COALESCE((SELECT r.account_id FROM finance.posting_rules r
                      WHERE r.tenant_id = {tenantId} AND r.kind = '{kind}' AND r.key = ({mode})::text AND (r.company_id = {company} OR r.company_id IS NULL)
                      ORDER BY r.company_id NULLS LAST LIMIT 1),
                     CASE WHEN {mode} = 1 THEN {K(AccountKeys.Cash)} ELSE {K(AccountKeys.Bank)} END)
            """;
        string TaxAccount(string code, bool output) => $"""
            CASE WHEN {code} LIKE 'CGST%' THEN {K(output ? AccountKeys.OutputCgst : AccountKeys.InputCgst)}
                 WHEN {code} LIKE 'SGST%' THEN {K(output ? AccountKeys.OutputSgst : AccountKeys.InputSgst)}
                 WHEN {code} LIKE 'IGST%' THEN {K(output ? AccountKeys.OutputIgst : AccountKeys.InputIgst)}
                 ELSE {K(output ? AccountKeys.OutputOther : AccountKeys.InputOther)} END
            """;

        // Each branch returns the same columns. "amount" is debit when positive, credit when negative.
        const string columns = "source_type, source_id, open_id, document_no, date, voucher_type, company_id, project_id, party_id, line_no, account_id, amount, narration";
        string[] branches =
        [
            // Invoice: the customer owes the net, tax deducted by the customer is recoverable; sales and output tax are credited.
            $"""
            SELECT 'invoice', d.id, d.id, d.invoice_no, d.invoice_date, 'Sales', d.company_id, d.project_id, l.party_id, l.n, l.account_id, l.amount, d.remarks
            FROM sales.invoices d
            CROSS JOIN LATERAL (VALUES
                (1, {K(AccountKeys.Receivables)}, d.customer_id, d.net_total),
                (2, {K(AccountKeys.Sales)}, NULL, -d.taxable_total),
                (90, {K(AccountKeys.RoundOff)}, NULL, d.taxable_total + d.addition_total - d.deduction_total - d.net_total)) l(n, account_id, party_id, amount)
            WHERE d.tenant_id = {tenantId} AND d.status IN (4, 5, 6)
            """,
            $"""
            SELECT 'invoice', d.id, d.id, d.invoice_no, d.invoice_date, 'Sales', d.company_id, d.project_id, NULL, 10 + t.line_no,
                CASE WHEN t.kind = 1 THEN {TaxAccount("t.code", true)} ELSE {K(AccountKeys.TdsReceivable)} END,
                CASE WHEN t.kind = 1 THEN -t.amount ELSE t.amount END, d.remarks
            FROM sales.invoices d JOIN sales.invoice_tax_lines t ON t.invoice_id = d.id AND t.tenant_id = {tenantId}
            WHERE d.tenant_id = {tenantId} AND d.status IN (4, 5, 6)
            """,

            // Credit note: the invoice in reverse.
            $"""
            SELECT 'credit-note', d.id, d.id, d.credit_note_no, d.credit_note_date, 'Credit note', d.company_id, d.project_id, l.party_id, l.n, l.account_id, l.amount, d.reason
            FROM sales.credit_notes d
            CROSS JOIN LATERAL (VALUES
                (1, {K(AccountKeys.Sales)}, NULL, d.taxable_total),
                (2, {K(AccountKeys.Receivables)}, d.customer_id, -d.net_total),
                (90, {K(AccountKeys.RoundOff)}, NULL, d.net_total + d.deduction_total - d.taxable_total - d.addition_total)) l(n, account_id, party_id, amount)
            WHERE d.tenant_id = {tenantId} AND d.status = 2 AND d.credit_note_no IS NOT NULL
            """,
            $"""
            SELECT 'credit-note', d.id, d.id, d.credit_note_no, d.credit_note_date, 'Credit note', d.company_id, d.project_id, NULL, 10 + t.line_no,
                CASE WHEN t.kind = 1 THEN {TaxAccount("t.code", true)} ELSE {K(AccountKeys.TdsReceivable)} END,
                CASE WHEN t.kind = 1 THEN t.amount ELSE -t.amount END, d.reason
            FROM sales.credit_notes d JOIN sales.credit_note_tax_lines t ON t.credit_note_id = d.id AND t.tenant_id = {tenantId}
            WHERE d.tenant_id = {tenantId} AND d.status = 2 AND d.credit_note_no IS NOT NULL
            """,
            $"""
            SELECT 'receipt', d.id, d.id, d.receipt_no, d.receipt_date, 'Receipt', d.company_id, d.project_id, l.party_id, l.n, l.account_id, l.amount,
                NULLIF(concat_ws('. ', NULLIF(d.instrument_no, ''), NULLIF(d.remarks, '')), '')
            FROM sales.receipts d
            CROSS JOIN LATERAL (VALUES
                (1, {Money(RuleKinds.MoneyIn, "d.mode", "d.company_id")}, NULL, d.amount),
                (2, {K(AccountKeys.Receivables)}, d.customer_id, -d.amount)) l(n, account_id, party_id, amount)
            WHERE d.tenant_id = {tenantId} AND d.status = 1
            """,

            // Expense: each category's account and input tax are debited; the vendor or employee is owed the net, tax deducted is payable.
            $"""
            SELECT 'expense', d.id, d.id, d.document_no, d.document_date, 'Purchase', d.company_id, d.project_id, NULL, e.line_no,
                COALESCE(r.account_id, {K(AccountKeys.GeneralExpenses)}), e.amount, e.description
            FROM expense.expenses d
            JOIN expense.expense_lines e ON e.expense_id = d.id AND e.tenant_id = {tenantId}
            LEFT JOIN finance.posting_rules r ON r.tenant_id = {tenantId} AND r.kind = '{RuleKinds.ExpenseCategory}' AND r.key = e.category_id::text AND r.company_id IS NULL
            WHERE d.tenant_id = {tenantId} AND d.document_no IS NOT NULL AND d.status IN (3, 5, 6, 9)
            """,
            $"""
            SELECT 'expense', d.id, d.id, d.document_no, d.document_date, 'Purchase', d.company_id, d.project_id, NULL, 1000 + t.line_no,
                CASE WHEN t.kind = 1 THEN {TaxAccount("t.code", false)} ELSE {K(AccountKeys.TdsPayable)} END,
                CASE WHEN t.kind = 1 THEN t.amount ELSE -t.amount END, NULL
            FROM expense.expenses d JOIN expense.expense_tax_lines t ON t.expense_id = d.id AND t.tenant_id = {tenantId}
            WHERE d.tenant_id = {tenantId} AND d.document_no IS NOT NULL AND d.status IN (3, 5, 6, 9)
            """,
            $"""
            SELECT 'expense', d.id, d.id, d.document_no, d.document_date, 'Purchase', d.company_id, d.project_id, l.party_id, l.n, l.account_id, l.amount,
                COALESCE('Bill ' || NULLIF(d.bill_no, ''), d.remarks)
            FROM expense.expenses d
            CROSS JOIN LATERAL (VALUES
                (5000, CASE WHEN d.payee_type = 2 THEN {K(AccountKeys.Payables)} ELSE {K(AccountKeys.Employees)} END,
                    CASE WHEN d.payee_type = 2 THEN d.vendor_id ELSE d.employee_id END, -d.net_total),
                (5001, {K(AccountKeys.RoundOff)}, NULL, d.net_total + d.deduction_total - d.taxable_total - d.tax_total)) l(n, account_id, party_id, amount)
            WHERE d.tenant_id = {tenantId} AND d.document_no IS NOT NULL AND d.status IN (3, 5, 6, 9)
            """,
            $"""
            SELECT 'vendor-payment', p.id, d.id, p.payment_no, p.paid_on, 'Payment', d.company_id, d.project_id, l.party_id, l.n, l.account_id, l.amount,
                concat_ws('. ', 'For ' || d.document_no, NULLIF(p.reference, ''))
            FROM expense.vendor_payments p JOIN expense.expenses d ON d.id = p.expense_id AND d.tenant_id = {tenantId}
            CROSS JOIN LATERAL (VALUES
                (1, {K(AccountKeys.Payables)}, d.vendor_id, p.amount),
                (2, {Money(RuleKinds.MoneyOut, "p.mode", "d.company_id")}, NULL, -p.amount)) l(n, account_id, party_id, amount)
            WHERE p.tenant_id = {tenantId} AND d.payee_type = 2
            """,
            $"""
            SELECT 'reimbursement', d.id, d.id, d.document_no, d.paid_on, 'Payment', d.company_id, d.project_id, l.party_id, l.n, l.account_id, l.amount,
                COALESCE(NULLIF(d.payment_reference, ''), d.remarks)
            FROM expense.reimbursements d
            CROSS JOIN LATERAL (VALUES
                (1, {K(AccountKeys.Employees)}, d.employee_id, d.amount),
                (2, {Money(RuleKinds.MoneyOut, "COALESCE(d.payment_mode, 2)", "d.company_id")}, NULL, -d.amount)) l(n, account_id, party_id, amount)
            WHERE d.tenant_id = {tenantId} AND d.document_no IS NOT NULL AND d.status IN (5, 6) AND d.paid_on IS NOT NULL
            """,
            $"""
            SELECT 'advance', d.id, d.id, d.document_no, d.paid_on, 'Payment', d.company_id, d.project_id, l.party_id, l.n, l.account_id, l.amount, d.purpose
            FROM expense.advances d
            CROSS JOIN LATERAL (VALUES
                (1, {K(AccountKeys.Employees)}, d.employee_id, d.amount),
                (2, {Money(RuleKinds.MoneyOut, "COALESCE(d.payment_mode, 2)", "d.company_id")}, NULL, -d.amount)) l(n, account_id, party_id, amount)
            WHERE d.tenant_id = {tenantId} AND d.document_no IS NOT NULL AND d.status IN (5, 6) AND d.paid_on IS NOT NULL
            """,
            $"""
            SELECT 'advance-refund', d.id, d.id, d.document_no || '-R', d.settled_on, 'Receipt', d.company_id, d.project_id, l.party_id, l.n, l.account_id, l.amount,
                concat_ws('. ', 'Unspent advance returned', NULLIF(d.refund_reference, ''))
            FROM expense.advances d
            CROSS JOIN LATERAL (VALUES
                (1, {Money(RuleKinds.MoneyIn, "COALESCE(d.payment_mode, 2)", "d.company_id")}, NULL, d.refund_amount),
                (2, {K(AccountKeys.Employees)}, d.employee_id, -d.refund_amount)) l(n, account_id, party_id, amount)
            WHERE d.tenant_id = {tenantId} AND d.document_no IS NOT NULL AND d.status = 6 AND d.refund_amount > 0 AND d.settled_on IS NOT NULL
            """,

            // Stock: opening stock comes from the opening balances, every other movement changes the cost of materials.
            // Transfers inside a company come to zero.
            $"""
            SELECT m.source_type, m.source_id, m.source_id, m.document_no, m.date, 'Stock', m.company_id, m.project_id, NULL, l.n, l.account_id, l.amount, m.narration
            FROM (SELECT CASE WHEN x.movement_type = 9 THEN '{LedgerSources.StockReversal}' ELSE '{LedgerSources.Stock}' END AS source_type, x.source_document_id AS source_id,
                      COALESCE(d.document_no, '') AS document_no, x.movement_date AS date, w.company_id, x.project_id, d.document_type, sum(x.value) AS value,
                      (CASE WHEN x.movement_type = 9 THEN 'Cancelled: ' ELSE '' END) ||
                      (CASE d.document_type WHEN 1 THEN 'Opening stock' WHEN 2 THEN 'Material received' WHEN 3 THEN 'Material issued' WHEN 4 THEN 'Stock transfer'
                          WHEN 5 THEN 'Returned to vendor' WHEN 6 THEN 'Returned from project' WHEN 7 THEN 'Stock adjustment' ELSE 'Stock count' END) AS narration
                  FROM store.stock_movements x
                  JOIN store.stores w ON w.id = x.warehouse_id AND w.tenant_id = {tenantId}
                  JOIN store.stock_documents d ON d.id = x.source_document_id AND d.tenant_id = {tenantId}
                  WHERE x.tenant_id = {tenantId}
                  GROUP BY x.movement_type = 9, x.source_document_id, d.document_no, x.movement_date, w.company_id, x.project_id, d.document_type) m
            CROSS JOIN LATERAL (VALUES
                (1, {K(AccountKeys.Stock)}, m.value),
                (2, CASE WHEN m.document_type = 1 THEN {K(AccountKeys.OpeningDifference)} ELSE {K(AccountKeys.StockChange)} END, -m.value)) l(n, account_id, amount)
            """,
            $"""
            SELECT '{LedgerSources.Voucher}', d.id, d.id, d.voucher_no, d.voucher_date - CASE WHEN d.voucher_type = 5 THEN 1 ELSE 0 END,
                CASE d.voucher_type WHEN 1 THEN 'Journal' WHEN 2 THEN 'Payment' WHEN 3 THEN 'Receipt' WHEN 4 THEN 'Contra' ELSE 'Opening balance' END,
                d.company_id, l.project_id, l.party_id, l.line_no, l.account_id, l.debit - l.credit, COALESCE(l.narration, d.narration, d.reference)
            FROM finance.vouchers d JOIN finance.voucher_lines l ON l.voucher_id = d.id AND l.tenant_id = {tenantId}
            WHERE d.tenant_id = {tenantId} AND d.status = 2
            """,
        ];

        // An opening voucher holds the balances at the start of its day, so it counts from the evening before: reports from that day on open with it.
        // The first branch names and types the columns.
        const string typed = """
            SELECT ''::text AS source_type, NULL::uuid AS source_id, NULL::uuid AS open_id, ''::text AS document_no, NULL::date AS date, ''::text AS voucher_type,
                NULL::uuid AS company_id, NULL::uuid AS project_id, NULL::uuid AS party_id, 0 AS line_no, NULL::uuid AS account_id, 0::numeric AS amount, NULL::text AS narration
            WHERE false
            """;
        return $"""
            SELECT source_type, source_id, open_id, document_no, date, voucher_type, company_id, project_id, party_id, line_no, account_id,
                CASE WHEN amount > 0 THEN amount ELSE 0 END AS debit, CASE WHEN amount < 0 THEN -amount ELSE 0 END AS credit, narration
            FROM (SELECT {columns} FROM ({typed}) t
            UNION ALL
            {string.Join("\nUNION ALL\n", branches)}) g
            WHERE amount <> 0
            """;
    }
}
