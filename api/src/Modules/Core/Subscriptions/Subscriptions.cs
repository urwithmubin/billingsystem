using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Caching.Memory;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Persistence;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Core.Subscriptions;

/// <summary>
/// A subscription plan (PRD section 42): which modules a tenant may use and how much. A null limit means unlimited.
/// Platform-level, not tenant-owned. Tenants without a plan (e.g. the demo tenant) are unlimited.
/// </summary>
public sealed class Plan : Entity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }

    /// <summary>Optional modules this plan includes; see <see cref="Features"/>.</summary>
    public List<string> Features { get; set; } = [];
    public int? MaxUsers { get; set; }
    public int? MaxCompanies { get; set; }
    public int? MaxProjects { get; set; }
    public int? MaxStorageMb { get; set; }
    public int? MaxInvoicesPerMonth { get; set; }

    /// <summary>Length of a new subscription on this plan when no end date is given (trial: 30 days).</summary>
    public int? DefaultDays { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Optional modules a plan can switch on. Setup, masters, approvals and the main dashboard are always included.</summary>
public static class Features
{
    public const string Store = "store";
    public const string Sales = "sales";
    public const string Expenses = "expenses";
    public const string People = "people";
    public const string Reports = "reports";

    public static readonly IReadOnlyList<(string Code, string Name)> All =
        [(Store, "Store and inventory"), (Sales, "Sales and receivables"), (Expenses, "Expenses, travel and claims"), (People, "People and timesheets"), (Reports, "Reports and scheduled reports")];

    /// <summary>The feature behind an API path segment (after /api/v1/), or null when the path is always available.</summary>
    public static string? ForSegment(string segment) => segment switch
    {
        "stock-documents" or "stock-balances" or "stock-movements" or "stores" => Store,
        "invoices" or "credit-notes" or "receipts" or "receivables" or "customer-orders" or "recurring-invoices"
            or "quotes" or "delivery-challans" or "eway-bills" => Sales,
        "expenses" or "travel-requests" or "advances" or "reimbursements" or "claim-employees" or "expense-categories" or "vendor-payments" => Expenses,
        "timesheets" or "project-allocations" or "people" => People,
        "reports" or "report-schedules" or "accounting" or "finance" => Reports,
        _ => null,
    };
}

public enum SubscriptionState
{
    /// <summary>No plan: everything, no limits (legacy and demo tenants).</summary>
    Unlimited = 0,
    Trial = 1,
    Active = 2,

    /// <summary>Past the end date but inside the grace period: full access, with a warning.</summary>
    Grace = 3,

    /// <summary>Past the grace period: sign-in, viewing and exports work; nothing can be changed.</summary>
    ReadOnly = 4,
}

public sealed record PlanLimits(int? MaxUsers, int? MaxCompanies, int? MaxProjects, int? MaxStorageMb, int? MaxInvoicesPerMonth);

public sealed record SubscriptionSnapshot(Guid? PlanId, string? PlanCode, string? PlanName, SubscriptionState State, DateOnly? EndsOn, DateOnly? GraceEndsOn,
    IReadOnlySet<string> Features, PlanLimits Limits)
{
    public bool Allows(string feature) => State == SubscriptionState.Unlimited || Features.Contains(feature);
}

public sealed record UsageItem(string Key, string Label, long Used, int? Limit, string Unit);

public sealed record SubscriptionDto(Guid? PlanId, string? PlanCode, string? PlanName, SubscriptionState State, DateOnly? EndsOn, DateOnly? GraceEndsOn,
    List<FeatureDto> Features, List<UsageItem> Usage);

public sealed record FeatureDto(string Code, string Name, bool Included);

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> b)
    {
        b.ToTable("plans", CoreSchema.Name);
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasIndex(x => x.Code).IsUnique();
    }
}

public sealed class SubscriptionService(PlatformDbContext db, IMemoryCache cache, TimeProvider clock)
{
    private static string Key(Guid tenantId) => $"subscription:{tenantId:N}";

    public static void Forget(IMemoryCache cache, Guid tenantId) => cache.Remove(Key(tenantId));

    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>The tenant's plan and state, cached for a minute.</summary>
    public async Task<SubscriptionSnapshot> GetAsync(Guid tenantId, CancellationToken ct) =>
        (await cache.GetOrCreateAsync(Key(tenantId), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
            var tenant = await db.Set<Tenant>().AsNoTracking().SingleAsync(t => t.Id == tenantId, ct);
            var plan = tenant.PlanId is { } planId ? await db.Set<Plan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId, ct) : null;
            return Snapshot(tenant, plan, Today);
        }))!;

    public static SubscriptionSnapshot Snapshot(Tenant tenant, Plan? plan, DateOnly today)
    {
        if (plan is null) return new(null, null, null, SubscriptionState.Unlimited, null, null, new HashSet<string>(), new PlanLimits(null, null, null, null, null));
        var graceEnds = tenant.SubscriptionEndsOn?.AddDays(tenant.GraceDays);
        var state = tenant.SubscriptionEndsOn is not { } ends || today <= ends
            ? plan.Code == "TRIAL" ? SubscriptionState.Trial : SubscriptionState.Active
            : today <= graceEnds ? SubscriptionState.Grace : SubscriptionState.ReadOnly;
        return new(plan.Id, plan.Code, plan.Name, state, tenant.SubscriptionEndsOn, graceEnds, plan.Features.ToHashSet(),
            new PlanLimits(plan.MaxUsers, plan.MaxCompanies, plan.MaxProjects, plan.MaxStorageMb, plan.MaxInvoicesPerMonth));
    }

    /// <summary>Current usage for the tenant in scope (row-level security limits each count to it).</summary>
    public async Task<List<UsageItem>> UsageAsync(PlanLimits limits, CancellationToken ct)
    {
        var monthStart = new DateTimeOffset(Today.Year, Today.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return
        [
            new("users", "Active users", await CountAsync("SELECT count(*) AS \"Value\" FROM auth.users WHERE status = 1", ct), limits.MaxUsers, ""),
            new("companies", "Companies", await CountAsync("SELECT count(*) AS \"Value\" FROM core.companies", ct), limits.MaxCompanies, ""),
            new("projects", "Projects", await CountAsync("SELECT count(*) AS \"Value\" FROM project.projects", ct), limits.MaxProjects, ""),
            new("storage", "File storage", (await CountAsync("SELECT coalesce(sum(size_bytes), 0)::bigint AS \"Value\" FROM system.attachments", ct) + 1024 * 1024 - 1) / (1024 * 1024),
                limits.MaxStorageMb, "MB"),
            new("invoices", "Invoices this month", await db.Database.SqlQuery<long>(
                $"SELECT count(*) AS \"Value\" FROM sales.invoices WHERE created_at >= {monthStart}").SingleAsync(ct), limits.MaxInvoicesPerMonth, ""),
        ];
    }

    private Task<long> CountAsync(string sql, CancellationToken ct) => db.Database.SqlQueryRaw<long>(sql).SingleAsync(ct);
}

