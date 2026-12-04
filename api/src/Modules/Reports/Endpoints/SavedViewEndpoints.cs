using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Reports.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Reports.Endpoints;

public sealed record SavedViewDto(Guid Id, string Page, string Name, string Query, bool Shared, string OwnerName, bool Mine);

public sealed record SavedViewRequest(string Page, string Name, string? Query, bool Shared);

/// <summary>Saved dashboard and report filters. Anyone can save their own; shared views appear for the whole tenant.</summary>
internal static class SavedViewEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/saved-views").WithTags("Reports");

        group.MapGet("/", async (string page, PlatformDbContext db, ITenantContext context, CancellationToken ct) =>
        {
            var me = context.UserId;
            return await db.Set<SavedView>().AsNoTracking().Where(v => v.Page == page && (v.UserId == me || v.Shared))
                .OrderBy(v => v.Name).Select(v => new SavedViewDto(v.Id, v.Page, v.Name, v.Query, v.Shared, v.OwnerName, v.UserId == me)).ToListAsync(ct);
        });

        group.MapPost("/", async (SavedViewRequest r, PlatformDbContext db, ITenantContext context, IAccessControl access, CancellationToken ct) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(r.Page) || r.Page.Length > 60) errors["page"] = ["Page is required."];
            if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 80) errors["name"] = ["Give the view a name of up to 80 characters."];
            if (r.Query?.Length > 1000) errors["query"] = ["Too many filters to save."];
            if (r.Shared && !await access.HasPermissionAsync(Permissions.Reports.View, ct)) errors["shared"] = ["Only report users can share views."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var me = context.UserId!.Value;
            var name = r.Name.Trim();
            // Saving under an existing name of your own replaces that view.
            var view = await db.Set<SavedView>().SingleOrDefaultAsync(v => v.Page == r.Page && v.UserId == me && v.Name == name, ct);
            if (view is null)
            {
                view = new SavedView { Page = r.Page, Name = name, UserId = me, OwnerName = context.UserName ?? "" };
                db.Add(view);
            }

            view.Query = (r.Query ?? "").TrimStart('?');
            view.Shared = r.Shared;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new SavedViewDto(view.Id, view.Page, view.Name, view.Query, view.Shared, view.OwnerName, true));
        });

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, ITenantContext context, CancellationToken ct) =>
        {
            var view = await db.Set<SavedView>().SingleOrDefaultAsync(v => v.Id == id && v.UserId == context.UserId, ct);
            if (view is null) return Results.NotFound();
            db.Remove(view);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }
}
