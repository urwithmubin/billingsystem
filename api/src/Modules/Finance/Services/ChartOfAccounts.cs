using Microsoft.EntityFrameworkCore;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Finance.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Finance.Services;

/// <summary>Standard groups the reports refer to.</summary>
public static class GroupKeys
{
    public const string FixedAssets = "fixed-assets", Investments = "investments", CurrentAssets = "current-assets", Stock = "stock", Receivables = "receivables",
        Bank = "bank", Cash = "cash", LoansGiven = "loans-given", TaxRecoverable = "tax-recoverable", OtherCurrentAssets = "other-current-assets";

    public const string Loans = "loans", CurrentLiabilities = "current-liabilities", Payables = "payables", DutiesAndTaxes = "duties-and-taxes",
        Provisions = "provisions", OtherCurrentLiabilities = "other-current-liabilities";

    public const string Capital = "capital", Reserves = "reserves";
    public const string Sales = "sales", DirectIncome = "direct-income", IndirectIncome = "indirect-income";
    public const string Purchases = "purchases", DirectExpenses = "direct-expenses", IndirectExpenses = "indirect-expenses";
}

/// <summary>Accounts that documents post to by themselves.</summary>
public static class AccountKeys
{
    public const string Cash = "cash", Bank = "bank", Receivables = "receivables", Payables = "payables", Employees = "employees", Stock = "stock",
        StockChange = "stock-change", InputCgst = "input-cgst", InputSgst = "input-sgst", InputIgst = "input-igst", InputOther = "input-other",
        OutputCgst = "output-cgst", OutputSgst = "output-sgst", OutputIgst = "output-igst", OutputOther = "output-other",
        TdsReceivable = "tds-receivable", TdsPayable = "tds-payable", ProfitBroughtForward = "profit-brought-forward",
        OpeningDifference = "opening-difference", Sales = "sales", RoundOff = "round-off", GeneralExpenses = "general-expenses";
}

/// <summary>The chart of accounts as loaded for one request.</summary>
public sealed class Chart(List<AccountGroup> groups, List<LedgerAccount> accounts)
{
    private readonly Dictionary<Guid, AccountGroup> groupById = groups.ToDictionary(g => g.Id);
    private readonly Dictionary<Guid, LedgerAccount> accountById = accounts.ToDictionary(a => a.Id);
    private readonly Dictionary<string, LedgerAccount> byKey = accounts.Where(a => a.SystemKey is not null).ToDictionary(a => a.SystemKey!);

    public IReadOnlyList<AccountGroup> Groups => groups;
    public IReadOnlyList<LedgerAccount> Accounts => accounts;

    public LedgerAccount this[string key] => byKey[key];
    public LedgerAccount? Find(Guid id) => accountById.GetValueOrDefault(id);
    public AccountGroup Group(Guid id) => groupById[id];
    public AccountNature Nature(LedgerAccount a) => groupById[a.GroupId].Nature;

    /// <summary>The group and its parents, nearest first.</summary>
    public IEnumerable<AccountGroup> Path(Guid groupId)
    {
        for (AccountGroup? g = groupById[groupId]; g is not null; g = g.ParentId is { } p ? groupById[p] : null) yield return g;
    }

    public bool IsUnder(LedgerAccount a, params string[] groupKeys) => Path(a.GroupId).Any(g => g.SystemKey is { } k && groupKeys.Contains(k));

    /// <summary>Cash and bank accounts, whose balance is money.</summary>
    public bool IsMoney(LedgerAccount a) => IsUnder(a, GroupKeys.Bank, GroupKeys.Cash);

    public List<Guid> IdsOf(params AccountNature[] natures) => [.. accounts.Where(a => natures.Contains(Nature(a))).Select(a => a.Id)];
}

/// <summary>
/// Loads the chart, first creating whatever is missing: the standard groups and accounts for a tenant opening its books,
/// and an account for each expense category added since.
/// </summary>
public sealed class ChartOfAccounts(PlatformDbContext db, ITenantContext tenant)
{
    private const AccountNature A = AccountNature.Asset, L = AccountNature.Liability, Q = AccountNature.Equity, I = AccountNature.Income, X = AccountNature.Expense;

