using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Workflow.Domain;
using Platform.Modules.Workflow.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Workflow.Endpoints;

public sealed record ApprovalLevelModel(int Level, string Name, decimal MinAmount, Guid? RoleId, Guid? UserId, string? Department = null, Guid? ProjectId = null,
    int? EscalateAfterHours = null, Guid? EscalateToUserId = null, Guid? EscalateToRoleId = null);

public sealed record ApprovalTaskDto(Guid Id, ApprovalKind Kind, Guid DocumentId, string? DocumentNo, string Summary, decimal Amount,
    int Level, string LevelName, Guid? SubmittedBy, string? SubmittedByName, DateTimeOffset SubmittedAt, DateTimeOffset? EscalatedAt = null);

public sealed record ApprovalHistoryDto(int Level, ApprovalStepAction Action, Guid? UserId, string? UserName, string? Remarks, DateTimeOffset At, string? OnBehalfOfName = null);

public sealed record DelegationDto(Guid Id, Guid FromUserId, string FromUserName, Guid ToUserId, string ToUserName, DateOnly StartsOn, DateOnly EndsOn,
    string? Reason, bool Cancelled, string State);

public sealed record DelegationPerson(Guid Id, string Name);

public sealed record DelegationRequest(Guid? FromUserId, Guid ToUserId, DateOnly StartsOn, DateOnly EndsOn, string? Reason);

internal static class WorkflowEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        DelegationEndpoints.Map(api);

        var levels = api.MapGroup("/approval-levels").WithTags("Workflow");
        levels.MapGet("/{kind}", async (ApprovalKind kind, PlatformDbContext db, CancellationToken ct) =>
            await db.Set<ApprovalLevel>().AsNoTracking().Where(l => l.Kind == kind)
                .OrderBy(l => l.Level).ThenBy(l => l.Department).ThenBy(l => l.ProjectId)
                .Select(l => new ApprovalLevelModel(l.Level, l.Name, l.MinAmount, l.RoleId, l.UserId, l.Department, l.ProjectId, l.EscalateAfterHours, l.EscalateToUserId, l.EscalateToRoleId)).ToListAsync(ct))
            .RequirePermission(Permissions.Setup.WorkflowManage);

        levels.MapPut("/{kind}", async (ApprovalKind kind, List<ApprovalLevelModel> models, PlatformDbContext db, CancellationToken ct) =>
        {
            var v = new Validator().Must(Enum.IsDefined(kind), "kind", "Unknown document kind.")
                .Must(models.Count <= 50, "levels", "At most 50 rules.")
                .Must(models.Select(m => (m.Level, Department: m.Department?.Trim().ToUpperInvariant() ?? "", m.ProjectId)).Distinct().Count() == models.Count,
                    "levels", "Each level can have only one rule per department and project.");
            for (var i = 0; i < models.Count; i++)
            {
                v.Required($"levels[{i}].name", models[i].Name, 100)
                    .Must(models[i].Level is >= 1 and <= 5, $"levels[{i}].level", "Use levels 1 to 5.")
                    .Must(models[i].MinAmount >= 0, $"levels[{i}].minAmount", "Cannot be negative.")
                    .Must(models[i].RoleId is null || models[i].UserId is null, $"levels[{i}].userId", "Pick a role or a user, not both.")
                    .MaxLength($"levels[{i}].department", models[i].Department, 100)
                    .Must(models[i].EscalateAfterHours is null or (>= 1 and <= 720), $"levels[{i}].escalateAfterHours", "Use 1 to 720 hours.")
                    .Must(models[i].EscalateToRoleId is null || models[i].EscalateToUserId is null, $"levels[{i}].escalateToUserId", "Pick a role or a user, not both.")
                    .Must(models[i].EscalateAfterHours is not null || (models[i].EscalateToRoleId is null && models[i].EscalateToUserId is null),
                        $"levels[{i}].escalateAfterHours", "Say after how many hours to escalate.");
            }

            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            db.RemoveRange(await db.Set<ApprovalLevel>().Where(l => l.Kind == kind).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            foreach (var m in models.OrderBy(m => m.Level))
            {
                db.Add(new ApprovalLevel
                {
                    Kind = kind, Level = m.Level, Name = m.Name.Trim(), MinAmount = m.MinAmount, RoleId = m.RoleId, UserId = m.UserId,
                    Department = string.IsNullOrWhiteSpace(m.Department) ? null : m.Department.Trim(), ProjectId = m.ProjectId,
                    EscalateAfterHours = m.EscalateAfterHours, EscalateToUserId = m.EscalateToUserId, EscalateToRoleId = m.EscalateToRoleId,
                });
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Permissions.Setup.WorkflowManage);

        var approvals = api.MapGroup("/approvals").WithTags("Workflow");

        // Open approvals the caller can act on, oldest first.
        approvals.MapGet("/inbox", async (ApprovalKind? kind, PlatformDbContext db, ApprovalEngine engine, IAccessControl access, CancellationToken ct) =>
        {
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            var q = db.Set<ApprovalTask>().AsNoTracking().Where(t => t.Status == ApprovalTaskStatus.Open);
            if (kind is not null) q = q.Where(t => t.Kind == kind);
            if (allowed is not null) q = q.Where(t => t.CompanyId == null || allowed.Contains(t.CompanyId.Value));
            var mine = new List<ApprovalTaskDto>();
            foreach (var t in await q.OrderBy(t => t.SubmittedAt).Take(500).ToListAsync(ct))
            {
                if (await engine.CanApproveAsync(t.Kind, t, t.SubmittedBy, ct))
                {
                    mine.Add(new ApprovalTaskDto(t.Id, t.Kind, t.DocumentId, t.DocumentNo, t.Summary, t.Amount, t.Level, t.LevelName, t.SubmittedBy, t.SubmittedByName, t.SubmittedAt, t.EscalatedAt));
                }
            }

            return mine;
        });

        approvals.MapGet("/history/{kind}/{documentId:guid}", async (ApprovalKind kind, Guid documentId, ApprovalEngine engine, CancellationToken ct) =>
            (await engine.HistoryAsync(kind, documentId, ct)).Select(h => new ApprovalHistoryDto(h.Level, h.Action, h.UserId, h.UserName, h.Remarks, h.At, h.OnBehalfOfName)).ToList())
            .RequirePermission(Permissions.Sales.View, Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesApprove,
                Permissions.Expenses.View, Permissions.Expenses.Manage, Permissions.Expenses.Approve);
    }
}
