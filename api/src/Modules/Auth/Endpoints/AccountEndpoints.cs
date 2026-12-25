using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Platform.Modules.Auth.Domain;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Endpoints;

public sealed record MfaStatusDto(bool Enabled, int RecoveryCodesLeft);

public sealed record MfaSetupDto(string Secret, string OtpAuthUri);

public sealed record MfaCodeRequest(string Code);

public sealed record MfaDisableRequest(string Password);

public sealed record RecoveryCodesDto(List<string> RecoveryCodes);

public sealed record ForgotPasswordRequest(string TenantCode, string Email);

public sealed record ResetPasswordRequest(string Token, string NewPassword);

/// <summary>
/// Self-service account security (PRD section 7): optional two-factor sign-in with an authenticator app, and
/// "forgot password" links sent by e-mail. Admins can switch a user's two-factor sign-in off when they lose
/// their phone and their recovery codes.
/// </summary>
internal static class AccountEndpoints
{
    private static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(30);

    public static void Map(IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");
        auth.MapPost("/forgot-password", ForgotPassword).AllowAnonymous().RequireRateLimiting(AuthEndpoints.RateLimitPolicy);
        auth.MapPost("/reset-password", ResetPassword).AllowAnonymous().RequireRateLimiting(AuthEndpoints.RateLimitPolicy);

        var mfa = auth.MapGroup("/mfa");
        mfa.MapGet("", Status);
        mfa.MapPost("/setup", Setup);
        mfa.MapPost("/enable", Enable);
        mfa.MapPost("/recovery-codes", RegenerateCodes);
        mfa.MapPost("/disable", Disable);

        api.MapPost("/users/{id:guid}/mfa/reset", AdminReset).WithTags("Users").RequirePermission(Permissions.Setup.UsersManage);
    }

    private static async Task<MfaStatusDto> Status(ITenantContext context, PlatformDbContext db, CancellationToken ct)
    {
        var user = await db.Set<User>().AsNoTracking().SingleAsync(u => u.Id == context.UserId, ct);
        return new MfaStatusDto(user.MfaEnabled, user.MfaEnabled ? user.MfaRecoveryCodes.Count : 0);
    }

