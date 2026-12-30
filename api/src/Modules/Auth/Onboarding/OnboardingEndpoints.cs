using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Platform.Modules.Auth.Domain;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Subscriptions;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Onboarding;

public sealed record SignupRequest(string? CompanyName, string? Code, string? AdminName, string? Email, string? Password);

public sealed record SignupStarted(string Email, DateTimeOffset ExpiresAt);

public sealed record SignupVerifyRequest(string? Token);

public sealed record SignupCompleted(string TenantCode, string TenantName, string Email, string PlanName, DateOnly? TrialEndsOn);

public sealed record PlanOptionDto(Guid Id, string Code, string Name, string? Description, List<string> Features, int? MaxUsers, int? MaxCompanies,
    int? MaxProjects, int? MaxStorageMb, int? MaxInvoicesPerMonth, int? DefaultDays, bool Current);

public sealed record UpgradeRequestBody(Guid PlanId, string? Note);

public sealed record UpgradeRequestDto(Guid Id, Guid TenantId, string TenantCode, string TenantName, Guid PlanId, string PlanName, string? FromPlanName,
    string RequestedByName, string RequestedByEmail, string? Note, UpgradeRequestStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt,
    string? DecidedByName, string? DecisionNote);

public sealed record UpgradeDecision(DateOnly? EndsOn, string? Note);

/// <summary>
/// Self-service onboarding (PRD sections 39 and 42): a trial sign-up confirmed by e-mail, and plan upgrade requests that
/// a platform admin approves or declines.
/// </summary>
internal static class OnboardingEndpoints
{
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(24);

    public static void Map(IEndpointRouteBuilder api)
    {
        var signup = api.MapGroup("/auth/signup").WithTags("Onboarding").AllowAnonymous().RequireRateLimiting(AuthEndpoints.RateLimitPolicy);
        signup.MapPost("", Start);
        signup.MapPost("/verify", Verify);

        var tenant = api.MapGroup("/subscription").WithTags("Subscription");
        tenant.MapGet("/plans", Plans);
        tenant.MapGet("/upgrade-requests", MyRequests).RequirePermission(Permissions.Setup.UsersManage);
        tenant.MapPost("/upgrade-requests", RequestUpgrade).RequirePermission(Permissions.Setup.UsersManage);
        tenant.MapPost("/upgrade-requests/{id:guid}/cancel", CancelRequest).RequirePermission(Permissions.Setup.UsersManage);

        var platform = api.MapGroup("/platform/upgrade-requests").WithTags("Platform").RequirePlatformAdmin();
        platform.MapGet("", AllRequests);
        platform.MapPost("/{id:guid}/approve", Approve);
        platform.MapPost("/{id:guid}/decline", Decline);
    }

    private static bool SignupEnabled(IConfiguration configuration) => configuration.GetValue("Signup:Enabled", true);

    private static string AppUrl(IConfiguration configuration) => (configuration["Email:AppUrl"] ?? "http://localhost:5173").TrimEnd('/');

