using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Finance.Domain;

namespace Platform.Modules.Finance.Services;

public sealed record TrialBalanceRow(Guid? Id, string? Code, string Name, string Group, AccountNature Nature, decimal OpeningDebit, decimal OpeningCredit,
    decimal Debit, decimal Credit, decimal ClosingDebit, decimal ClosingCredit);

public sealed record TrialBalanceDto(DateOnly From, DateOnly To, DateOnly YearStart, List<TrialBalanceRow> Rows, decimal OpeningDebit, decimal OpeningCredit,
    decimal Debit, decimal Credit, decimal ClosingDebit, decimal ClosingCredit);

/// <summary>One row of a statement: a group heading with its total, an account under it, or a computed total.</summary>
public sealed record StatementRow(string Kind, int Depth, Guid? AccountId, string Name, decimal Amount, decimal Previous);

public sealed record StatementSection(string Key, string Title, List<StatementRow> Rows, decimal Amount, decimal Previous);

public sealed record ProfitLossDto(DateOnly From, DateOnly To, DateOnly PreviousFrom, DateOnly PreviousTo, StatementSection DirectIncome, StatementSection DirectExpenses,
    decimal GrossProfit, decimal PreviousGrossProfit, StatementSection IndirectIncome, StatementSection IndirectExpenses, decimal NetProfit, decimal PreviousNetProfit);

public sealed record BalanceSheetDto(DateOnly AsOf, DateOnly PreviousAsOf, DateOnly YearStart, StatementSection Assets, StatementSection Liabilities, StatementSection Equity,
    decimal OpeningDifference, decimal Difference);

public sealed record CashFlowDto(DateOnly From, DateOnly To, decimal Opening, StatementSection Operating, StatementSection Investing, StatementSection Financing,
    decimal NetChange, decimal Closing, List<StatementRow> Accounts);

/// <summary>Trial balance, profit and loss, balance sheet and cash flow, all summed from the general ledger.</summary>
public sealed class FinancialStatements(Books books)
{
    /// <summary>
    /// Income and expense accounts start each financial year at zero; what earlier years earned is shown against
    /// "Profit brought forward", so no closing entry has to be posted.
    /// </summary>
    public async Task<TrialBalanceDto> TrialBalanceAsync(Guid? companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var chart = await books.ChartAsync(ct);
        var yearStart = await books.YearStartAsync(companyId, from, ct);
        var sums = await (await books.PostingsAsync(companyId, ct)).Where(p => p.Date <= to).GroupBy(p => p.AccountId)
            .Select(g => new
            {
                g.Key,
                Before = g.Sum(p => p.Date < from ? p.Debit - p.Credit : 0),
                BeforeYear = g.Sum(p => p.Date < yearStart ? p.Debit - p.Credit : 0),
                Debit = g.Sum(p => p.Date >= from ? p.Debit : 0),
                Credit = g.Sum(p => p.Date >= from ? p.Credit : 0),
            }).ToDictionaryAsync(x => x.Key, ct);

        var broughtForward = chart.IdsOf(AccountNature.Income, AccountNature.Expense).Sum(id => sums.GetValueOrDefault(id)?.BeforeYear ?? 0);
        var rows = new List<TrialBalanceRow>();
        foreach (var a in chart.Accounts)
        {
            var s = sums.GetValueOrDefault(a.Id);
            var nature = chart.Nature(a);
            var opening = (s?.Before ?? 0) - (nature is AccountNature.Income or AccountNature.Expense ? s?.BeforeYear ?? 0 : 0);
            if (a.SystemKey == AccountKeys.ProfitBroughtForward) opening += broughtForward;
            var (debit, credit) = (s?.Debit ?? 0, s?.Credit ?? 0);
            if (opening == 0 && debit == 0 && credit == 0) continue;
            var closing = opening + debit - credit;
            rows.Add(new TrialBalanceRow(a.Id, a.Code, a.Name, chart.Group(a.GroupId).Name, nature, Dr(opening), Cr(opening), debit, credit, Dr(closing), Cr(closing)));
        }

        return new TrialBalanceDto(from, to, yearStart, rows, rows.Sum(r => r.OpeningDebit), rows.Sum(r => r.OpeningCredit), rows.Sum(r => r.Debit), rows.Sum(r => r.Credit),
            rows.Sum(r => r.ClosingDebit), rows.Sum(r => r.ClosingCredit));
    }