/// <summary>
/// Applied to every /api/v1 endpoint: blocks modules the tenant's plan does not include, blocks changes once the
/// subscription is past its grace period (read-only), and enforces plan limits when users, companies, projects,
/// attachments or invoices are created. Sign-in, account and subscription endpoints are always allowed.
/// </summary>
public sealed class SubscriptionFilter : IEndpointFilter
{
    private static readonly HashSet<string> AlwaysAllowed = ["auth", "subscription", "platform", "notifications", "permissions"];

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var tenant = http.RequestServices.GetService(typeof(ITenantContext)) as ITenantContext;
        if (tenant?.TenantId is not { } tenantId || tenant.UserId is null) return await next(context);

        var path = http.Request.Path.Value ?? "";
        var rest = path.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase) ? path[8..].TrimEnd('/') : path.Trim('/');
        var segment = rest.Split('/')[0].ToLowerInvariant();
        if (AlwaysAllowed.Contains(segment)) return await next(context);

        var service = (SubscriptionService)http.RequestServices.GetService(typeof(SubscriptionService))!;
        var sub = await service.GetAsync(tenantId, http.RequestAborted);
        if (sub.State == SubscriptionState.Unlimited) return await next(context);

        if (Features.ForSegment(segment) is { } feature && !sub.Allows(feature))
        {
            var name = Features.All.First(f => f.Code == feature).Name;
            return Blocked($"Your {sub.PlanName} plan does not include {name.ToLowerInvariant()}. Ask your administrator to upgrade.", "plan-feature");
        }

        var method = http.Request.Method;
        if (sub.State == SubscriptionState.ReadOnly && !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
        {
            return Blocked($"Your subscription ended on {sub.EndsOn:dd MMM yyyy}. The account is read-only until it is renewed.", "subscription-read-only");
        }

        if (HttpMethods.IsPost(method) && Limit(rest, sub.Limits) is { } limit)
        {
            var usage = await service.UsageAsync(sub.Limits, http.RequestAborted);
            var used = usage.Single(u => u.Key == limit.Key).Used;
            if (used >= limit.Max)
            {
                return Blocked($"Your {sub.PlanName} plan allows {limit.Max}{(limit.Key == "storage" ? " MB of file storage" : " " + limit.Label)}. Remove some or upgrade the plan.", "plan-limit");
            }
        }

        return await next(context);
    }

    private static (string Key, string Label, int Max)? Limit(string rest, PlanLimits l) => rest.ToLowerInvariant() switch
    {
        "users" when l.MaxUsers is { } m => ("users", "active users", m),
        "companies" when l.MaxCompanies is { } m => ("companies", "companies", m),
        "projects" when l.MaxProjects is { } m => ("projects", "projects", m),
        "attachments" when l.MaxStorageMb is { } m => ("storage", "MB", m),
        "invoices" when l.MaxInvoicesPerMonth is { } m => ("invoices", "invoices a month", m),
        _ => null,
    };

    private static IResult Blocked(string title, string type) =>
        Results.Problem(title: title, statusCode: StatusCodes.Status403Forbidden, type: type);
}

internal static class SubscriptionEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        // What the tenant's plan includes and how much is used. Any signed-in user can read it (the UI uses it to hide
        // modules and show the banner); only admins see the usage numbers.
        api.MapGet("/subscription", async (ITenantContext context, SubscriptionService service, IAccessControl access, CancellationToken ct) =>
        {
            var sub = await service.GetAsync(context.TenantId!.Value, ct);
            var admin = await access.IsTenantAdminAsync(ct) || await access.HasPermissionAsync(Permissions.Setup.UsersManage, ct);
            return new SubscriptionDto(sub.PlanId, sub.PlanCode, sub.PlanName, sub.State, sub.EndsOn, sub.GraceEndsOn,
                Features.All.Select(f => new FeatureDto(f.Code, f.Name, sub.Allows(f.Code))).ToList(),
                admin ? await service.UsageAsync(sub.Limits, ct) : []);
        }).WithTags("Subscription");
    }
}