    private static readonly (string Key, string Name, AccountNature Nature, string? Parent)[] StandardGroups =
    [
        (GroupKeys.FixedAssets, "Fixed assets", A, null), (GroupKeys.Investments, "Investments", A, null), (GroupKeys.CurrentAssets, "Current assets", A, null),
        (GroupKeys.Stock, "Stock in hand", A, GroupKeys.CurrentAssets), (GroupKeys.Receivables, "Trade receivables", A, GroupKeys.CurrentAssets),
        (GroupKeys.Bank, "Bank accounts", A, GroupKeys.CurrentAssets), (GroupKeys.Cash, "Cash in hand", A, GroupKeys.CurrentAssets),
        (GroupKeys.LoansGiven, "Loans, advances and deposits", A, GroupKeys.CurrentAssets), (GroupKeys.TaxRecoverable, "Taxes recoverable", A, GroupKeys.CurrentAssets),
        (GroupKeys.OtherCurrentAssets, "Other current assets", A, GroupKeys.CurrentAssets),
        (GroupKeys.Capital, "Capital account", Q, null), (GroupKeys.Reserves, "Reserves and surplus", Q, null),
        (GroupKeys.Loans, "Loans and borrowings", L, null), (GroupKeys.CurrentLiabilities, "Current liabilities", L, null),
        (GroupKeys.Payables, "Trade payables", L, GroupKeys.CurrentLiabilities), (GroupKeys.DutiesAndTaxes, "Duties and taxes", L, GroupKeys.CurrentLiabilities),
        (GroupKeys.Provisions, "Provisions", L, GroupKeys.CurrentLiabilities), (GroupKeys.OtherCurrentLiabilities, "Other current liabilities", L, GroupKeys.CurrentLiabilities),
        (GroupKeys.Sales, "Sales", I, null), (GroupKeys.DirectIncome, "Direct income", I, null), (GroupKeys.IndirectIncome, "Indirect income", I, null),
        (GroupKeys.Purchases, "Cost of materials", X, null), (GroupKeys.DirectExpenses, "Direct expenses", X, null), (GroupKeys.IndirectExpenses, "Indirect expenses", X, null),
    ];

    private static readonly (string Code, string Name, string Group, string? Key, PartyKind? Party)[] StandardAccounts =
    [
        ("1000", "Cash", GroupKeys.Cash, AccountKeys.Cash, null), ("1010", "Bank", GroupKeys.Bank, AccountKeys.Bank, null),
        ("1100", "Customers", GroupKeys.Receivables, AccountKeys.Receivables, PartyKind.Customer), ("1200", "Stock in hand", GroupKeys.Stock, AccountKeys.Stock, null),
        ("1300", "Input CGST", GroupKeys.TaxRecoverable, AccountKeys.InputCgst, null), ("1301", "Input SGST", GroupKeys.TaxRecoverable, AccountKeys.InputSgst, null),
        ("1302", "Input IGST", GroupKeys.TaxRecoverable, AccountKeys.InputIgst, null), ("1303", "Other input tax", GroupKeys.TaxRecoverable, AccountKeys.InputOther, null),
        ("1310", "TDS receivable", GroupKeys.TaxRecoverable, AccountKeys.TdsReceivable, null),
        ("1500", "Furniture and equipment", GroupKeys.FixedAssets, null, null), ("1590", "Accumulated depreciation", GroupKeys.FixedAssets, null, null),
        ("2000", "Vendors", GroupKeys.Payables, AccountKeys.Payables, PartyKind.Vendor),
        ("2010", "Employee claims and advances", GroupKeys.OtherCurrentLiabilities, AccountKeys.Employees, PartyKind.Employee),
        ("2020", "Salaries payable", GroupKeys.OtherCurrentLiabilities, null, null),
        ("2100", "Output CGST", GroupKeys.DutiesAndTaxes, AccountKeys.OutputCgst, null), ("2101", "Output SGST", GroupKeys.DutiesAndTaxes, AccountKeys.OutputSgst, null),
        ("2102", "Output IGST", GroupKeys.DutiesAndTaxes, AccountKeys.OutputIgst, null), ("2103", "Other output tax", GroupKeys.DutiesAndTaxes, AccountKeys.OutputOther, null),
        ("2110", "TDS payable", GroupKeys.DutiesAndTaxes, AccountKeys.TdsPayable, null), ("2500", "Bank loan", GroupKeys.Loans, null, null),
        ("3000", "Owner's capital", GroupKeys.Capital, null, null), ("3010", "Drawings", GroupKeys.Capital, null, null),
        ("3100", "Profit brought forward", GroupKeys.Reserves, AccountKeys.ProfitBroughtForward, null),
        ("3900", "Opening balance difference", GroupKeys.Capital, AccountKeys.OpeningDifference, null),
        ("4000", "Sales", GroupKeys.Sales, AccountKeys.Sales, null), ("4100", "Interest received", GroupKeys.IndirectIncome, null, null),
        ("4900", "Rounding off", GroupKeys.IndirectIncome, AccountKeys.RoundOff, null),
        ("5000", "Change in stock", GroupKeys.Purchases, AccountKeys.StockChange, null),
        ("6000", "General expenses", GroupKeys.IndirectExpenses, AccountKeys.GeneralExpenses, null), ("6010", "Salaries", GroupKeys.IndirectExpenses, null, null),
        ("6020", "Rent", GroupKeys.IndirectExpenses, null, null), ("6030", "Bank charges", GroupKeys.IndirectExpenses, null, null),
        ("6040", "Interest paid", GroupKeys.IndirectExpenses, null, null), ("6050", "Depreciation", GroupKeys.IndirectExpenses, null, null),
    ];