    public async Task<ProfitLossDto> ProfitLossAsync(Guid? companyId, Guid? projectId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var chart = await books.ChartAsync(ct);
        var (prevFrom, prevTo) = (from.AddYears(-1), to.AddYears(-1));
        var ids = chart.IdsOf(AccountNature.Income, AccountNature.Expense);
        var q = (await books.PostingsAsync(companyId, ct)).Where(p => p.Date >= prevFrom && p.Date <= to && ids.Contains(p.AccountId));
        if (projectId is not null) q = q.Where(p => p.ProjectId == projectId);
        var sums = await q.GroupBy(p => p.AccountId).Select(g => new
        {
            g.Key,
            Now = g.Sum(p => p.Date >= from ? p.Debit - p.Credit : 0),
            Previous = g.Sum(p => p.Date <= prevTo ? p.Debit - p.Credit : 0),
        }).ToDictionaryAsync(x => x.Key, x => (x.Now, x.Previous), ct);

        StatementSection Part(string key, string title, AccountNature nature, bool direct)
        {
            string[] own = nature == AccountNature.Income ? [GroupKeys.Sales, GroupKeys.DirectIncome] : [GroupKeys.Purchases, GroupKeys.DirectExpenses];
            return Section(chart, key, title, sums, g => g.Nature == nature && own.Contains(g.SystemKey) == direct, nature == AccountNature.Income ? -1 : 1);
        }

        var income = Part("direct-income", "Income from operations", AccountNature.Income, true);
        var cost = Part("direct-expenses", "Direct costs", AccountNature.Expense, true);
        var other = Part("indirect-income", "Other income", AccountNature.Income, false);
        var overheads = Part("indirect-expenses", "Overheads", AccountNature.Expense, false);
        var (gross, previousGross) = (income.Amount - cost.Amount, income.Previous - cost.Previous);
        return new ProfitLossDto(from, to, prevFrom, prevTo, income, cost, gross, previousGross, other, overheads,
            gross + other.Amount - overheads.Amount, previousGross + other.Previous - overheads.Previous);
    }

    /// <summary>As of a day, beside the end of the year before.</summary>
    public async Task<BalanceSheetDto> BalanceSheetAsync(Guid? companyId, DateOnly asOf, CancellationToken ct)
    {
        var chart = await books.ChartAsync(ct);
        var yearStart = await books.YearStartAsync(companyId, asOf, ct);
        var previousAsOf = yearStart.AddDays(-1);
        var previousYearStart = await books.YearStartAsync(companyId, previousAsOf, ct);
        var sums = await (await books.PostingsAsync(companyId, ct)).Where(p => p.Date <= asOf).GroupBy(p => p.AccountId).Select(g => new
        {
            g.Key,
            Now = g.Sum(p => p.Debit - p.Credit),
            Previous = g.Sum(p => p.Date <= previousAsOf ? p.Debit - p.Credit : 0),
            BeforePrevious = g.Sum(p => p.Date < previousYearStart ? p.Debit - p.Credit : 0),
        }).ToListAsync(ct);

        var profitIds = chart.IdsOf(AccountNature.Income, AccountNature.Expense).ToHashSet();
        var profit = sums.Where(s => profitIds.Contains(s.Key)).ToList();
        var balances = sums.Where(s => !profitIds.Contains(s.Key)).ToDictionary(s => s.Key, s => (s.Now, s.Previous));

        // Profit earned up to the start of each column's year is brought forward; the rest is that year's profit.
        var forward = chart[AccountKeys.ProfitBroughtForward].Id;
        var own = balances.GetValueOrDefault(forward);
        balances[forward] = (own.Now + profit.Sum(p => p.Previous), own.Previous + profit.Sum(p => p.BeforePrevious));
        var thisYear = -profit.Sum(p => p.Now - p.Previous);
        var lastYear = -profit.Sum(p => p.Previous - p.BeforePrevious);

        var assets = Section(chart, "assets", "Assets", balances, g => g.Nature == AccountNature.Asset, 1);
        var liabilities = Section(chart, "liabilities", "Liabilities", balances, g => g.Nature == AccountNature.Liability, -1);
        var equity = Section(chart, "equity", "Equity", balances, g => g.Nature == AccountNature.Equity, -1);
        if (thisYear != 0 || lastYear != 0) equity.Rows.Add(new StatementRow("group", 0, null, "Profit for the year", thisYear, lastYear));
        equity = equity with { Amount = equity.Amount + thisYear, Previous = equity.Previous + lastYear };
        return new BalanceSheetDto(asOf, previousAsOf, yearStart, assets, liabilities, equity, -balances.GetValueOrDefault(chart[AccountKeys.OpeningDifference].Id).Now,
            assets.Amount - liabilities.Amount - equity.Amount);
    }

