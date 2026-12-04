using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.SharedKernel.Security;

/// <summary>Answers what the current user may do. Implemented by the Auth module.</summary>
public interface IAccessControl
{
    Task<bool> HasPermissionAsync(string permission, CancellationToken ct = default);

    Task<bool> IsTenantAdminAsync(CancellationToken ct = default);

    /// <summary>Ids of the roles the user holds, for approval levels assigned to a role.</summary>
    Task<IReadOnlySet<Guid>> RoleIdsAsync(CancellationToken ct = default);

    /// <summary>Company ids the user may see, or null when the user may see every company.</summary>
    Task<IReadOnlySet<Guid>?> AllowedCompanyIdsAsync(CancellationToken ct = default);

    async Task<bool> CanAccessCompanyAsync(Guid companyId, CancellationToken ct = default) =>
        await AllowedCompanyIdsAsync(ct) is not { } allowed || allowed.Contains(companyId);
}

public static class PermissionEndpointExtensions
{
    /// <summary>Rejects the call with 403 unless the user holds any one of the given permissions.</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, params string[] permissions)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (context, next) =>
        {
            var access = context.HttpContext.RequestServices.GetRequiredService<IAccessControl>();
            foreach (var permission in permissions)
            {
                if (await access.HasPermissionAsync(permission, context.HttpContext.RequestAborted))
                {
                    return await next(context);
                }
            }

            return Results.Problem(
                title: "You do not have permission to do this.",
                detail: $"Requires: {string.Join(" or ", permissions)}",
                statusCode: StatusCodes.Status403Forbidden);
        });
        return builder;
    }
}

/// <summary>Thrown when an action needs a permission checked after loading data (e.g. approving). Returned as 403.</summary>
public sealed class PermissionDeniedException(string permission) : Exception($"Requires: {permission}")
{
    public string Permission { get; } = permission;
}
