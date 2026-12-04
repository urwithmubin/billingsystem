using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Store.Domain;
using Platform.Modules.Store.Services;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Store.Endpoints;

/// <summary>
/// Go-live stock: one spreadsheet row per material, store, location and batch. Rows become draft Opening stock documents,
/// one per store and date, checked by the same rules as the screen. Nothing reaches the stock ledger until someone
/// reviews and posts each document, so a mistake is fixed by editing or deleting a draft.
/// </summary>
internal static class OpeningStockImport
{
    private static readonly ImportColumn[] Columns =
    [
        new("Store code", true, "Code of the store (warehouse).", "MAIN"),
        new("Material code", true, "Code of a stock material.", "MAT-0001"),
        new("Quantity", true, "Quantity on hand.", "250"),
        new("Unit cost", true, "Cost per unit, before tax.", "62.50"),
        new("UOM", Hint: "UOM code. Blank uses the material's base unit.", Example: "PCS"),
        new("Location code", Hint: "Rack or bin within the store."),
        new("Batch no"),
        new("As of date", true, "Opening date, usually the day before go-live. yyyy-mm-dd or dd/mm/yyyy.", "2026-03-31"),
        new("Remarks"),
    ];

    private static readonly Dictionary<string, string> FieldColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["materialId"] = "Material code", ["quantity"] = "Quantity", ["unitCost"] = "Unit cost", ["uomId"] = "UOM",
        ["locationId"] = "Location code", ["batchNo"] = "Batch no", ["remarks"] = "Remarks", ["documentDate"] = "As of date",
    };

    private sealed record Row(int Line, string StoreCode, Guid StoreId, DateOnly Date, StockLineRequest Stock);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/opening-import/template", (string? format) => ImportTemplate.File(Columns, "opening-stock", format))
            .RequirePermission(Permissions.Store.Manage);
        group.MapGet("/opening-import/columns", () => Columns).RequirePermission(Permissions.Store.Manage);

        group.MapPost("/opening-import", async (bool? dryRun, HttpRequest http, PlatformDbContext db, StockDocumentService service, CancellationToken ct) =>
        {
            var (rows, problem) = await SpreadsheetReader.ReadUploadAsync(http, ct);
            if (problem is not null) return problem;
            var missing = Columns.Where(c => c.Required && rows.Count > 0 && !rows[0].ContainsKey(c.Name)).Select(c => c.Name).ToList();
            if (missing.Count > 0)
                return Results.Ok(new ImportResult(rows.Count, 0, 0, [], [new(1, missing[0], $"Missing column{(missing.Count == 1 ? "" : "s")}: {string.Join(", ", missing)}. Start from the template.")], false));

            var errors = new List<ImportError>();
            var lookups = new Dictionary<string, Guid?>();
            var baseUnits = new Dictionary<Guid, Guid>();
            var parsed = new List<Row>();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = new ImportRow(i + 2, rows[i], db, lookups, ct);
                var store = await row.LookupAsync("Store code", "store",
                    (code, token) => db.Set<Warehouse>().AsNoTracking().Where(w => w.Code == code).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(token), required: true);
                var material = await row.RefAsync<Material>("Material code", required: true);
                var quantity = row.Decimal("Quantity");
                var cost = row.Decimal("Unit cost");
                if (quantity is null) row.Fail("Quantity", "Required.");
                if (cost is null) row.Fail("Unit cost", "Required.");
                var date = row.Date("As of date");
                if (date is null && row.Text("As of date") is null) row.Fail("As of date", "Required.");

                var uom = await row.RefAsync<Uom>("UOM");
                if (uom is null && material is { } m && row.Text("UOM") is null)
                {
                    if (!baseUnits.TryGetValue(m, out var baseUnit))
                        baseUnits[m] = baseUnit = await db.Set<Material>().AsNoTracking().Where(x => x.Id == m).Select(x => x.BaseUomId).SingleAsync(ct);
                    uom = baseUnit;
                }

                Guid? location = null;
                if (row.Text("Location code") is { } locationCode && store is { } storeId)
                {
                    var code = Codes.Normalize(locationCode);
                    location = await db.Set<StoreLocation>().AsNoTracking().Where(l => l.WarehouseId == storeId && l.Code == code).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct);
                    if (location is null) row.Fail("Location code", $"No location \"{code}\" in this store.");
                }

                errors.AddRange(row.Errors);
                if (row.Errors.Count == 0)
                {
                    parsed.Add(new Row(row.Line, Codes.Normalize(row.Text("Store code")!), store!.Value, date!.Value,
                        new StockLineRequest(material!.Value, uom!.Value, quantity!.Value, cost, null, location, null, row.Text("Batch no"), row.Text("Remarks"))));
                }
            }

            // One draft per store and date, validated exactly as if it were saved from the screen.
            var documents = new List<StockDocument>();
            foreach (var group in parsed.GroupBy(r => (r.StoreId, r.Date)))
            {
                var lines = group.ToList();
                var request = new StockDocumentRequest(StockDocumentType.Opening, group.Key.Date, group.Key.StoreId, null, null, null,
                    "Opening import", null, lines.Select(l => l.Stock).ToList(), null);
                var document = new StockDocument();
                try
                {
                    var v = await service.ApplyAsync(document, request, ct);
                    foreach (var (field, messages) in v.Errors)
                    {
                        var (line, column) = Locate(field, lines);
                        errors.AddRange(messages.Select(m => new ImportError(line, column, m)));
                    }

                    if (v.IsValid) documents.Add(document);
                }
                catch (BusinessRuleException e)
                {
                    errors.Add(new ImportError(lines[0].Line, "As of date", e.Message));
                }
            }

            var stores = parsed.Select(r => (r.StoreId, r.Date)).Distinct().Count();
            if (errors.Count > 0 || dryRun != false || documents.Count == 0)
            {
                db.ChangeTracker.Clear();
                return Results.Ok(new ImportResult(rows.Count, errors.Count > 0 ? 0 : parsed.Count, 0, [], errors.OrderBy(e => e.Line).Take(500).ToList(), false,
                    errors.Count > 0 ? null : $"Will create {stores} draft opening stock {(stores == 1 ? "document" : "documents")}, one per store and date."));
            }

            db.AddRange(documents);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new ImportResult(rows.Count, parsed.Count, 0, [], [], true,
                $"Created {documents.Count} draft opening stock {(documents.Count == 1 ? "document" : "documents")}. Review and post them under Store → Stock documents."));
        }).RequirePermission(Permissions.Store.Manage).DisableAntiforgery();
    }

    /// <summary>"lines[3].unitCost" → the fourth row of this store's group and its column; other fields → the group's first row.</summary>
    private static (int Line, string Column) Locate(string field, List<Row> lines)
    {
        if (field.StartsWith("lines[", StringComparison.Ordinal) && field.IndexOf(']') is var close and > 6
            && int.TryParse(field[6..close], out var index) && index < lines.Count)
        {
            var name = field[(close + 1)..].TrimStart('.');
            return (lines[index].Line, FieldColumns.GetValueOrDefault(name, "Material code"));
        }

        return (lines[0].Line, FieldColumns.GetValueOrDefault(field, "Store code"));
    }
}