    /// <summary>
    /// Direct method: every entry that moved cash or bank, by the account on its other side. Transfers between cash and bank
    /// accounts have no other side and drop out.
    /// </summary>
    public async Task<CashFlowDto> CashFlowAsync(Guid? companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var chart = await books.ChartAsync(ct);
        var money = chart.Accounts.Where(chart.IsMoney).Select(a => a.Id).ToList();
        var all = await books.PostingsAsync(companyId, ct);
        var own = await all.Where(p => p.Date <= to && money.Contains(p.AccountId)).GroupBy(p => p.AccountId)
            .Select(g => new { g.Key, Opening = g.Sum(p => p.Date < from ? p.Debit - p.Credit : 0), Closing = g.Sum(p => p.Debit - p.Credit) }).ToDictionaryAsync(x => x.Key, ct);

        var period = all.Where(p => p.Date >= from && p.Date <= to);
        var moved = period.Where(p => money.Contains(p.AccountId)).Select(p => new { p.SourceType, p.SourceId });
        var other = await period.Where(p => !money.Contains(p.AccountId) && moved.Any(m => m.SourceType == p.SourceType && m.SourceId == p.SourceId))
            .GroupBy(p => p.AccountId).Select(g => new { g.Key, Amount = g.Sum(p => p.Credit - p.Debit) }).ToListAsync(ct);

        StatementSection Activity(string key, string title, Func<LedgerAccount, bool> include)
        {
            var rows = other.Select(o => (Account: chart.Find(o.Key)!, o.Amount)).Where(o => o.Amount != 0 && include(o.Account))
                .OrderByDescending(o => o.Amount).Select(o => new StatementRow("account", 0, o.Account.Id, o.Account.Name, o.Amount, 0)).ToList();
            return new StatementSection(key, title, rows, rows.Sum(r => r.Amount), 0);
        }

        bool Investing(LedgerAccount a) => chart.IsUnder(a, GroupKeys.FixedAssets, GroupKeys.Investments);
        bool Financing(LedgerAccount a) => chart.IsUnder(a, GroupKeys.Loans, GroupKeys.Capital, GroupKeys.Reserves);
        var operating = Activity("operating", "Operating activities", a => !Investing(a) && !Financing(a));
        var investing = Activity("investing", "Investing activities", Investing);
        var financing = Activity("financing", "Financing activities", Financing);
        var accounts = chart.Accounts.Where(a => own.ContainsKey(a.Id)).Select(a => new StatementRow("account", 0, a.Id, a.Name, own[a.Id].Closing, own[a.Id].Opening)).ToList();
        return new CashFlowDto(from, to, accounts.Sum(a => a.Previous), operating, investing, financing, operating.Amount + investing.Amount + financing.Amount,
            accounts.Sum(a => a.Amount), accounts);
    }

    /// <summary>Net profit of each year for its own company, for the year-end page.</summary>
    public async Task<Dictionary<Guid, decimal>> NetProfitsAsync(IQueryable<FinancialYear> years, CancellationToken ct)
    {
        var ids = (await books.ChartAsync(ct)).IdsOf(AccountNature.Income, AccountNature.Expense);
        var postings = (await books.PostingsAsync(null, ct)).Where(p => ids.Contains(p.AccountId));
        return await years.SelectMany(y => postings.Where(p => p.CompanyId == y.CompanyId && p.Date >= y.StartDate && p.Date <= y.EndDate), (y, p) => new { y.Id, Amount = p.Credit - p.Debit })
            .GroupBy(x => x.Id).Select(g => new { g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
    }

    /// <summary>Groups with their accounts, depth first; what is zero in both columns is left out.</summary>
    private static StatementSection Section(Chart chart, string key, string title, IReadOnlyDictionary<Guid, (decimal Now, decimal Previous)> sums,
        Func<AccountGroup, bool> root, int sign)
    {
        var rows = new List<StatementRow>();
        (decimal, decimal) Add(AccountGroup g, int depth)
        {
            var at = rows.Count;
            decimal now = 0, previous = 0;
            foreach (var a in chart.Accounts.Where(a => a.GroupId == g.Id))
            {
                var s = sums.GetValueOrDefault(a.Id);
                if (s.Now == 0 && s.Previous == 0) continue;
                rows.Add(new StatementRow("account", depth + 1, a.Id, a.Name, sign * s.Now, sign * s.Previous));
                now += sign * s.Now;
                previous += sign * s.Previous;
            }

            foreach (var child in chart.Groups.Where(c => c.ParentId == g.Id))
            {
                var (n, p) = Add(child, depth + 1);
                now += n;
                previous += p;
            }

            if (rows.Count > at) rows.Insert(at, new StatementRow("group", depth, null, g.Name, now, previous));
            return (now, previous);
        }

        decimal total = 0, totalPrevious = 0;
        foreach (var g in chart.Groups.Where(g => g.ParentId is null && root(g)))
        {
            var (n, p) = Add(g, 0);
            total += n;
            totalPrevious += p;
        }

        return new StatementSection(key, title, rows, total, totalPrevious);
    }

    private static decimal Dr(decimal balance) => Math.Max(balance, 0);
    private static decimal Cr(decimal balance) => Math.Max(-balance, 0);
}