    /// <summary>Creates a new secret to scan. It only takes effect once a code from it is confirmed with /enable.</summary>
    private static async Task<Results<Ok<MfaSetupDto>, ProblemHttpResult>> Setup(ITenantContext context, PlatformDbContext db, MfaService mfa, CancellationToken ct)
    {
        var user = await db.Set<User>().SingleAsync(u => u.Id == context.UserId, ct);
        if (user.MfaEnabled) return TypedResults.Problem(title: "Two-factor sign-in is already on. Turn it off first to use a new device.", statusCode: 409);
        var tenantCode = await db.Set<Tenant>().AsNoTracking().Where(t => t.Id == user.TenantId).Select(t => t.Code).SingleAsync(ct);
        var secret = MfaService.NewSecret();
        user.MfaSecret = mfa.Protect(secret);
        user.MfaLastStep = null;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new MfaSetupDto(secret, MfaService.OtpAuthUri(secret, tenantCode, user.Email)));
    }

    private static async Task<Results<Ok<RecoveryCodesDto>, ValidationProblem, ProblemHttpResult>> Enable(
        MfaCodeRequest request, ITenantContext context, PlatformDbContext db, MfaService mfa, CancellationToken ct)
    {
        var user = await db.Set<User>().SingleAsync(u => u.Id == context.UserId, ct);
        if (user.MfaEnabled) return TypedResults.Problem(title: "Two-factor sign-in is already on.", statusCode: 409);
        if (user.MfaSecret is null) return TypedResults.Problem(title: "Start the setup first.", statusCode: 409);
        var step = mfa.Verify(mfa.Unprotect(user.MfaSecret), request.Code, null);
        if (step is null) return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["code"] = ["That code is not right. Check the time on your phone and try again."] });

        var (plain, hashes) = mfa.NewRecoveryCodes(user);
        user.MfaEnabled = true;
        user.MfaLastStep = step;
        user.MfaRecoveryCodes = hashes;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new RecoveryCodesDto(plain));
    }

    private static async Task<Results<Ok<RecoveryCodesDto>, ValidationProblem, ProblemHttpResult>> RegenerateCodes(
        MfaCodeRequest request, ITenantContext context, PlatformDbContext db, MfaService mfa, CancellationToken ct)
    {
        var user = await db.Set<User>().SingleAsync(u => u.Id == context.UserId, ct);
        if (!user.MfaEnabled || user.MfaSecret is null) return TypedResults.Problem(title: "Two-factor sign-in is off.", statusCode: 409);
        var step = mfa.Verify(mfa.Unprotect(user.MfaSecret), request.Code, user.MfaLastStep);
        if (step is null) return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["code"] = ["That code is not right."] });
        var (plain, hashes) = mfa.NewRecoveryCodes(user);
        user.MfaLastStep = step;
        user.MfaRecoveryCodes = hashes;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new RecoveryCodesDto(plain));
    }

    private static async Task<Results<NoContent, ValidationProblem>> Disable(
        MfaDisableRequest request, ITenantContext context, PlatformDbContext db, PasswordService passwords, CancellationToken ct)
    {
        var user = await db.Set<User>().SingleAsync(u => u.Id == context.UserId, ct);
        if (!passwords.Verify(user, request.Password ?? "", out _))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["password"] = ["Incorrect password."] });
        }

        TurnOff(user);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> AdminReset(Guid id, PlatformDbContext db, CancellationToken ct)
    {
        var user = await db.Set<User>().SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return TypedResults.NotFound();
        TurnOff(user);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static void TurnOff(User user)
    {
        user.MfaEnabled = false;
        user.MfaSecret = null;
        user.MfaLastStep = null;
        user.MfaRecoveryCodes = [];
    }

    // ---------- Forgot password ----------

    /// <summary>Always answers 204, so the form cannot be used to find out which accounts exist.</summary>
    private static async Task<NoContent> ForgotPassword(
        ForgotPasswordRequest request, HttpContext http, PlatformDbContext db, IEmailOutbox email, IConfiguration configuration, TimeProvider clock, CancellationToken ct)
    {
        var code = (request.TenantCode ?? "").Trim().ToUpperInvariant();
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(t => t.Code == code, ct);
        if (tenant is null || tenant.Status != TenantStatus.Active) return TypedResults.NoContent();

        using var scope = TenantScope.Begin(tenant.Id);
        var normalized = (request.Email ?? "").Trim().ToLowerInvariant();
        var user = await db.Set<User>().SingleOrDefaultAsync(u => u.NormalizedEmail == normalized && u.Status == UserStatus.Active, ct);
        if (user is null) return TypedResults.NoContent();

        var now = clock.GetUtcNow();
        // Only the newest link works.
        await db.Set<PasswordResetToken>().Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);

        var token = TokenService.NewRefreshToken(tenant.Id);
        db.Add(new PasswordResetToken
        {
            UserId = user.Id, TokenHash = TokenService.Hash(token), ExpiresAt = now.Add(ResetLifetime),
            RequestedByIp = http.Connection.RemoteIpAddress?.ToString(),
        });
        var link = $"{(configuration["Email:AppUrl"] ?? "http://localhost:5173").TrimEnd('/')}/reset-password?token={Uri.EscapeDataString(token)}";
        email.Enqueue(user.Email, "Reset your password",
            $"Hello {user.DisplayName},\n\nSomeone asked to reset the password for your account in {tenant.Name}. " +
            $"If it was you, open this link within {ResetLifetime.TotalMinutes:0} minutes:\n\n{link}\n\n" +
            "If you did not ask for this, ignore this e-mail; your password stays the same.\n",
            MessageCategories.PasswordReset);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> ResetPassword(
        ResetPasswordRequest request, PlatformDbContext db, PasswordService passwords, TimeProvider clock, CancellationToken ct)
    {
        var invalid = TypedResults.Problem(title: "This link is invalid or has expired. Ask for a new one.", statusCode: 400);
        if (string.IsNullOrEmpty(request.Token) || !TokenService.TryReadTenant(request.Token, out var tenantId)) return invalid;

        var errors = PasswordService.Validate(request.NewPassword).ToArray();
        if (errors.Length > 0) return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = errors });

        using var scope = TenantScope.Begin(tenantId);
        var now = clock.GetUtcNow();
        var hash = TokenService.Hash(request.Token);
        var stored = await db.Set<PasswordResetToken>().SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null || stored.UsedAt is not null || stored.ExpiresAt <= now) return invalid;
        var user = await db.Set<User>().SingleOrDefaultAsync(u => u.Id == stored.UserId && u.Status == UserStatus.Active, ct);
        if (user is null) return invalid;

        stored.UsedAt = now;
        user.PasswordHash = passwords.Hash(user, request.NewPassword);
        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        await db.Set<RefreshToken>().Where(t => t.UserId == user.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}
