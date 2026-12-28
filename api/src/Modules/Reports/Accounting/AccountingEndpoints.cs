using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.People.Domain;
using Platform.Modules.Sales.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Reports.Accounting;

public sealed record MappingRow(string Key, string Code, string Name, string? Ledger);

public sealed record MappingItem(string Key, string? Ledger);

public sealed record MappingSummary(string Type, int Total, int Mapped);

public sealed record VoucherDto(
    string SourceType, Guid SourceId, string DocumentNo, DateOnly Date, string VoucherType, string Party, string? CostCentre, string Narration,
    List<VoucherLine> Lines, decimal Debit, decimal Credit, bool Balanced, bool Mapped, Guid? EntryId, string? ExportNo, string? ExternalReference);

/// <summary>One row per voucher line: the layout an accounting package imports.</summary>
public sealed record VoucherFileRow(string ExportNo, DateOnly Date, string VoucherType, string DocumentNo, string Ledger, decimal Debit, decimal Credit,
    string? CostCentre, string Narration, string SourceType, Guid SourceId);

public sealed record ExportRequest(DateOnly From, DateOnly To);

public sealed record ExportDto(Guid Id, string ExportNo, DateOnly From, DateOnly To, int Documents, decimal TotalDebit, string CreatedByName,
    DateTimeOffset CreatedAt, int Referenced);

public sealed record EntryDto(Guid Id, Guid ExportId, string ExportNo, string SourceType, Guid SourceId, string DocumentNo, DateOnly Date, decimal Amount,
    string? ExternalReference, DateTimeOffset? ReferencedAt);

public sealed record ReferenceRequest(string? ExternalReference);