    private Chart? loaded;

    public async Task<Chart> LoadAsync(CancellationToken ct)
    {
        if (loaded is not null) return loaded;
        if (await MissingAsync(ct)) await CreateMissingAsync(ct);
        return loaded = new Chart(await db.Set<AccountGroup>().AsNoTracking().OrderBy(g => g.SortOrder).ThenBy(g => g.Name).ToListAsync(ct),
            await db.Set<LedgerAccount>().AsNoTracking().Include(a => a.BankAccount).OrderBy(a => a.Code).ToListAsync(ct));
    }

    private async Task<bool> MissingAsync(CancellationToken ct) =>
        !await db.Set<LedgerAccount>().AnyAsync(a => a.SystemKey == AccountKeys.GeneralExpenses, ct) || await WithoutRule().AnyAsync(ct);

    private IQueryable<ExpenseCategory> WithoutRule()
    {
        var ruled = db.Set<PostingRule>().Where(r => r.Kind == RuleKinds.ExpenseCategory).Select(r => r.Key);
        return db.Set<ExpenseCategory>().Where(c => !ruled.Contains(c.Id.ToString()));
    }

    private async Task CreateMissingAsync(CancellationToken ct)
    {
        // Two people opening the books at once must not both create the chart.
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var lockName = $"finance-chart:{tenant.TenantId:N}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockName}, 0))", ct);

        var groups = await db.Set<AccountGroup>().Where(g => g.SystemKey != null).ToDictionaryAsync(g => g.SystemKey!, ct);
        if (groups.Count == 0)
        {
            foreach (var (g, i) in StandardGroups.Select((g, i) => (g, i)))
            {
                groups[g.Key] = new AccountGroup { Name = g.Name, Nature = g.Nature, SystemKey = g.Key, ParentId = g.Parent is null ? null : groups[g.Parent].Id, SortOrder = (i + 1) * 10 };
                db.Add(groups[g.Key]);
            }

            foreach (var a in StandardAccounts)
                db.Add(new LedgerAccount { Code = a.Code, Name = a.Name, GroupId = groups[a.Group].Id, SystemKey = a.Key, PartyKind = a.Party });
            await db.SaveChangesAsync(ct);
        }

        var categories = await WithoutRule().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);
        if (categories.Count > 0)
        {
            var codes = (await db.Set<LedgerAccount>().Select(a => a.Code).ToListAsync(ct)).ToHashSet();
            foreach (var c in categories)
            {
                var (group, next) = c.Code switch
                {
                    "MATERIAL" => (GroupKeys.Purchases, 5010),
                    "SUBCON" or "SITE" => (GroupKeys.DirectExpenses, 5500),
                    _ => (GroupKeys.IndirectExpenses, 6100),
                };
                while (!codes.Add(next.ToString())) next++;
                var account = new LedgerAccount { Code = next.ToString(), Name = c.Name, GroupId = groups[group].Id };
                db.Add(account);
                db.Add(new PostingRule { Kind = RuleKinds.ExpenseCategory, Key = c.Id.ToString(), AccountId = account.Id });
            }

            await db.SaveChangesAsync(ct);
        }

        if (tx is not null) await tx.CommitAsync(ct);
    }
}
