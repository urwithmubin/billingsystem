using System.Linq.Expressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.SharedKernel.Http;

/// <summary>A master record with a tenant-unique business code.</summary>
public interface ICoded
{
    string Code { get; set; }
    RecordStatus Status { get; set; }
}

public interface IVersionedRequest
{
    string Code { get; }
    uint? RowVersion { get; }
}

/// <summary>
/// Describes one master resource so list, get, create and update endpoints can be generated consistently:
/// paging, search, code uniqueness, validation problems, optimistic concurrency and permission checks.
/// </summary>
public sealed class CrudSpec<TEntity, TDto, TRequest>
    where TEntity : AuditableEntity, ICoded
    where TRequest : IVersionedRequest
{
    public required string ViewPermission { get; init; }
    public required string ManagePermission { get; init; }
    public required Expression<Func<TEntity, TDto>> Project { get; init; }
    public required Func<TRequest, TEntity> Create { get; init; }
    public required Action<TEntity, TRequest> Apply { get; init; }

    /// <summary>Extra validation beyond code; receives the id being updated (null on create).</summary>
    public Func<TRequest, Guid?, PlatformDbContext, CancellationToken, Task<Validator>>? Validate { get; init; }

    /// <summary>Filters from the query string, e.g. ?subtypeId=...</summary>
    public Func<IQueryable<TEntity>, HttpRequest, IQueryable<TEntity>>? Filter { get; init; }

    /// <summary>Columns matched by ?search=, case-insensitively.</summary>
    public Expression<Func<TEntity, string?>>[] SearchOn { get; init; } = [];

    /// <summary>Scope for code uniqueness, e.g. subtype codes are unique within their type. Defaults to the tenant.</summary>
    public Func<TRequest, Expression<Func<TEntity, bool>>>? CodeScope { get; init; }

    /// <summary>Runs after the entity is saved, e.g. to replace child rows.</summary>
    public Func<TEntity, TRequest, PlatformDbContext, CancellationToken, Task>? AfterApply { get; init; }

    public Func<IQueryable<TEntity>, IQueryable<TEntity>>? Include { get; init; }

    /// <summary>When set, adds a spreadsheet template and bulk import (new codes only) under <c>{path}/import</c>.</summary>
    public CrudImport<TRequest>? Import { get; init; }
}

