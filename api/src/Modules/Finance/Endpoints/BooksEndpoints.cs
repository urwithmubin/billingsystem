using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Finance.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Finance.Endpoints;

public sealed record DayBookLine(Guid AccountId, string Account, string? Party, decimal Debit, decimal Credit);

public sealed record DayBookEntry(string SourceType, Guid SourceId, Guid OpenId, DateOnly Date, string VoucherType, string DocumentNo, string? Narration, decimal Amount,
    List<DayBookLine> Lines);

public sealed record DayBookDto(DateOnly From, DateOnly To, List<DayBookEntry> Entries, int Page, int PageSize, int Total, decimal Debit, decimal Credit);

public sealed record DayBookFileRow(DateOnly Date, string VoucherType, string DocumentNo, string Account, string? Party, decimal Debit, decimal Credit, string? Narration);

public sealed record LedgerLine(DateOnly Date, string VoucherType, string DocumentNo, string Particulars, string? Narration, decimal Debit, decimal Credit, decimal Balance,
    string SourceType, Guid OpenId);

/// <param name="Shown">Rows returned; fewer than <paramref name="Count"/> when the period is too long to list.</param>
public sealed record LedgerDto(Guid AccountId, string Code, string Name, string Group, AccountNature Nature, PartyKind? PartyKind, bool IsMoney, string? PartyName,
    DateOnly From, DateOnly To, decimal Opening, decimal Debit, decimal Credit, decimal Closing, int Count, int Shown, List<LedgerLine> Lines);

public sealed record PartyBalanceRow(Guid PartyId, string Code, string Name, decimal Opening, decimal Debit, decimal Credit, decimal Closing);

public sealed record StatementFileRow(string Section, string Name, decimal Amount, decimal Previous);

/// <summary>The books: day book, account ledgers, trial balance and the financial statements. Amounts are debit positive unless a statement says otherwise.</summary>
internal static class BooksEndpoints
{
    private const int LedgerLimit = 2_000, FileLimit = 100_000;

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/finance").WithTags("Finance").RequirePermission(Permissions.Finance.View);

