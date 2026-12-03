using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Modules.Auth.Domain;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Endpoints;

public sealed record LoginRequest(string TenantCode, string Email, string Password);

public sealed record RefreshRequest(string RefreshToken);

public sealed record UserDto(Guid Id, string Email, string DisplayName, bool IsTenantAdmin, Guid TenantId, string TenantCode, string TenantName, bool IsPlatformAdmin = false);

/// <summary>Returned by sign-in instead of tokens when the user has two-factor sign-in on.</summary>
public sealed record MfaChallenge(bool MfaRequired, string MfaToken);

public sealed record MfaLoginRequest(string MfaToken, string Code);

public sealed record AuthResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, UserDto User);

internal static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";
    public const string RefreshRateLimitPolicy = "auth-refresh";

    public static void Map(IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");
        auth.MapPost("/login", Login).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
        auth.MapPost("/login/mfa", LoginMfa).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
        auth.MapPost("/refresh", Refresh).AllowAnonymous().RequireRateLimiting(RefreshRateLimitPolicy);
        auth.MapPost("/logout", Logout).AllowAnonymous();
        auth.MapGet("/me", Me);
    }

    private static async Task<Results<Ok<AuthResponse>, Ok<MfaChallenge>, ProblemHttpResult>> Login(
        LoginRequest request,
        HttpContext http,
        PlatformDbContext db,
        PasswordService passwords,
        MfaService mfa,
        TokenService tokens,
        IOptions<JwtOptions> jwt,
        IOptions<LockoutOptions> lockout,
        TimeProvider clock,
        CancellationToken ct)
    {
        // One generic message for every failure, so callers cannot probe which tenants or emails exist.
        var invalid = TypedResults.Problem(title: "Invalid sign-in details.", statusCode: StatusCodes.Status401Unauthorized);

        var tenantCode = (request.TenantCode ?? string.Empty).Trim().ToUpperInvariant();
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(t => t.Code == tenantCode, ct);
        if (tenant is null || tenant.Status != TenantStatus.Active)
        {
            return invalid;
        }

        using var scope = TenantScope.Begin(tenant.Id);
        var email = (request.Email ?? string.Empty).Trim();
        var user = await db.Set<User>().SingleOrDefaultAsync(u => u.NormalizedEmail == email.ToLowerInvariant(), ct);
        var now = clock.GetUtcNow();

        string? failure = user switch
        {
            null => "unknown_user",
            { Status: not UserStatus.Active } => "inactive",
            { LockedUntil: { } until } when until > now => "locked",
            _ => null,
        };

        var rehash = false;
        if (failure is null && !passwords.Verify(user!, request.Password ?? string.Empty, out rehash))
        {
            failure = "bad_password";
            CountFailure(user!, lockout.Value, now);
        }
        else if (failure is null && user!.MfaEnabled)
        {
            // Password is right; the session is only issued after the authenticator code (see LoginMfa).
            if (rehash) user.PasswordHash = passwords.Hash(user, request.Password!);
            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(new MfaChallenge(true, mfa.CreateChallenge(tenant.Id, user.Id)));
        }
        else if (failure is null)
        {
            user!.FailedLoginCount = 0;
            user.LockedUntil = null;
            user.LastLoginAt = now;
            if (rehash)
            {
                user.PasswordHash = passwords.Hash(user, request.Password!);
            }
        }

        db.Add(new LoginHistory
        {
            UserId = user?.Id,
            Email = Truncate(email, 254),
            Succeeded = failure is null,
            FailureReason = failure,
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = Truncate(http.Request.Headers.UserAgent.ToString(), 500),
        });

        if (failure is not null)
        {
            await db.SaveChangesAsync(ct);
            return invalid;
        }

        var response = IssueTokens(db, tokens, jwt.Value, user!, tenant, http, now);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(response);
    }

    /// <summary>Second sign-in step: an authenticator code, or one of the user's recovery codes.</summary>
    private static async Task<Results<Ok<AuthResponse>, ProblemHttpResult>> LoginMfa(
        MfaLoginRequest request,
        HttpContext http,
        PlatformDbContext db,
        MfaService mfa,
        TokenService tokens,
        IOptions<JwtOptions> jwt,
        IOptions<LockoutOptions> lockout,
        TimeProvider clock,
        CancellationToken ct)
    {
        var expired = TypedResults.Problem(title: "Sign-in timed out. Enter your password again.", statusCode: StatusCodes.Status401Unauthorized);
        if (!mfa.TryReadChallenge(request.MfaToken, out var tenantId, out var userId)) return expired;

        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || tenant.Status != TenantStatus.Active) return expired;

        using var scope = TenantScope.Begin(tenant.Id);
        var user = await db.Set<User>().SingleOrDefaultAsync(u => u.Id == userId, ct);
        var now = clock.GetUtcNow();
        if (user is null || user.Status != UserStatus.Active || !user.MfaEnabled || user.MfaSecret is null) return expired;
        if (user.LockedUntil is { } until && until > now) return expired;

        string? failure = null;
        var step = mfa.Verify(mfa.Unprotect(user.MfaSecret), request.Code, user.MfaLastStep);
        if (step is not null) user.MfaLastStep = step;
        else if (!mfa.UseRecoveryCode(user, request.Code))
        {
            failure = "bad_mfa_code";
            CountFailure(user, lockout.Value, now);
        }

        db.Add(new LoginHistory
        {
            UserId = user.Id,
            Email = Truncate(user.Email, 254),
            Succeeded = failure is null,
            FailureReason = failure,
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = Truncate(http.Request.Headers.UserAgent.ToString(), 500),
        });

        if (failure is not null)
        {
            await db.SaveChangesAsync(ct);
            return TypedResults.Problem(title: "That code is not right. Check your authenticator app and try again.", statusCode: StatusCodes.Status401Unauthorized);
        }

        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        user.LastLoginAt = now;
        var response = IssueTokens(db, tokens, jwt.Value, user, tenant, http, now);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(response);
    }

    private static void CountFailure(User user, LockoutOptions lockout, DateTimeOffset now)
    {
        user.FailedLoginCount++;
        if (user.FailedLoginCount >= lockout.MaxFailedAttempts)
        {
            user.LockedUntil = now.AddMinutes(lockout.LockoutMinutes);
            user.FailedLoginCount = 0;
        }
    }

    private static async Task<Results<Ok<AuthResponse>, ProblemHttpResult>> Refresh(
        RefreshRequest request,
        HttpContext http,
        PlatformDbContext db,
        TokenService tokens,
        IOptions<JwtOptions> jwt,
        TimeProvider clock,
        CancellationToken ct)
    {
        var invalid = TypedResults.Problem(title: "Session expired. Please sign in again.", statusCode: StatusCodes.Status401Unauthorized);
        if (string.IsNullOrEmpty(request.RefreshToken) || !TokenService.TryReadTenant(request.RefreshToken, out var tenantId))
        {
            return invalid;
        }

        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || tenant.Status != TenantStatus.Active)
        {
            return invalid;
        }

        using var scope = TenantScope.Begin(tenant.Id);
        var now = clock.GetUtcNow();
        var hash = TokenService.Hash(request.RefreshToken);
        var stored = await db.Set<RefreshToken>().SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null)
        {
            return invalid;
        }

        if (stored.RevokedAt is not null)
        {
            // A rotated token was presented again: treat it as stolen and end every session of this user.
            await db.Set<RefreshToken>()
                .Where(t => t.UserId == stored.UserId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
            return invalid;
        }

        var user = await db.Set<User>().SingleOrDefaultAsync(u => u.Id == stored.UserId, ct);
        if (stored.ExpiresAt <= now || user is null || user.Status != UserStatus.Active)
        {
            return invalid;
        }

        var response = IssueTokens(db, tokens, jwt.Value, user, tenant, http, now, out var replacement);
        stored.RevokedAt = now;
        stored.ReplacedByTokenId = replacement.Id;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(response);
    }

    private static async Task<NoContent> Logout(RefreshRequest request, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(request.RefreshToken) && TokenService.TryReadTenant(request.RefreshToken, out var tenantId))
        {
            using var scope = TenantScope.Begin(tenantId);
            var hash = TokenService.Hash(request.RefreshToken);
            var now = clock.GetUtcNow();
            await db.Set<RefreshToken>()
                .Where(t => t.TokenHash == hash && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<UserDto>, UnauthorizedHttpResult>> Me(ITenantContext context, PlatformDbContext db, CancellationToken ct)
    {
        var user = await db.Set<User>().AsNoTracking().SingleOrDefaultAsync(u => u.Id == context.UserId, ct);
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == context.TenantId, ct);
        return user is null || tenant is null ? TypedResults.Unauthorized() : TypedResults.Ok(ToDto(user, tenant));
    }

    internal static AuthResponse IssueTokens(PlatformDbContext db, TokenService tokens, JwtOptions jwt, User user, Tenant tenant, HttpContext http, DateTimeOffset now) =>
        IssueTokens(db, tokens, jwt, user, tenant, http, now, out _);

    private static AuthResponse IssueTokens(
        PlatformDbContext db, TokenService tokens, JwtOptions jwt, User user, Tenant tenant, HttpContext http, DateTimeOffset now, out RefreshToken stored)
    {
        var access = tokens.CreateAccessToken(user, tenant.Code);
        var refresh = TokenService.NewRefreshToken(tenant.Id);
        stored = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = TokenService.Hash(refresh),
            ExpiresAt = now.AddDays(jwt.RefreshTokenDays),
            CreatedByIp = http.Connection.RemoteIpAddress?.ToString(),
        };
        db.Add(stored);
        return new AuthResponse(access.Token, access.ExpiresAt, refresh, stored.ExpiresAt, ToDto(user, tenant));
    }

    private static UserDto ToDto(User u, Tenant t) => new(u.Id, u.Email, u.DisplayName, u.IsTenantAdmin, t.Id, t.Code, t.Name, u.IsPlatformAdmin);

    internal static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
