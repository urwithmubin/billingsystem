using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Finance.Services;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Finance.Endpoints;

public sealed record BankEntry(string SourceType, Guid SourceId, Guid OpenId, DateOnly Date, string VoucherType, string DocumentNo, string? Particulars, string? Narration,
    decimal Deposit, decimal Withdrawal, DateOnly? ClearedOn);

/// <param name="BankBalance">What the bank statement should show: the book balance without entries the bank has not seen yet.</param>
public sealed record ReconciliationDto(Guid AccountId, string AccountName, DateOnly AsOf, decimal BookBalance, decimal DepositsNotCleared, decimal WithdrawalsNotCleared,
    decimal BankBalance, List<BankEntry> Entries);

public sealed record ClearItem(string SourceType, Guid SourceId, DateOnly? ClearedOn);

public sealed record ClearRequest(Guid AccountId, IReadOnlyList<ClearItem> Items);

/// <summary>Bank reconciliation: marks when each entry of a bank account appeared on the bank's own statement.</summary>
internal static class ReconciliationEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        // Everything not cleared by the date, plus (with all=true) what cleared in the 60 days before it, so a mistake can be undone.
        api.MapGet("/finance/bank-reconciliation", async (Guid accountId, Guid? companyId, DateOnly? asOf, bool? all, Books books, PlatformDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var chart = await books.ChartAsync(ct);
            if (chart.Find(accountId) is not { } account || !chart.IsMoney(account)) return Results.NotFound();
            var day = asOf ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var postings = await books.PostingsAsync(companyId, ct);
            var grouped = await postings.Where(p => p.AccountId == accountId && p.Date <= day)
                .GroupBy(p => new { p.SourceType, p.SourceId, p.OpenId, p.Date, p.VoucherType, p.DocumentNo })
                .Select(g => new { g.Key, Amount = g.Sum(p => p.Debit - p.Credit), Narration = g.Max(p => p.Narration) }).ToListAsync(ct);
            var cleared = await db.Set<BankClearance>().AsNoTracking().Where(c => c.AccountId == accountId).ToDictionaryAsync(c => (c.SourceType, c.SourceId), c => c.ClearedOn, ct);
            var rows = grouped.Where(g => g.Amount != 0)
                .Select(g => (g.Key, g.Amount, g.Narration, ClearedOn: cleared.TryGetValue((g.Key.SourceType, g.Key.SourceId), out var on) ? on : (DateOnly?)null)).ToList();
            var open = rows.Where(r => r.ClearedOn is null || r.ClearedOn > day).ToList();
            var shown = rows.Where(r => r.ClearedOn is null || r.ClearedOn > day || (all == true && r.ClearedOn >= day.AddDays(-60))).OrderBy(r => r.Key.Date).ThenBy(r => r.Key.DocumentNo).ToList();

            var ids = shown.Select(r => r.Key.SourceId).ToList();
            var others = ids.Count == 0 ? [] : await postings.Where(p => p.Date <= day && ids.Contains(p.SourceId) && p.AccountId != accountId).ToListAsync(ct);
            var parties = await PartyNames.LoadAsync(db, others.Select(o => o.PartyId), ct);
            var byDocument = others.ToLookup(o => (o.SourceType, o.SourceId));
            var entries = shown.Select(r =>
            {
                var other = byDocument[(r.Key.SourceType, r.Key.SourceId)].OrderByDescending(o => o.PartyId is not null).ThenByDescending(o => o.Debit + o.Credit).FirstOrDefault();
                var name = other is null ? null : other.PartyId is { } p && parties.TryGetValue(p, out var party) ? party.Name : chart.Find(other.AccountId)!.Name;
                return new BankEntry(r.Key.SourceType, r.Key.SourceId, r.Key.OpenId, r.Key.Date, r.Key.VoucherType, r.Key.DocumentNo, name, r.Narration,
                    Math.Max(r.Amount, 0), Math.Max(-r.Amount, 0), r.ClearedOn);
            }).ToList();
            var book = rows.Sum(r => r.Amount);
            var (deposits, withdrawals) = (open.Where(r => r.Amount > 0).Sum(r => r.Amount), -open.Where(r => r.Amount < 0).Sum(r => r.Amount));
            return Results.Ok(new ReconciliationDto(accountId, account.Name, day, book, deposits, withdrawals, book - deposits + withdrawals, entries));
        }).WithTags("Finance").RequirePermission(Permissions.Finance.View, Permissions.Finance.VouchersManage);

        api.MapPut("/finance/bank-reconciliation", async (ClearRequest r, Books books, PlatformDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var chart = await books.ChartAsync(ct);
            if (chart.Find(r.AccountId) is not { } account || !chart.IsMoney(account)) return Results.NotFound();
            var items = (r.Items ?? []).DistinctBy(i => (i.SourceType, i.SourceId)).ToList();
            if (items.Count is 0 or > 1000) return Invalid("Mark between 1 and 1,000 entries.");
            // A day ahead of UTC is still today somewhere the business may be.
            var latest = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(1);
            if (items.Any(i => i.ClearedOn > latest)) return Invalid("The bank date cannot be in the future.");

            var ids = items.Select(i => i.SourceId).ToList();
            var known = (await (await books.PostingsAsync(null, ct)).Where(p => p.AccountId == r.AccountId && ids.Contains(p.SourceId)).Select(p => new { p.SourceType, p.SourceId }).Distinct().ToListAsync(ct))
                .Select(p => (p.SourceType, p.SourceId)).ToHashSet();
            if (items.Any(i => !known.Contains((i.SourceType, i.SourceId)))) return Invalid("One of the entries is no longer in this account. Refresh the page.");

            var existing = await db.Set<BankClearance>().Where(c => c.AccountId == r.AccountId && ids.Contains(c.SourceId)).ToDictionaryAsync(c => (c.SourceType, c.SourceId), ct);
            foreach (var i in items)
            {
                var current = existing.GetValueOrDefault((i.SourceType, i.SourceId));
                if (i.ClearedOn is not { } day)
                {
                    if (current is not null) db.Remove(current);
                }
                else if (current is null) db.Add(new BankClearance { AccountId = r.AccountId, SourceType = i.SourceType, SourceId = i.SourceId, ClearedOn = day });
                else current.ClearedOn = day;
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).WithTags("Finance").RequirePermission(Permissions.Finance.VouchersManage);
    }

    private static IResult Invalid(string message) => Results.ValidationProblem(new Dictionary<string, string[]> { ["items"] = [message] });
}
