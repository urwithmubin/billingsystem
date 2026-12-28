using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Endpoints;

/// <summary>
/// Quotes from a spreadsheet, one row for each line. Rows with the same quote number make one quote and the first row gives
/// its details; a row without a number is a quote of its own and gets the next number. Known numbers are skipped.
/// </summary>
internal static class QuoteImport
{
    private const int MaxQuotes = 1000;

    private static readonly ImportColumn[] Columns =
    [
        new("Quote number", Hint: "Blank gives the next number. Repeat it for each line of a quote.", Example: "QT-000179"),
        new("Quote date", true, Hint: "yyyy-mm-dd or dd/mm/yyyy.", Example: "2026-12-11", Field: "quoteDate"),
        new("Valid until", Hint: "Blank uses your preference.", Example: "2027-01-10", Field: "validUntil"),
        new("Status", Hint: "Draft, Sent, Accepted or Declined. Blank means Draft.", Example: "Sent"),
        new("Customer code", true, Example: "ACME", Field: "customerId"),
        new("Company code", Hint: "Needed when you have more than one company.", Field: "companyId"),
        new("Reference number", Example: "RFQ 4471", Field: "referenceNo"),
        new("Subject", Field: "subject"),
        new("Place of supply", Hint: "State. Blank uses the customer's.", Field: "placeOfSupply"),
        new("Item code", true, Hint: "Code of a material or service.", Example: "AMC", Field: "item"),
        new("Description", Field: "description"),
        new("Quantity", true, Example: "2", Field: "quantity"),
        new("Rate", true, Example: "1200", Field: "rate"),
        new("Discount %", Example: "5", Field: "discountPercent"),
        new("Tax category", Hint: "Code. Blank uses the item's.", Example: "GST18", Field: "taxCategoryId"),
        new("Notes", Field: "remarks"),
        new("Terms", Field: "terms"),
    ];

    public static bool IsBuiltIn(string label) => Columns.Any(c => c.Name.Equals(label, StringComparison.OrdinalIgnoreCase));

    public static void Map(RouteGroupBuilder group, string[] permissions)
    {
        group.MapGet("/import/columns", async (QuoteService service, CancellationToken ct) => await AllAsync(service, ct)).RequirePermission(permissions);
        group.MapGet("/import/template", async (string? format, QuoteService service, CancellationToken ct) =>
            ImportTemplate.File(await AllAsync(service, ct), "quotes", format)).RequirePermission(permissions);
        group.MapPost("/import", ImportAsync).DisableAntiforgery().RequirePermission(permissions);
    }

    private static async Task<List<ImportColumn>> AllAsync(QuoteService service, CancellationToken ct) =>
        [.. Columns, .. (await service.FieldsAsync(ct)).Where(f => f.IsActive).Select(f => new ImportColumn(f.Label, f.Required, f.Type switch
        {
            CustomFieldType.Date => "yyyy-mm-dd or dd/mm/yyyy.",
            CustomFieldType.YesNo => "Yes or No.",
            CustomFieldType.Choice => $"{string.Join(", ", f.Choices)}.",
            _ => null,
        }, Field: $"customFields.{f.Id}"))];