        group.MapGet("/day-book", async (DateOnly? from, DateOnly? to, Guid? companyId, string? type, int? page, string? format, Books books, PlatformDbContext db,
            TimeProvider clock, CancellationToken ct) =>
        {
            const int size = 50;
            var end = to ?? Today(clock);
            var start = from ?? end;
            if (Period(start, end) is { } problem) return problem;
            var chart = await books.ChartAsync(ct);
            var q = (await books.PostingsAsync(companyId, ct)).Where(p => p.Date >= start && p.Date <= end);
            if (!string.IsNullOrEmpty(type)) q = q.Where(p => p.VoucherType == type);

            if (format is "csv" or "xlsx")
            {
                var all = await q.OrderBy(p => p.Date).ThenBy(p => p.VoucherType).ThenBy(p => p.DocumentNo).ThenBy(p => p.SourceId).ThenBy(p => p.LineNo).Take(FileLimit).ToListAsync(ct);
                var names = await PartyNames.LoadAsync(db, all.Select(p => p.PartyId), ct);
                return Export.File(all.Select(p => new DayBookFileRow(p.Date, p.VoucherType, p.DocumentNo, chart.Find(p.AccountId)!.Name, Name(names, p.PartyId), p.Debit, p.Credit, p.Narration)),
                    format, $"day-book-{start:yyyyMMdd}-{end:yyyyMMdd}")!;
            }

            var documents = q.GroupBy(p => new { p.Date, p.VoucherType, p.DocumentNo, p.SourceType, p.SourceId }).Select(g => new { g.Key, Debit = g.Sum(p => p.Debit), Credit = g.Sum(p => p.Credit) });
            var totals = await documents.GroupBy(_ => 1).Select(g => new { Count = g.Count(), Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) }).SingleOrDefaultAsync(ct);
            var current = Math.Max(1, page ?? 1);
            var keys = await documents.OrderBy(x => x.Key.Date).ThenBy(x => x.Key.VoucherType).ThenBy(x => x.Key.DocumentNo).ThenBy(x => x.Key.SourceId)
                .Skip((current - 1) * size).Take(size).ToListAsync(ct);
            var ids = keys.Select(k => k.Key.SourceId).ToList();
            var lines = keys.Count == 0 ? [] : await q.Where(p => ids.Contains(p.SourceId)).OrderBy(p => p.LineNo).ToListAsync(ct);
            var parties = await PartyNames.LoadAsync(db, lines.Select(l => l.PartyId), ct);
            var byDocument = lines.ToLookup(l => (l.SourceType, l.SourceId, l.Date));
            var entries = keys.Select(k =>
            {
                var own = byDocument[(k.Key.SourceType, k.Key.SourceId, k.Key.Date)].ToList();
                // The same account can take several lines of one document (tax per invoice line); show it once.
                var merged = own.GroupBy(l => (l.AccountId, l.PartyId, IsDebit: l.Debit > 0)).OrderByDescending(g => g.Key.IsDebit)
                    .Select(g => new DayBookLine(g.Key.AccountId, chart.Find(g.Key.AccountId)!.Name, Name(parties, g.Key.PartyId), g.Sum(l => l.Debit), g.Sum(l => l.Credit))).ToList();
                return new DayBookEntry(k.Key.SourceType, k.Key.SourceId, own[0].OpenId, k.Key.Date, k.Key.VoucherType, k.Key.DocumentNo,
                    own.Select(l => l.Narration).FirstOrDefault(n => !string.IsNullOrEmpty(n)), k.Debit, merged);
            }).ToList();
            return Results.Ok(new DayBookDto(start, end, entries, current, size, totals?.Count ?? 0, totals?.Debit ?? 0, totals?.Credit ?? 0));
        });

        group.MapGet("/ledger", async (Guid accountId, Guid? partyId, Guid? projectId, Guid? companyId, DateOnly? from, DateOnly? to, string? format, Books books,
            PlatformDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var chart = await books.ChartAsync(ct);
            if (chart.Find(accountId) is not { } account) return Results.NotFound();
            var end = to ?? Today(clock);
            var start = from ?? await books.YearStartAsync(companyId, end, ct);
            if (Period(start, end) is { } problem) return problem;
            var nature = chart.Nature(account);
            var all = await books.PostingsAsync(companyId, ct);
            var own = all.Where(p => p.AccountId == accountId && p.Date <= end);
            if (partyId is not null) own = own.Where(p => p.PartyId == partyId);
            if (projectId is not null) own = own.Where(p => p.ProjectId == projectId);

            var yearStart = await books.YearStartAsync(companyId, start, ct);
            var openingLines = nature is AccountNature.Income or AccountNature.Expense ? own.Where(p => p.Date >= yearStart && p.Date < start) : own.Where(p => p.Date < start);
            var opening = await openingLines.SumAsync(p => p.Debit - p.Credit, ct);
            // The trial balance shows what earlier years earned against this account, so its ledger has to start there too.
            if (account.SystemKey == AccountKeys.ProfitBroughtForward && partyId is null && projectId is null)
            {
                var profit = chart.IdsOf(AccountNature.Income, AccountNature.Expense);
                opening += await all.Where(p => p.Date < yearStart && profit.Contains(p.AccountId)).SumAsync(p => p.Debit - p.Credit, ct);
            }

            var period = own.Where(p => p.Date >= start);
            var totals = await period.GroupBy(_ => 1).Select(g => new { Count = g.Count(), Debit = g.Sum(p => p.Debit), Credit = g.Sum(p => p.Credit) }).SingleOrDefaultAsync(ct);
            var limit = format is "csv" or "xlsx" ? FileLimit : LedgerLimit;
            var rows = await period.OrderBy(p => p.Date).ThenBy(p => p.VoucherType).ThenBy(p => p.DocumentNo).ThenBy(p => p.SourceId).ThenBy(p => p.LineNo).Take(limit).ToListAsync(ct);

            // The other side of each entry: the party if there is one, else the largest account opposite.
            var ids = rows.Select(r => r.SourceId).Distinct().ToList();
            var others = ids.Count == 0 ? [] : await all.Where(p => p.Date >= start && p.Date <= end && ids.Contains(p.SourceId)).ToListAsync(ct);
            var parties = await PartyNames.LoadAsync(db, others.Select(o => o.PartyId).Append(partyId), ct);
            var byDocument = others.ToLookup(o => (o.SourceType, o.SourceId, o.Date));
            var running = opening;
            var lines = rows.Select(r =>
            {
                running += r.Debit - r.Credit;
                var opposite = byDocument[(r.SourceType, r.SourceId, r.Date)].Where(o => o.Debit > 0 != r.Debit > 0).OrderByDescending(o => o.PartyId is not null)
                    .ThenByDescending(o => o.Debit + o.Credit).ToList();
                var party = Name(parties, r.PartyId);
                var against = opposite.Count == 0 ? account.Name : Name(parties, opposite[0].PartyId) ?? chart.Find(opposite[0].AccountId)!.Name;
                return new LedgerLine(r.Date, r.VoucherType, r.DocumentNo, partyId is null && party is not null ? party : against, r.Narration, r.Debit, r.Credit, running, r.SourceType, r.OpenId);
            }).ToList();
            if (Export.File(lines.Prepend(new LedgerLine(start, "Opening", "", "Balance brought forward", null, 0, 0, opening, "", Guid.Empty)), format,
                    $"ledger-{account.Code}") is { } file) return file;
            var (debit, credit) = (totals?.Debit ?? 0, totals?.Credit ?? 0);
            return Results.Ok(new LedgerDto(account.Id, account.Code, account.Name, chart.Group(account.GroupId).Name, nature, account.PartyKind, chart.IsMoney(account),
                Name(parties, partyId), start, end, opening, debit, credit, opening + debit - credit, totals?.Count ?? 0, lines.Count, lines));
        });

        // Balance of every customer, vendor or employee in a control account.
        group.MapGet("/party-balances", async (Guid accountId, Guid? companyId, DateOnly? from, DateOnly? to, string? format, Books books, PlatformDbContext db, TimeProvider clock,
            CancellationToken ct) =>
        {
            var chart = await books.ChartAsync(ct);
            if (chart.Find(accountId) is not { PartyKind: not null } account) return Results.NotFound();
            var end = to ?? Today(clock);
            var start = from ?? await books.YearStartAsync(companyId, end, ct);
            var sums = await (await books.PostingsAsync(companyId, ct)).Where(p => p.AccountId == accountId && p.Date <= end).GroupBy(p => p.PartyId).Select(g => new
            {
                g.Key, Opening = g.Sum(p => p.Date < start ? p.Debit - p.Credit : 0), Debit = g.Sum(p => p.Date >= start ? p.Debit : 0), Credit = g.Sum(p => p.Date >= start ? p.Credit : 0),
            }).ToListAsync(ct);
            var parties = await PartyNames.LoadAsync(db, sums.Select(s => s.Key), ct);
            var rows = sums.Where(s => s.Opening != 0 || s.Debit != 0 || s.Credit != 0).Select(s =>
            {
                var party = s.Key is { } id ? parties.GetValueOrDefault(id) : null;
                return new PartyBalanceRow(s.Key ?? Guid.Empty, party?.Code ?? "", party?.Name ?? "Not named", s.Opening, s.Debit, s.Credit, s.Opening + s.Debit - s.Credit);
            }).OrderBy(r => r.Name).ToList();
            return Export.File(rows, format, $"balances-{account.Code}") ?? Results.Ok(rows);
        });

        group.MapGet("/trial-balance", async (DateOnly? from, DateOnly? to, Guid? companyId, string? format, FinancialStatements statements, Books books, TimeProvider clock, CancellationToken ct) =>
        {
            var end = to ?? Today(clock);
            var start = from ?? await books.YearStartAsync(companyId, end, ct);
            if (Period(start, end) is { } problem) return problem;
            var tb = await statements.TrialBalanceAsync(companyId, start, end, ct);
            return Export.File(tb.Rows, format, $"trial-balance-{end:yyyyMMdd}") ?? Results.Ok(tb);
        });

        group.MapGet("/profit-loss", async (DateOnly? from, DateOnly? to, Guid? companyId, Guid? projectId, string? format, FinancialStatements statements, Books books,
            TimeProvider clock, CancellationToken ct) =>
        {
            var end = to ?? Today(clock);
            var start = from ?? await books.YearStartAsync(companyId, end, ct);
            if (Period(start, end, 366) is { } problem) return problem;
            var pl = await statements.ProfitLossAsync(companyId, projectId, start, end, ct);
            return Export.File([.. FileRows(pl.DirectIncome), .. FileRows(pl.DirectExpenses), new StatementFileRow("Gross profit", "", pl.GrossProfit, pl.PreviousGrossProfit),
                .. FileRows(pl.IndirectIncome), .. FileRows(pl.IndirectExpenses), new StatementFileRow("Net profit", "", pl.NetProfit, pl.PreviousNetProfit)], format,
                $"profit-and-loss-{start:yyyyMMdd}-{end:yyyyMMdd}") ?? Results.Ok(pl);
        });

        group.MapGet("/balance-sheet", async (DateOnly? asOf, Guid? companyId, string? format, FinancialStatements statements, TimeProvider clock, CancellationToken ct) =>
        {
            var day = asOf ?? Today(clock);
            var bs = await statements.BalanceSheetAsync(companyId, day, ct);
            return Export.File([.. FileRows(bs.Assets), .. FileRows(bs.Liabilities), .. FileRows(bs.Equity)], format, $"balance-sheet-{day:yyyyMMdd}") ?? Results.Ok(bs);
        });

        group.MapGet("/cash-flow", async (DateOnly? from, DateOnly? to, Guid? companyId, string? format, FinancialStatements statements, Books books, TimeProvider clock, CancellationToken ct) =>
        {
            var end = to ?? Today(clock);
            var start = from ?? await books.YearStartAsync(companyId, end, ct);
            if (Period(start, end) is { } problem) return problem;
            var cf = await statements.CashFlowAsync(companyId, start, end, ct);
            return Export.File([new StatementFileRow("Opening cash and bank", "", cf.Opening, 0), .. FileRows(cf.Operating), .. FileRows(cf.Investing), .. FileRows(cf.Financing),
                new StatementFileRow("Closing cash and bank", "", cf.Closing, 0)], format, $"cash-flow-{start:yyyyMMdd}-{end:yyyyMMdd}") ?? Results.Ok(cf);
        });
    }

    private static IEnumerable<StatementFileRow> FileRows(StatementSection s) =>
        s.Rows.Where(r => r.AccountId is not null || r.Name == "Profit for the year").Select(r => new StatementFileRow(s.Title, r.Name, r.Amount, r.Previous))
            .Append(new StatementFileRow($"Total {s.Title.ToLowerInvariant()}", "", s.Amount, s.Previous));

    private static string? Name(Dictionary<Guid, PartyName> parties, Guid? id) => id is { } p ? parties.GetValueOrDefault(p)?.Name : null;

    private static IResult? Period(DateOnly from, DateOnly to, int days = 366 * 5) =>
        to < from ? Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["The end date is before the start date."] })
        : to.DayNumber - from.DayNumber > days ? Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = [$"Pick a period of up to {(days > 366 ? "five years" : "a year")}."] })
        : null;

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
}
