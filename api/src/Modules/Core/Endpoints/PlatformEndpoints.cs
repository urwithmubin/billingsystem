using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Numbering;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Core.Endpoints;

public sealed record NumberingRuleDto(Guid Id, string DocumentType, string Name, Guid? CompanyId, string Pattern, int MinDigits, string Example, uint RowVersion);

public sealed record NumberingRuleRequest(string Pattern, int MinDigits, uint? RowVersion);

public sealed record AuditEventDto(Guid Id, string EntityType, Guid EntityId, string Action, Guid? UserId, DateTimeOffset OccurredAt, string? IpAddress, string? Changes, string? Remarks);

public sealed record AuditQuery(int? Page, int? PageSize, string? EntityType, Guid? EntityId, Guid? UserId, string? Action, DateTimeOffset? From, DateTimeOffset? To);

public sealed record EmailMessageDto(Guid Id, string To, string Subject, string Body, string? Category, EmailStatus Status, int Attempts,
    DateTimeOffset CreatedAt, DateTimeOffset? SentAt, string? LastError, string? AttachmentName = null);

/// <summary>Numbering rules, the audit trail and the e-mail log.</summary>
internal static class PlatformEndpoints
{
    private static readonly NumberingContext SampleContext =
        new(new DateOnly(2026, 4, 1), CompanyCode: "ACME", BranchCode: "HO", FinancialYearCode: "2026-27", ProjectCode: "PRJ01", CustomerCode: "CUST01");

    public static void Map(IEndpointRouteBuilder api)
    {
        var numbering = api.MapGroup("/numbering-rules").WithTags("Numbering").RequirePermission(Permissions.Setup.NumberingManage);
        numbering.MapGet("/", ListRules);
        numbering.MapPut("/{id:guid}", UpdateRule);

        api.MapGet("/audit-events", ListAudit).WithTags("Audit").RequirePermission(Permissions.Audit.View);

        // E-mail log for this tenant: what was queued, sent or failed.
        api.MapGet("/email-outbox", async ([AsParameters] PageQuery page, EmailStatus? status, PlatformDbContext db, ITenantContext tenant, CancellationToken ct) =>
        {
            var q = db.Set<EmailMessage>().AsNoTracking().Where(m => m.TenantId == tenant.TenantId);
            if (status is not null) q = q.Where(m => m.Status == status);
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(m => EF.Functions.ILike(m.To, term) || EF.Functions.ILike(m.Subject, term));
            }

            return await q.OrderByDescending(m => m.CreatedAt)
                .Select(m => new EmailMessageDto(m.Id, m.To, m.Subject, m.Body, m.Category, m.Status, m.Attempts, m.CreatedAt, m.SentAt, m.LastError, m.AttachmentName))
                .ToPagedAsync(page, ct);
        }).WithTags("Audit").RequirePermission(Permissions.Audit.View);
    }

    private static NumberingRuleDto ToDto(NumberingRule r) => new(
        r.Id, r.DocumentType, r.Name, r.CompanyId, r.Pattern, r.MinDigits,
        NumberPattern.Format(NumberPattern.RenderScope(r.Pattern, SampleContext), 1, r.MinDigits), r.RowVersion);

    private static async Task<List<NumberingRuleDto>> ListRules(PlatformDbContext db, CancellationToken ct) =>
        (await db.Set<NumberingRule>().AsNoTracking().OrderBy(r => r.DocumentType).ToListAsync(ct)).Select(ToDto).ToList();

    private static async Task<Results<Ok<NumberingRuleDto>, NotFound, ValidationProblem>> UpdateRule(
        Guid id, NumberingRuleRequest request, PlatformDbContext db, CancellationToken ct)
    {
        var rule = await db.Set<NumberingRule>().SingleOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null)
        {
            return TypedResults.NotFound();
        }

        var v = new Validator().Must(request.MinDigits is >= 1 and <= 12, "minDigits", "Must be between 1 and 12.");
        foreach (var error in NumberPattern.Validate(request.Pattern))
        {
            v.Add("pattern", error);
        }

        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        Concurrency.Expect(db, rule, request.RowVersion);
        rule.Pattern = request.Pattern.Trim();
        rule.MinDigits = request.MinDigits;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(ToDto(rule));
    }

    private static async Task<PagedResult<AuditEventDto>> ListAudit([AsParameters] AuditQuery query, PlatformDbContext db, CancellationToken ct)
    {
        var q = db.Set<AuditEvent>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.EntityType)) q = q.Where(e => e.EntityType == query.EntityType);
        if (query.EntityId is { } entityId) q = q.Where(e => e.EntityId == entityId);
        if (query.UserId is { } userId) q = q.Where(e => e.UserId == userId);
        if (!string.IsNullOrWhiteSpace(query.Action)) q = q.Where(e => e.Action == query.Action.ToUpper());
        if (query.From is { } from) q = q.Where(e => e.OccurredAt >= from);
        if (query.To is { } to) q = q.Where(e => e.OccurredAt < to);

        return await q.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Select(e => new AuditEventDto(e.Id, e.EntityType, e.EntityId, e.Action, e.UserId, e.OccurredAt, e.IpAddress, e.Changes, e.Remarks))
            .ToPagedAsync(new PageQuery(query.Page, query.PageSize, null), ct);
    }
}