    private static async Task<IResult> ImportAsync(bool? dryRun, HttpRequest http, PlatformDbContext db, QuoteService service, CancellationToken ct)
    {
        var (rows, problem) = await SpreadsheetReader.ReadUploadAsync(http, ct);
        if (problem is not null) return problem;
        var columns = await AllAsync(service, ct);
        var missing = columns.Where(c => c.Required && rows.Count > 0 && !rows[0].ContainsKey(c.Name)).Select(c => c.Name).ToList();
        if (missing.Count > 0)
            return Results.Ok(new ImportResult(rows.Count, 0, 0, [], [new(1, missing[0], $"Missing columns: {string.Join(", ", missing)}. Start from the template.")], false));

        var fields = await service.FieldsAsync(ct);
        var preferences = await service.PreferencesAsync(ct);
        var lookups = new Dictionary<string, Guid?>();
        var errors = new List<ImportError>();
        var parsed = rows.Select((r, i) => new ImportRow(i + 2, r, db, lookups, ct)).ToList();
        var groups = parsed.GroupBy(r => r.Text("Quote number") ?? $"\0{r.Line}", StringComparer.OrdinalIgnoreCase).ToList();
        if (groups.Count > MaxQuotes) return Results.Ok(new ImportResult(rows.Count, 0, 0, [], [new(1, "Quote number", $"Import up to {MaxQuotes:N0} quotes at a time.")], false));
        var numbers = parsed.Select(r => r.Text("Quote number")).OfType<string>().Distinct().ToList();
        var known = (await db.Set<Quote>().Where(q => numbers.Contains(q.QuoteNo)).Select(q => q.QuoteNo).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Everything runs in one transaction, so a check, or a file with a problem anywhere, leaves nothing behind.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var created = 0;
        foreach (var g in groups.Where(g => !known.Contains(g.Key)))
        {
            var first = g.First();
            var date = first.Date("Quote date");
            if (date is null && first.Text("Quote date") is null) first.Fail("Quote date", "Required.");
            var number = first.Text("Quote number");
            if (number?.Length > 50) first.Fail("Quote number", "Must be at most 50 characters.");
            var status = first.Enum<QuoteStatus>("Status") ?? QuoteStatus.Draft;
            if (status > QuoteStatus.Declined) first.Fail("Status", "Use Draft, Sent, Accepted or Declined.");
            var customer = await first.RefAsync<Customer>("Customer code", required: true);
            var company = await MasterImports.CompanyAsync(first);
            var validUntil = first.Date("Valid until");
            var custom = new Dictionary<string, string?>();
            foreach (var f in fields.Where(f => f.IsActive))
                custom[f.Id.ToString()] = f.Type == CustomFieldType.Date ? first.Date(f.Label)?.ToString("yyyy-MM-dd") : first.Text(f.Label);

            var lines = new List<SalesLineRequest>();
            foreach (var row in g)
            {
                Guid? material = null, item = null;
                if (row.Text("Item code") is { } code)
                {
                    material = await db.Set<Material>().Where(m => m.Code == Codes.Normalize(code)).Select(m => (Guid?)m.Id).FirstOrDefaultAsync(ct);
                    item = material ?? await db.Set<Service>().Where(s => s.Code == Codes.Normalize(code)).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
                    if (item is null) row.Fail("Item code", $"No material or service with code \"{code}\".");
                }
                else row.Fail("Item code", "Required.");

                var (quantity, rate) = (row.Decimal("Quantity"), row.Decimal("Rate"));
                if (quantity is null && row.Text("Quantity") is null) row.Fail("Quantity", "Required.");
                if (rate is null && row.Text("Rate") is null) row.Fail("Rate", "Required.");
                lines.Add(new SalesLineRequest(material, material is null ? item : null, row.Text("Description"), null, quantity ?? 0, rate ?? 0,
                    row.Decimal("Discount %"), await row.RefAsync<TaxCategory>("Tax category")));
                if (row != first) errors.AddRange(row.Errors);
            }

            errors.AddRange(first.Errors);
            if (g.Any(r => r.Errors.Count > 0)) continue;

            var quote = new Quote { QuoteNo = number ?? "" };
            var v = await service.ApplyAsync(quote, new QuoteRequest(date!.Value, validUntil ?? date.Value.AddDays(preferences.ValidityDays), first.Text("Reference number"),
                first.Text("Subject"), company, null, customer!.Value, null, first.Text("Place of supply"), null, first.Text("Notes") ?? preferences.Remarks,
                first.Text("Terms") ?? preferences.Terms, custom, lines, null), fields, number: dryRun == false && errors.Count == 0, ct);
            foreach (var (field, messages) in v.Errors) errors.Add(Error(field, messages, g.ToList(), columns));
            if (!v.IsValid) continue;
            quote.Status = status;
            created++;
        }

        var skipped = groups.Where(g => known.Contains(g.Key)).Select(g => g.Key).ToList();
        errors = errors.OrderBy(e => e.Line).ToList();
        var note = created > 0 ? $"{created} {(created == 1 ? "quote" : "quotes")} in {rows.Count} {(rows.Count == 1 ? "row" : "rows")}." : null;
        if (dryRun != false || errors.Count > 0) return Results.Ok(new ImportResult(rows.Count, created, skipped.Count, skipped, errors, false, note));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new ImportResult(rows.Count, created, skipped.Count, skipped, [], true, $"Imported {created} {(created == 1 ? "quote" : "quotes")}."));
    }

    /// <summary>Points "lines[1].quantity" at the file row and column it came from.</summary>
    private static ImportError Error(string field, string[] messages, List<ImportRow> rows, List<ImportColumn> columns)
    {
        var line = rows[0].Line;
        var name = field;
        if (field.StartsWith("lines[", StringComparison.OrdinalIgnoreCase))
        {
            line = rows[int.Parse(field[6..field.IndexOf(']')])].Line;
            name = field[(field.IndexOf(']') + 2)..];
            if (name is "materialId" or "serviceId") name = "item";
        }

        return new ImportError(line, columns.FirstOrDefault(c => string.Equals(c.Field, name, StringComparison.OrdinalIgnoreCase))?.Name ?? name, string.Join(" ", messages));
    }
}