    /// <summary>Checks the details and e-mails a confirmation link. Nothing is created until the link is opened.</summary>
    private static async Task<IResult> Start(SignupRequest r, HttpContext http, PlatformDbContext db, PasswordService passwords, IEmailOutbox email,
        IConfiguration configuration, TimeProvider clock, CancellationToken ct)
    {
        if (!SignupEnabled(configuration)) return Results.Problem(title: "Sign-up is closed. Contact us to get an account.", statusCode: 403);
        var code = (r.Code ?? "").Trim().ToUpperInvariant();
        var mail = (r.Email ?? "").Trim();
        var now = clock.GetUtcNow();
        var v = new Validator().Required("companyName", r.CompanyName, 200).Required("adminName", r.AdminName, 100).Required("email", r.Email, 320)
            .Must(Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9_-]{1,19}$"), "code", "Use 2 to 20 letters, digits, - or _.")
            .Must(code != PlatformAdmin.TenantCode, "code", "This code is reserved.")
            .Must(Regex.IsMatch(mail, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"), "email", "Enter a valid e-mail address.");
        foreach (var error in PasswordService.Validate(r.Password)) v.Add("password", error);
        if (v.IsValid && (await db.Set<Tenant>().AnyAsync(t => t.Code == code, ct)
                          || await db.Set<Signup>().AnyAsync(s => s.Code == code && s.CompletedAt == null && s.ExpiresAt > now && s.Email != mail, ct)))
        {
            v.Add("code", "This organization code is taken. Try another.");
        }

        if (!v.IsValid) return Results.ValidationProblem(v.Errors);

        // Signing up again with the same code and e-mail replaces the earlier, unconfirmed attempt.
        await db.Set<Signup>().Where(s => s.Code == code && s.Email == mail && s.CompletedAt == null).ExecuteDeleteAsync(ct);
        var token = TokenService.NewRefreshToken(Guid.Empty);
        var probe = new User { Email = mail, NormalizedEmail = mail.ToLowerInvariant(), DisplayName = r.AdminName!.Trim() };
        var pending = new Signup
        {
            Code = code, CompanyName = r.CompanyName!.Trim(), AdminName = r.AdminName.Trim(), Email = mail, PasswordHash = passwords.Hash(probe, r.Password!),
            TokenHash = TokenService.Hash(token), CreatedAt = now, ExpiresAt = now.Add(LinkLifetime), RequestedByIp = http.Connection.RemoteIpAddress?.ToString(),
        };
        db.Add(pending);
        // Mail sent outside any tenant goes through the platform tenant's outbox (and shows in its e-mail log).
        using var scope = TenantScope.Begin(await PlatformTenantIdAsync(db, ct));
        email.Enqueue(mail, "Confirm your e-mail to start your Profit trial",
            $"Hello {pending.AdminName},\n\nThanks for signing up {pending.CompanyName} for Profit. Open this link within 24 hours to create your workspace:\n\n" +
            $"{AppUrl(configuration)}/signup/verify?token={Uri.EscapeDataString(token)}\n\n" +
            $"Your organization code will be {code}; you and your team type it when signing in.\n\nIf you did not sign up, ignore this e-mail.\n",
            MessageCategories.SignupVerify);
        await db.SaveChangesAsync(ct);
        return Results.Accepted(value: new SignupStarted(mail, pending.ExpiresAt));
    }

    /// <summary>Creates the tenant on the trial plan, with the sign-up's admin, standard roles and numbering.</summary>
    private static async Task<IResult> Verify(SignupVerifyRequest r, PlatformDbContext db, TenantProvisioner provisioner, IEmailOutbox email,
        IConfiguration configuration, IAuditLog audit, TimeProvider clock, CancellationToken ct)
    {
        var invalid = Results.Problem(title: "This link is invalid or has expired. Sign up again.", statusCode: 400);
        if (string.IsNullOrWhiteSpace(r.Token)) return invalid;
        var hash = TokenService.Hash(r.Token);
        var pending = await db.Set<Signup>().SingleOrDefaultAsync(s => s.TokenHash == hash, ct);
        if (pending is null) return invalid;
        if (pending.CompletedAt is not null && pending.TenantId is { } done)
        {
            // Opening the link twice is harmless: show the same result.
            var existing = await db.Set<Tenant>().AsNoTracking().SingleAsync(t => t.Id == done, ct);
            return Results.Ok(await CompletedAsync(db, existing, pending.Email, ct));
        }

        if (pending.ExpiresAt <= clock.GetUtcNow()) return invalid;
        if (await provisioner.ExistsAsync(pending.Code, ct))
            return Results.Problem(title: $"The organization code {pending.Code} was taken in the meantime. Sign up again with another code.", statusCode: 409);

        var tenant = await provisioner.ProvisionAsync(pending.Code, pending.CompanyName, pending.Email, pending.AdminName, "", ct, "TRIAL", pending.PasswordHash);
        pending.CompletedAt = clock.GetUtcNow();
        pending.TenantId = tenant.Id;
        using var scope = TenantScope.Begin(await PlatformTenantIdAsync(db, ct));
        audit.Record("Tenant", tenant.Id, AuditActions.Create, $"{tenant.Code} (self-service sign-up)");
        if (configuration["Platform:AdminEmail"] is { Length: > 0 } operators)
        {
            email.Enqueue(operators, $"New trial: {tenant.Name} ({tenant.Code})",
                $"{pending.AdminName} <{pending.Email}> started a trial for {tenant.Name}, organization code {tenant.Code}.\n", "onboarding.new_tenant");
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(await CompletedAsync(db, tenant, pending.Email, ct));
    }

    private static async Task<SignupCompleted> CompletedAsync(PlatformDbContext db, Tenant tenant, string mail, CancellationToken ct)
    {
        var plan = tenant.PlanId is { } id ? await db.Set<Plan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct) : null;
        return new SignupCompleted(tenant.Code, tenant.Name, mail, plan?.Name ?? "Unlimited", tenant.SubscriptionEndsOn);
    }

    private static Task<Guid> PlatformTenantIdAsync(PlatformDbContext db, CancellationToken ct) =>
        db.Set<Tenant>().AsNoTracking().Where(t => t.Code == PlatformAdmin.TenantCode).Select(t => t.Id).SingleAsync(ct);

    // ---------- Tenant side ----------

    private static async Task<List<PlanOptionDto>> Plans(PlatformDbContext db, ITenantContext context, CancellationToken ct)
    {
        var current = await db.Set<Tenant>().AsNoTracking().Where(t => t.Id == context.TenantId).Select(t => t.PlanId).SingleOrDefaultAsync(ct);
        return (await db.Set<Plan>().AsNoTracking().Where(p => p.IsActive || p.Id == current).OrderBy(p => p.SortOrder).ToListAsync(ct))
            .Select(p => new PlanOptionDto(p.Id, p.Code, p.Name, p.Description, p.Features, p.MaxUsers, p.MaxCompanies, p.MaxProjects, p.MaxStorageMb,
                p.MaxInvoicesPerMonth, p.DefaultDays, p.Id == current)).ToList();
    }

    private static async Task<List<UpgradeRequestDto>> MyRequests(PlatformDbContext db, ITenantContext context, CancellationToken ct) =>
        await Query(db, db.Set<UpgradeRequest>().Where(x => x.TenantId == context.TenantId).OrderByDescending(x => x.CreatedAt).Take(20), ct);

    private static async Task<IResult> RequestUpgrade(UpgradeRequestBody r, PlatformDbContext db, ITenantContext context, IEmailOutbox email,
        IConfiguration configuration, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleAsync(t => t.Id == context.TenantId, ct);
        var plan = await db.Set<Plan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == r.PlanId && p.IsActive, ct);
        var v = new Validator().Must(plan is not null, "planId", "Pick a plan.").MaxLength("note", r.Note, 1000)
            .Must(plan is null || plan.Id != tenant.PlanId || tenant.SubscriptionEndsOn is not null, "planId", "You are already on this plan.");
        if (!v.IsValid) return Results.ValidationProblem(v.Errors);
        if (await db.Set<UpgradeRequest>().AnyAsync(x => x.TenantId == tenant.Id && x.Status == UpgradeRequestStatus.Pending, ct))
            return Results.Problem(title: "You already have a request waiting. Cancel it to ask for a different plan.", statusCode: 409);

        var user = await db.Set<User>().AsNoTracking().SingleAsync(u => u.Id == context.UserId, ct);
        var request = new UpgradeRequest
        {
            TenantId = tenant.Id, PlanId = plan!.Id, FromPlanId = tenant.PlanId, RequestedByUserId = user.Id, RequestedByName = user.DisplayName,
            RequestedByEmail = user.Email, Note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim(), CreatedAt = clock.GetUtcNow(),
        };
        db.Add(request);
        if (configuration["Platform:AdminEmail"] is { Length: > 0 } operators)
        {
            email.Enqueue(operators, $"Plan request: {tenant.Name} wants {plan.Name}",
                $"{user.DisplayName} <{user.Email}> of {tenant.Name} ({tenant.Code}) asked to move to the {plan.Name} plan." +
                (request.Note is null ? "" : $"\n\nNote: {request.Note}") + "\n\nApprove or decline it on the Tenants page.\n", "onboarding.upgrade_requested");
        }

        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/subscription/upgrade-requests/{request.Id}",
            (await Query(db, db.Set<UpgradeRequest>().Where(x => x.Id == request.Id), ct)).Single());
    }

