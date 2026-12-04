using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Platform.SharedKernel.Tenancy;

public static class PlatformClaims
{
    public const string TenantId = "tid";
    public const string UserId = "sub";
}

/// <summary>Who is calling and for which tenant. Resolved from the access token, never from the request body.</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
    Guid? UserId { get; }
    string? IpAddress => null;

    /// <summary>Display name from the token, copied onto history rows so they read well without joining users.</summary>
    string? UserName => null;
}

/// <summary>
/// Explicit tenant scope for code that runs before a token exists (sign-in, token refresh, seeding).
/// It flows with the async call chain and wins over the token's claims.
/// </summary>
public static class TenantScope
{
    private static readonly AsyncLocal<Guid?> Current = new();

    internal static Guid? Override => Current.Value;

    public static IDisposable Begin(Guid tenantId)
    {
        var previous = Current.Value;
        Current.Value = tenantId;
        return new Restore(previous);
    }

    private sealed class Restore(Guid? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

/// <summary>
/// Explicit acting user for background jobs that work on someone's behalf (recurring invoices, scheduled reports),
/// so permission and company checks apply to that user exactly as in a request.
/// </summary>
public static class UserScope
{
    private static readonly AsyncLocal<(Guid Id, string? Name)?> Current = new();

    internal static (Guid Id, string? Name)? Override => Current.Value;

    public static IDisposable Begin(Guid userId, string? name)
    {
        var previous = Current.Value;
        Current.Value = (userId, name);
        return new Restore(previous);
    }

    private sealed class Restore((Guid, string?)? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

public sealed class HttpTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    public Guid? TenantId => TenantScope.Override ?? ReadGuid(PlatformClaims.TenantId);

    public Guid? UserId => UserScope.Override?.Id ?? ReadGuid(PlatformClaims.UserId) ?? ReadGuid(ClaimTypes.NameIdentifier);

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserName => UserScope.Override is { } u ? u.Name : accessor.HttpContext?.User.FindFirst("name")?.Value;

    private Guid? ReadGuid(string claim)
    {
        var value = accessor.HttpContext?.User.FindFirst(claim)?.Value;
        return Guid.TryParse(value, out var id) ? id : null;
    }
}