/// <summary>Ledger mappings, voucher preview and export batches with a trace to the accounting system (PRD section 31).</summary>
internal static class AccountingEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/accounting").WithTags("Accounting").RequirePermission(Permissions.Accounting.Export);

        group.MapGet("/mappings", async (PlatformDbContext db, CancellationToken ct) =>
        {
            var mapped = await db.Set<AccountingMapping>().AsNoTracking().GroupBy(m => m.Type).Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            var result = new List<MappingSummary>();
            foreach (var type in MappingTypes.All)
            {
                result.Add(new MappingSummary(type, (await Candidates(db, type, ct)).Count, mapped.GetValueOrDefault(type)));
            }

            return result;
        });

        group.MapGet("/mappings/{type}", async (string type, PlatformDbContext db, CancellationToken ct) =>
        {
            if (!MappingTypes.All.Contains(type)) return Results.NotFound();
            var ledgers = await db.Set<AccountingMapping>().AsNoTracking().Where(m => m.Type == type).ToDictionaryAsync(m => m.Key, m => m.Ledger, ct);
            var rows = (await Candidates(db, type, ct)).Select(c => new MappingRow(c.Key, c.Code, c.Name, ledgers.GetValueOrDefault(c.Key))).ToList();
            return Results.Ok(rows);
        });

        // Saves the rows sent; a blank ledger removes the mapping. Rows not sent are left alone.
        group.MapPut("/mappings/{type}", async (string type, List<MappingItem> items, PlatformDbContext db, CancellationToken ct) =>
        {
            if (!MappingTypes.All.Contains(type)) return Results.NotFound();
            var keys = (await Candidates(db, type, ct)).Select(c => c.Key).ToHashSet();
            var unknown = items.Where(i => !keys.Contains(i.Key)).Select(i => i.Key).ToList();
            if (unknown.Count > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["key"] = [$"Unknown {type}: {string.Join(", ", unknown.Take(5))}"] });
            if (items.Any(i => i.Ledger?.Trim().Length > 200))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["ledger"] = ["Ledger names can be up to 200 characters."] });

            var existing = await db.Set<AccountingMapping>().Where(m => m.Type == type).ToDictionaryAsync(m => m.Key, ct);
            foreach (var item in items.DistinctBy(i => i.Key))
            {
                var ledger = item.Ledger?.Trim();
                var current = existing.GetValueOrDefault(item.Key);
                if (string.IsNullOrEmpty(ledger))
                {
                    if (current is not null) db.Remove(current);
                }
                else if (current is null) db.Add(new AccountingMapping { Type = type, Key = item.Key, Ledger = ledger });
                else current.Ledger = ledger;
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapGet("/vouchers", async (DateOnly from, DateOnly to, bool? pending, string? format, VoucherBuilder builder, PlatformDbContext db, CancellationToken ct) =>
        {
            if (to < from || to.DayNumber - from.DayNumber > 366) return Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["Pick a period of up to a year."] });
            var vouchers = await builder.BuildAsync(from, to, ct);
            var ids = vouchers.Select(v => v.SourceId).ToList();
            var entries = await db.Set<AccountingEntry>().AsNoTracking().Where(e => ids.Contains(e.SourceId))
                .Join(db.Set<AccountingExport>(), e => e.ExportId, x => x.Id, (e, x) => new { e.Id, e.SourceType, e.SourceId, x.ExportNo, e.ExternalReference })
                .ToListAsync(ct);
            var bySource = entries.ToDictionary(e => (e.SourceType, e.SourceId));
            var rows = vouchers.Select(v =>
            {
                var e = bySource.GetValueOrDefault((v.SourceType, v.SourceId));
                return new VoucherDto(v.SourceType, v.SourceId, v.DocumentNo, v.Date, v.VoucherType, v.Party, v.CostCentre, v.Narration, v.Lines,
                    v.Debit, v.Credit, v.Balanced, v.Mapped, e?.Id, e?.ExportNo, e?.ExternalReference);
            }).Where(v => pending != true || v.ExportNo is null).ToList();
            return Export.File(rows.SelectMany(v => FileRows(v.ExportNo ?? "", Strip(v))), format, $"vouchers-{from:yyyyMMdd}-{to:yyyyMMdd}")
                ?? Results.Ok(rows);
        });

        // Exports every voucher in the period that has not been exported before. Refused while any is unmapped or unbalanced,
        // so the accounting system never receives a half-mapped batch.
        group.MapPost("/exports", async (ExportRequest r, VoucherBuilder builder, PlatformDbContext db, ITenantContext context, CancellationToken ct) =>
        {
            if (r.To < r.From || r.To.DayNumber - r.From.DayNumber > 366)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["Pick a period of up to a year."] });
            var vouchers = await builder.BuildAsync(r.From, r.To, ct);
            var ids = vouchers.Select(v => v.SourceId).ToList();
            var done = (await db.Set<AccountingEntry>().AsNoTracking().Where(e => ids.Contains(e.SourceId)).Select(e => new { e.SourceType, e.SourceId }).ToListAsync(ct))
                .Select(e => (e.SourceType, e.SourceId)).ToHashSet();
            var pending = vouchers.Where(v => !done.Contains((v.SourceType, v.SourceId))).ToList();
            if (pending.Count == 0) return Results.Problem(title: "Every document in this period has already been exported.", statusCode: 409);

            var unmapped = pending.SelectMany(v => v.Lines.Where(l => l.Ledger is null)).Select(l => $"{l.Type}: {l.Name}").Distinct().ToList();
            if (unmapped.Count > 0)
            {
                return Results.Problem(title: $"Map {unmapped.Count} ledger{(unmapped.Count == 1 ? "" : "s")} before exporting.",
                    detail: string.Join("; ", unmapped.Take(10)) + (unmapped.Count > 10 ? "; …" : ""), statusCode: 422);
            }

            var unbalanced = pending.Where(v => !v.Balanced).Select(v => v.DocumentNo).ToList();
            if (unbalanced.Count > 0)
                return Results.Problem(title: "Some vouchers do not balance.", detail: string.Join(", ", unbalanced.Take(10)), statusCode: 422);

            var year = r.To.Year;
            var count = await db.Set<AccountingExport>().CountAsync(x => x.ExportNo.StartsWith($"ACC-{year}-"), ct);
            var export = new AccountingExport
            {
                ExportNo = $"ACC-{year}-{count + 1:0000}", From = r.From, To = r.To, CreatedByName = context.UserName ?? "",
                Documents = pending.Count, TotalDebit = pending.Sum(v => v.Debit),
            };
            db.Add(export);
            foreach (var v in pending)
            {
                db.Add(new AccountingEntry
                {
                    ExportId = export.Id, SourceType = v.SourceType, SourceId = v.SourceId, DocumentNo = v.DocumentNo, Date = v.Date, Amount = v.Debit,
                    VoucherJson = JsonSerializer.Serialize(v, Json),
                });
            }

            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/accounting/exports/{export.Id}", ToDto(export, 0));
        });

        group.MapGet("/exports", async (PlatformDbContext db, CancellationToken ct) =>
        {
            var referenced = await db.Set<AccountingEntry>().AsNoTracking().Where(e => e.ExternalReference != null).GroupBy(e => e.ExportId)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            var exports = await db.Set<AccountingExport>().AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync(ct);
            return exports.Select(x => ToDto(x, referenced.GetValueOrDefault(x.Id))).ToList();
        });

        group.MapGet("/exports/{id:guid}/entries", async (Guid id, PlatformDbContext db, CancellationToken ct) =>
            await Entries(db, db.Set<AccountingEntry>().Where(e => e.ExportId == id).OrderBy(e => e.Date).ThenBy(e => e.DocumentNo)).ToListAsync(ct));

        // The batch exactly as exported, as CSV (default) or Excel.
        group.MapGet("/exports/{id:guid}/file", async (Guid id, string? format, PlatformDbContext db, CancellationToken ct) =>
        {
            var export = await db.Set<AccountingExport>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (export is null) return Results.NotFound();
            var stored = await db.Set<AccountingEntry>().AsNoTracking().Where(e => e.ExportId == id).OrderBy(e => e.Date).ThenBy(e => e.DocumentNo)
                .Select(e => e.VoucherJson).ToListAsync(ct);
            var rows = stored.Select(j => JsonSerializer.Deserialize<Voucher>(j, Json)!).SelectMany(v => FileRows(export.ExportNo, v));
            return Export.File(rows, format is "xlsx" ? "xlsx" : "csv", export.ExportNo)!;
        });

        // Trace: where a document went and what the accounting system called it.
        group.MapGet("/entries", async (Guid? sourceId, string? search, PlatformDbContext db, CancellationToken ct) =>
        {
            var q = db.Set<AccountingEntry>().AsQueryable();
            if (sourceId is not null) q = q.Where(e => e.SourceId == sourceId);
            var term = search?.Trim();
            if (!string.IsNullOrEmpty(term)) q = q.Where(e => e.DocumentNo.Contains(term) || (e.ExternalReference != null && e.ExternalReference.Contains(term)));
            return await Entries(db, q.OrderByDescending(e => e.Date).Take(200)).ToListAsync(ct);
        });

        group.MapPut("/entries/{id:guid}/reference", async (Guid id, ReferenceRequest r, PlatformDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var entry = await db.Set<AccountingEntry>().SingleOrDefaultAsync(e => e.Id == id, ct);
            if (entry is null) return Results.NotFound();
            var reference = string.IsNullOrWhiteSpace(r.ExternalReference) ? null : r.ExternalReference.Trim();
            if (reference?.Length > 100) return Results.ValidationProblem(new Dictionary<string, string[]> { ["externalReference"] = ["Up to 100 characters."] });
            entry.ExternalReference = reference;
            entry.ReferencedAt = reference is null ? null : clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static IQueryable<EntryDto> Entries(PlatformDbContext db, IQueryable<AccountingEntry> entries) => entries.AsNoTracking()
        .Join(db.Set<AccountingExport>(), e => e.ExportId, x => x.Id, (e, x) => new EntryDto(e.Id, e.ExportId, x.ExportNo, e.SourceType, e.SourceId,
            e.DocumentNo, e.Date, e.Amount, e.ExternalReference, e.ReferencedAt));

    private static Voucher Strip(VoucherDto v) =>
        new(v.SourceType, v.SourceId, v.DocumentNo, v.Date, v.VoucherType, v.Party, v.CostCentre, v.Narration, v.Lines);

    private static IEnumerable<VoucherFileRow> FileRows(string exportNo, Voucher v) => v.Lines.Select(l => new VoucherFileRow(
        exportNo, v.Date, v.VoucherType, v.DocumentNo, l.Ledger ?? $"(unmapped {l.Type}: {l.Name})", l.Debit, l.Credit, v.CostCentre, v.Narration,
        v.SourceType, v.SourceId));

    private static ExportDto ToDto(AccountingExport x, int referenced) =>
        new(x.Id, x.ExportNo, x.From, x.To, x.Documents, x.TotalDebit, x.CreatedByName, x.CreatedAt, referenced);

    private sealed record Candidate(string Key, string Code, string Name);

    private static async Task<List<Candidate>> Candidates(PlatformDbContext db, string type, CancellationToken ct) => type switch
    {
        MappingTypes.Customer => await db.Set<Customer>().AsNoTracking().OrderBy(c => c.LegalName)
            .Select(c => new Candidate(c.Id.ToString(), c.Code, c.LegalName)).ToListAsync(ct),
        MappingTypes.Vendor => await db.Set<Vendor>().AsNoTracking().OrderBy(c => c.LegalName)
            .Select(c => new Candidate(c.Id.ToString(), c.Code, c.LegalName)).ToListAsync(ct),
        MappingTypes.Employee => await db.Set<Employee>().AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new Candidate(c.Id.ToString(), c.Code, c.Name)).ToListAsync(ct),
        MappingTypes.Tax => [
            .. await db.Set<TaxAddition>().AsNoTracking().OrderBy(c => c.Code).Select(c => new Candidate(c.Id.ToString(), c.Code, c.Name)).ToListAsync(ct),
            .. await db.Set<TaxDeduction>().AsNoTracking().OrderBy(c => c.Code).Select(c => new Candidate(c.Id.ToString(), c.Code, c.Name)).ToListAsync(ct),
        ],
        MappingTypes.ExpenseCategory => await db.Set<ExpenseCategory>().AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new Candidate(c.Id.ToString(), c.Code, c.Name)).ToListAsync(ct),
        MappingTypes.Project => await db.Set<Project>().AsNoTracking().OrderBy(c => c.Code)
            .Select(c => new Candidate(c.Id.ToString(), c.Code, c.Name)).ToListAsync(ct),
        MappingTypes.PaymentMode => [.. Enum.GetNames<PaymentMode>().Select(m => new Candidate(m, m, m))],
        MappingTypes.General => [.. VoucherBuilder.GeneralLedgers.Select(g => new Candidate(g.Key, g.Key, g.Name))],
        MappingTypes.Account => await db.Set<LedgerAccount>().AsNoTracking().Where(a => a.PartyKind == null).OrderBy(a => a.Code)
            .Select(a => new Candidate(a.Id.ToString(), a.Code, a.Name)).ToListAsync(ct),
        _ => [],
    };
}