    private static async Task<IResult> CancelRequest(Guid id, PlatformDbContext db, ITenantContext context, TimeProvider clock, CancellationToken ct)
    {
        var request = await db.Set<UpgradeRequest>().SingleOrDefaultAsync(x => x.Id == id && x.TenantId == context.TenantId, ct);
        if (request is null) return Results.NotFound();
        if (request.Status != UpgradeRequestStatus.Pending) return Results.Problem(title: "Only a waiting request can be cancelled.", statusCode: 409);
        request.Status = UpgradeRequestStatus.Cancelled;
        request.DecidedAt = clock.GetUtcNow();
        request.DecidedByName = context.UserName;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    // ---------- Platform side ----------

    private static async Task<List<UpgradeRequestDto>> AllRequests(bool? all, PlatformDbContext db, CancellationToken ct) =>
        await Query(db, db.Set<UpgradeRequest>().Where(x => all == true || x.Status == UpgradeRequestStatus.Pending)
            .OrderBy(x => x.Status).ThenByDescending(x => x.CreatedAt).Take(200), ct);

    private static async Task<IResult> Approve(Guid id, UpgradeDecision? r, PlatformDbContext db, ITenantContext context, IEmailOutbox email,
        IAuditLog audit, IMemoryCache cache, TimeProvider clock, CancellationToken ct)
    {
        var request = await db.Set<UpgradeRequest>().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (request is null) return Results.NotFound();
        if (request.Status != UpgradeRequestStatus.Pending) return Results.Problem(title: "This request has already been decided.", statusCode: 409);
        var tenant = await db.Set<Tenant>().SingleAsync(t => t.Id == request.TenantId, ct);
        var plan = await db.Set<Plan>().AsNoTracking().SingleAsync(p => p.Id == request.PlanId, ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (r?.EndsOn is { } chosen && chosen <= today)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["endsOn"] = ["Pick a date after today."] });

        tenant.PlanId = plan.Id;
        tenant.SubscriptionEndsOn = r?.EndsOn ?? (plan.DefaultDays is { } days ? today.AddDays(days) : null);
        Decide(request, UpgradeRequestStatus.Approved, context, r?.Note, clock);
        audit.Record("Tenant", tenant.Id, "SUBSCRIPTION", $"{plan.Code} until {tenant.SubscriptionEndsOn?.ToString("yyyy-MM-dd") ?? "open"} (request approved)");
        // Sent from the platform tenant's outbox: this request runs as a platform admin.
        email.Enqueue(request.RequestedByEmail, $"You are now on the {plan.Name} plan",
            $"Hello {request.RequestedByName},\n\nYour request was approved: {tenant.Name} is on the {plan.Name} plan" +
            (tenant.SubscriptionEndsOn is { } end ? $" until {end:dd MMM yyyy}" : "") + "." +
            (request.DecisionNote is null ? "" : $"\n\n{request.DecisionNote}") + "\n", "onboarding.upgrade_approved");

        await db.SaveChangesAsync(ct);
        SubscriptionService.Forget(cache, tenant.Id);
        return Results.Ok((await Query(db, db.Set<UpgradeRequest>().Where(x => x.Id == id), ct)).Single());
    }