public static class CrudEndpoints
{
    public static RouteGroupBuilder MapCrud<TEntity, TDto, TRequest>(this IEndpointRouteBuilder api, string path, string tag, CrudSpec<TEntity, TDto, TRequest> spec)
        where TEntity : AuditableEntity, ICoded
        where TRequest : IVersionedRequest
    {
        var group = api.MapGroup(path).WithTags(tag);

        group.MapGet("/", async ([AsParameters] PageQuery page, string? status, HttpRequest http, PlatformDbContext db, CancellationToken ct) =>
        {
            var q = db.Set<TEntity>().AsNoTracking();
            if (spec.Filter is not null) q = spec.Filter(q, http);
            if (Enum.TryParse<RecordStatus>(status, true, out var s)) q = q.Where(e => e.Status == s);
            if (!string.IsNullOrWhiteSpace(page.Search) && spec.SearchOn.Length > 0)
            {
                q = q.Where(SearchPredicate(spec.SearchOn, $"%{page.Search.Trim()}%"));
            }

            return await q.OrderBy(e => e.Code).Select(spec.Project).ToPagedAsync(page, ct);
        }).RequirePermission(spec.ViewPermission, spec.ManagePermission);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, CancellationToken ct) =>
        {
            var dto = await db.Set<TEntity>().AsNoTracking().Where(e => e.Id == id).Select(spec.Project).SingleOrDefaultAsync(ct);
            return dto is null ? Results.NotFound() : Results.Ok(dto);
        }).RequirePermission(spec.ViewPermission, spec.ManagePermission);

        group.MapPost("/", async (TRequest request, PlatformDbContext db, CancellationToken ct) =>
        {
            var v = await ValidateAsync(spec, request, null, db, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);

            var entity = spec.Create(request);
            entity.Code = Codes.Normalize(request.Code);
            spec.Apply(entity, request);
            db.Add(entity);
            if (spec.AfterApply is not null) await spec.AfterApply(entity, request, db, ct);
            await db.SaveChangesAsync(ct);

            var dto = await db.Set<TEntity>().AsNoTracking().Where(e => e.Id == entity.Id).Select(spec.Project).SingleAsync(ct);
            return Results.Created($"/api/v1{path}/{entity.Id}", dto);
        }).RequirePermission(spec.ManagePermission);

        group.MapPut("/{id:guid}", async (Guid id, TRequest request, PlatformDbContext db, CancellationToken ct) =>
        {
            var query = db.Set<TEntity>().AsQueryable();
            if (spec.Include is not null) query = spec.Include(query);
            var entity = await query.SingleOrDefaultAsync(e => e.Id == id, ct);
            if (entity is null) return Results.NotFound();

            var v = await ValidateAsync(spec, request, id, db, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);

            Concurrency.Expect(db, entity, request.RowVersion);
            entity.Code = Codes.Normalize(request.Code);
            spec.Apply(entity, request);
            if (spec.AfterApply is not null) await spec.AfterApply(entity, request, db, ct);
            await db.SaveChangesAsync(ct);

            var dto = await db.Set<TEntity>().AsNoTracking().Where(e => e.Id == id).Select(spec.Project).SingleAsync(ct);
            return Results.Ok(dto);
        }).RequirePermission(spec.ManagePermission);

        if (spec.Import is { } import) MapImport(group, path, spec, import);
        return group;
    }

    private static void MapImport<TEntity, TDto, TRequest>(RouteGroupBuilder group, string path, CrudSpec<TEntity, TDto, TRequest> spec, CrudImport<TRequest> import)
        where TEntity : AuditableEntity, ICoded
        where TRequest : IVersionedRequest
    {
        var name = path.Trim('/');

        group.MapGet("/import/template", (string? format) =>
        {
            var headers = import.Columns.Select(c => c.Name).ToList();
            var example = import.Columns.Select(c => c.Example).ToList();
            if (format == "csv")
            {
                var csv = string.Join(',', headers) + "\r\n" + string.Join(',', example.Select(e => CsvCell(e ?? ""))) + "\r\n";
                return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"{name}-import.csv");
            }

            return Results.File(Xlsx.Table(headers, [example], name), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}-import.xlsx");
        }).RequirePermission(spec.ManagePermission);

        group.MapGet("/import/columns", () => import.Columns).RequirePermission(spec.ManagePermission);

        // Checks every row first. Nothing is saved unless the whole file is valid and dryRun is false. Codes that
        // already exist are skipped, never overwritten, so re-running an import is safe.
        group.MapPost("/import", async (bool? dryRun, HttpRequest http, PlatformDbContext db, CancellationToken ct) =>
        {
            if (!http.HasFormContentType) return Results.Problem(title: "Upload the file as multipart/form-data.", statusCode: 400);
            var form = await http.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0) return Results.Problem(title: "Choose a .xlsx or .csv file.", statusCode: 400);
            if (file.Length > 5 * 1024 * 1024) return Results.Problem(title: "The file is larger than 5 MB. Split it.", statusCode: 400);

            List<Dictionary<string, string>> rows;
            await using (var stream = file.OpenReadStream())
            {
                var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct);
                buffer.Position = 0;
                rows = SpreadsheetReader.Read(buffer, file.FileName);
            }

            var errors = new List<ImportError>();
            var missing = import.Columns.Where(c => c.Required && rows.Count > 0 && !rows[0].ContainsKey(c.Name)).Select(c => c.Name).ToList();
            if (missing.Count > 0)
            {
                errors.Add(new ImportError(1, missing[0], $"Missing column{(missing.Count == 1 ? "" : "s")}: {string.Join(", ", missing)}. Start from the template."));
                return Results.Ok(new ImportResult(rows.Count, 0, 0, [], errors, false));
            }

            var lookups = new Dictionary<string, Guid?>();
            var seen = new HashSet<string>();
            var existing = (await db.Set<TEntity>().AsNoTracking().Select(e => e.Code).ToListAsync(ct)).ToHashSet();
            var toCreate = new List<TRequest>();
            var skipped = new List<string>();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = new ImportRow(i + 2, rows[i], db, lookups, ct);
                var request = await import.Build(row);
                var code = Codes.Normalize(request.Code ?? "");
                if (code.Length > 0 && !seen.Add(code)) row.Fail("Code", $"{code} appears more than once in the file.");
                else if (code.Length > 0 && existing.Contains(code) && spec.CodeScope is null)
                {
                    skipped.Add(code);
                    continue;
                }

                // Business validation runs even when some cells could not be read, so a file is fixed in one pass.
                // Columns that already have a reading error are not reported twice.
                var flagged = row.Errors.Select(e => e.Field).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var v = await ValidateAsync(spec, request, null, db, ct);
                foreach (var (field, messages) in v.Errors)
                {
                    if (field == "code" && messages.Contains("This code is already in use.") && row.Errors.Count == 0)
                    {
                        skipped.Add(code);
                        goto next;
                    }

                    var column = ColumnFor(import, field);
                    if (flagged.Contains(column)) continue;
                    foreach (var m in messages) row.Fail(column, m);
                }

                errors.AddRange(row.Errors);
                if (row.Errors.Count == 0) toCreate.Add(request);
                next: ;
            }

            if (errors.Count > 0 || dryRun != false || toCreate.Count == 0)
                return Results.Ok(new ImportResult(rows.Count, errors.Count > 0 ? 0 : toCreate.Count, skipped.Count, skipped, errors.Take(500).ToList(), false));

            foreach (var request in toCreate)
            {
                var entity = spec.Create(request);
                entity.Code = Codes.Normalize(request.Code);
                spec.Apply(entity, request);
                db.Add(entity);
                if (spec.AfterApply is not null) await spec.AfterApply(entity, request, db, ct);
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(new ImportResult(rows.Count, toCreate.Count, skipped.Count, skipped, [], true));
        }).RequirePermission(spec.ManagePermission).DisableAntiforgery();
    }

    /// <summary>Maps a validation field ("legalName", "billingAddress.city") back to the closest file column.</summary>
    private static string ColumnFor<TRequest>(CrudImport<TRequest> import, string field)
    {
        var key = field.Split('.')[^1].Replace("Id", "", StringComparison.Ordinal);
        return import.Columns.FirstOrDefault(c => c.Field is not null && c.Field.Equals(field, StringComparison.OrdinalIgnoreCase))?.Name
            ?? import.Columns.FirstOrDefault(c => c.Name.Replace(" ", "").Equals(field, StringComparison.OrdinalIgnoreCase))?.Name
            ?? import.Columns.FirstOrDefault(c => c.Name.Replace(" ", "").Contains(key, StringComparison.OrdinalIgnoreCase))?.Name
            ?? field;
    }

    private static string CsvCell(string value) => value.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;

    private static async Task<Validator> ValidateAsync<TEntity, TDto, TRequest>(
        CrudSpec<TEntity, TDto, TRequest> spec, TRequest request, Guid? id, PlatformDbContext db, CancellationToken ct)
        where TEntity : AuditableEntity, ICoded
        where TRequest : IVersionedRequest
    {
        var v = spec.Validate is null ? new Validator() : await spec.Validate(request, id, db, ct);
        v.Code("code", request.Code);
        if (!string.IsNullOrWhiteSpace(request.Code))
        {
            var code = Codes.Normalize(request.Code);
            var q = db.Set<TEntity>().Where(e => e.Code == code && e.Id != id);
            if (spec.CodeScope is not null) q = q.Where(spec.CodeScope(request));
            if (await q.AnyAsync(ct)) v.Add("code", "This code is already in use.");
        }

        return v;
    }

    private static Expression<Func<TEntity, bool>> SearchPredicate<TEntity>(Expression<Func<TEntity, string?>>[] columns, string pattern)
    {
        var parameter = Expression.Parameter(typeof(TEntity), "e");
        var ilike = typeof(NpgsqlDbFunctionsExtensions).GetMethod(
            nameof(NpgsqlDbFunctionsExtensions.ILike), [typeof(DbFunctions), typeof(string), typeof(string)])!;
        Expression? body = null;
        foreach (var column in columns)
        {
            var value = new ParameterReplacer(column.Parameters[0], parameter).Visit(column.Body);
            var call = Expression.Call(ilike, Expression.Constant(EF.Functions), value, Expression.Constant(pattern));
            body = body is null ? call : Expression.OrElse(body, call);
        }

        return Expression.Lambda<Func<TEntity, bool>>(body!, parameter);
    }

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