    private static async Task<IResult> Decline(Guid id, UpgradeDecision? r, PlatformDbContext db, ITenantContext context, IEmailOutbox email,
        TimeProvider clock, CancellationToken ct)
    {
        var request = await db.Set<UpgradeRequest>().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (request is null) return Results.NotFound();
        if (request.Status != UpgradeRequestStatus.Pending) return Results.Problem(title: "This request has already been decided.", statusCode: 409);
        if (string.IsNullOrWhiteSpace(r?.Note))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["note"] = ["Say why, so the customer knows what to do next."] });
        Decide(request, UpgradeRequestStatus.Declined, context, r.Note, clock);
        var plan = await db.Set<Plan>().AsNoTracking().Where(p => p.Id == request.PlanId).Select(p => p.Name).SingleAsync(ct);
        email.Enqueue(request.RequestedByEmail, $"Your request for the {plan} plan",
            $"Hello {request.RequestedByName},\n\nWe could not move you to the {plan} plan yet:\n\n{request.DecisionNote}\n", "onboarding.upgrade_declined");

        await db.SaveChangesAsync(ct);
        return Results.Ok((await Query(db, db.Set<UpgradeRequest>().Where(x => x.Id == id), ct)).Single());
    }

    private static void Decide(UpgradeRequest request, UpgradeRequestStatus status, ITenantContext context, string? note, TimeProvider clock)
    {
        request.Status = status;
        request.DecidedAt = clock.GetUtcNow();
        request.DecidedByName = context.UserName;
        request.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }

    private static async Task<List<UpgradeRequestDto>> Query(PlatformDbContext db, IQueryable<UpgradeRequest> requests, CancellationToken ct)
    {
        var rows = await requests.AsNoTracking().ToListAsync(ct);
        var tenantIds = rows.Select(x => x.TenantId).Distinct().ToList();
        var tenants = await db.Set<Tenant>().AsNoTracking().Where(t => tenantIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var plans = await db.Set<Plan>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return rows.Select(x => new UpgradeRequestDto(x.Id, x.TenantId, tenants[x.TenantId].Code, tenants[x.TenantId].Name, x.PlanId, plans[x.PlanId],
            x.FromPlanId is { } from ? plans.GetValueOrDefault(from) : null, x.RequestedByName, x.RequestedByEmail, x.Note, x.Status, x.CreatedAt,
            x.DecidedAt, x.DecidedByName, x.DecisionNote)).ToList();
    }
}
