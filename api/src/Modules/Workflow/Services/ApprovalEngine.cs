using Microsoft.EntityFrameworkCore;
using Platform.Modules.Workflow.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Workflow.Services;

/// <summary>What the inbox shows for a document waiting for approval, and what routing rules match on.</summary>
public sealed record ApprovalSubject(string? DocumentNo, string Summary, decimal Amount, Guid? CompanyId, string? Department = null, Guid? ProjectId = null);

/// <summary>
/// Multi-level approval (PRD section 28): submit → level 1 … level N → approved, with return for correction at
/// any level. Levels come from <see cref="ApprovalLevel"/> rows for the kind whose minimum amount the document
/// reaches; with none configured there is one level open to holders of the kind's approve permission.
/// The submitter cannot approve their own document unless they are a tenant admin.
/// </summary>
public sealed class ApprovalEngine(
    PlatformDbContext db, IAccessControl access, ITenantContext context, TimeProvider clock, IApproverDirectory directory, IEmailOutbox email,
    Microsoft.Extensions.Configuration.IConfiguration configuration)
{
    public static string ApprovePermission(ApprovalKind kind) => kind switch
    {
        ApprovalKind.Invoice => Permissions.Sales.InvoicesApprove,
        _ => Permissions.Expenses.Approve,
    };

    public async Task SubmitAsync(ApprovalKind kind, IApprovable document, ApprovalSubject subject, CancellationToken ct)
    {
        if (document.PendingApprovalLevel is not null) throw new BusinessRuleException("This document is already waiting for approval.");
        document.SubmittedBy = context.UserId;
        Record(kind, document.Id, 0, ApprovalStepAction.Submitted, null);
        await OpenNextAsync(kind, document, subject, 0, ct);
    }

    /// <summary>Approves the current level. Returns true when no levels remain and the document is fully approved.</summary>
    public async Task<bool> ApproveAsync(ApprovalKind kind, IApprovable document, ApprovalSubject subject, string? remarks, CancellationToken ct)
    {
        var level = document.PendingApprovalLevel ?? throw new BusinessRuleException("This document is not waiting for approval.");
        var task = await OpenTaskAsync(kind, document.Id, ct);
        var onBehalfOf = await AuthorizeAsync(kind, task, document.SubmittedBy, ct);

        task.Status = ApprovalTaskStatus.Done;
        Record(kind, document.Id, level, ApprovalStepAction.Approved, remarks, onBehalfOf);
        var done = !await OpenNextAsync(kind, document, subject, level, ct);
        if (done) await NotifySubmitterAsync(kind, document, task, "approved", remarks, ct);
        return done;
    }

    /// <summary>Sends the document back to its author for correction.</summary>
    public async Task ReturnAsync(ApprovalKind kind, IApprovable document, string? remarks, CancellationToken ct)
    {
        var level = document.PendingApprovalLevel ?? throw new BusinessRuleException("This document is not waiting for approval.");
        if (string.IsNullOrWhiteSpace(remarks)) throw new BusinessRuleException("Say what needs correcting.", "remarks");
        var task = await OpenTaskAsync(kind, document.Id, ct);
        var onBehalfOf = await AuthorizeAsync(kind, task, null, ct);

        task.Status = ApprovalTaskStatus.Done;
        document.PendingApprovalLevel = null;
        Record(kind, document.Id, level, ApprovalStepAction.Returned, remarks, onBehalfOf);
        await NotifySubmitterAsync(kind, document, task, "returned for correction", remarks, ct);
    }

    /// <summary>Rejects the document outright; the caller moves it to its rejected status.</summary>
    public async Task RejectAsync(ApprovalKind kind, IApprovable document, string? remarks, CancellationToken ct)
    {
        var level = document.PendingApprovalLevel ?? throw new BusinessRuleException("This document is not waiting for approval.");
        if (string.IsNullOrWhiteSpace(remarks)) throw new BusinessRuleException("Give a reason for rejecting.", "remarks");
        var task = await OpenTaskAsync(kind, document.Id, ct);
        var onBehalfOf = await AuthorizeAsync(kind, task, document.SubmittedBy, ct);

        task.Status = ApprovalTaskStatus.Done;
        document.PendingApprovalLevel = null;
        Record(kind, document.Id, level, ApprovalStepAction.Rejected, remarks, onBehalfOf);
        await NotifySubmitterAsync(kind, document, task, "rejected", remarks, ct);
    }

    /// <summary>Closes any open approval when a document is cancelled or withdrawn.</summary>
    public async Task CloseAsync(ApprovalKind kind, IApprovable document, string? remarks, CancellationToken ct)
    {
        if (document.PendingApprovalLevel is not { } level) return;
        (await OpenTaskAsync(kind, document.Id, ct)).Status = ApprovalTaskStatus.Done;
        document.PendingApprovalLevel = null;
        Record(kind, document.Id, level, ApprovalStepAction.Cancelled, remarks);
    }

    /// <summary>Whether the current user may act on the task (used for the inbox and to show buttons).</summary>
    public async Task<bool> CanApproveAsync(ApprovalKind kind, ApprovalTask task, Guid? submittedBy, CancellationToken ct) =>
        (await ResolveAsync(kind, task, submittedBy, ct)).Can;

    /// <summary>Who may act: tenant admins; the level's user, role or permission holders; once escalated, the
    /// escalation user or role; and anyone an eligible approver has delegated to for today.</summary>
    private async Task<(bool Can, string? OnBehalfOf)> ResolveAsync(ApprovalKind kind, ApprovalTask task, Guid? submittedBy, CancellationToken ct)
    {
        if (await access.IsTenantAdminAsync(ct)) return (true, null);
        if (submittedBy is not null && submittedBy == context.UserId) return (false, null);

        var permission = ApprovePermission(kind);
        var me = context.UserId;
        var roles = await access.RoleIdsAsync(ct);
        if (task.EscalatedAt is not null && (task.EscalateToUserId == me || (task.EscalateToRoleId is { } er && roles.Contains(er)))) return (true, null);
        var direct = task.ApproverUserId is { } userId ? userId == me
            : task.ApproverRoleId is { } roleId ? roles.Contains(roleId)
            : await access.HasPermissionAsync(permission, ct);
        if (direct) return (true, null);

        foreach (var d in await DelegationsToMeAsync(ct))
        {
            if (d.FromUserId == submittedBy) continue;
            if (await directory.IsApproverAsync(d.FromUserId, task.ApproverUserId, task.ApproverRoleId, permission, task.CompanyId, ct)
                || (task.EscalatedAt is not null && (task.EscalateToUserId is not null || task.EscalateToRoleId is not null)
                    && await directory.IsApproverAsync(d.FromUserId, task.EscalateToUserId, task.EscalateToRoleId, permission, task.CompanyId, ct)))
            {
                return (true, d.FromUserName);
            }
        }

        return (false, null);
    }

    private async Task<string?> AuthorizeAsync(ApprovalKind kind, ApprovalTask task, Guid? submittedBy, CancellationToken ct)
    {
        var (can, onBehalfOf) = await ResolveAsync(kind, task, submittedBy, ct);
        return can ? onBehalfOf : throw new PermissionDeniedException(ApprovePermission(kind));
    }

    private List<ApprovalDelegation>? delegationsToMe;

    private async Task<List<ApprovalDelegation>> DelegationsToMeAsync(CancellationToken ct)
    {
        if (delegationsToMe is not null) return delegationsToMe;
        var today = Today;
        return delegationsToMe = context.UserId is not { } me ? [] : await db.Set<ApprovalDelegation>().AsNoTracking()
            .Where(d => d.ToUserId == me && d.CancelledAt == null && d.StartsOn <= today && d.EndsOn >= today)
            .OrderBy(d => d.StartsOn).ToListAsync(ct);
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>
    /// Escalates open tasks in the current tenant whose wait has passed the level's limit: records it in the
    /// history, lets the escalation user or role act, and e-mails them (or, with no target, reminds the approvers).
    /// </summary>
    public async Task<int> EscalateDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.Set<ApprovalTask>()
            .Where(t => t.Status == ApprovalTaskStatus.Open && t.EscalatedAt == null && t.EscalateAt != null && t.EscalateAt <= now)
            .OrderBy(t => t.EscalateAt).Take(200).ToListAsync(ct);
        foreach (var task in due)
        {
            task.EscalatedAt = now;
            var hours = Math.Max(1, (int)Math.Round((now - task.SubmittedAt).TotalHours));
            var permission = ApprovePermission(task.Kind);
            var hasTarget = task.EscalateToUserId is not null || task.EscalateToRoleId is not null;
            var recipients = hasTarget
                ? await directory.ApproversAsync(task.EscalateToUserId, task.EscalateToRoleId, permission, task.CompanyId, ct)
                : await directory.ApproversAsync(task.ApproverUserId, task.ApproverRoleId, permission, task.CompanyId, ct);
            Record(task.Kind, task.DocumentId, task.Level, ApprovalStepAction.Escalated,
                $"Waiting about {hours} h at {task.LevelName}. " + (hasTarget ? $"Escalated to {string.Join(", ", recipients.Select(r => r.Name))}." : "Approvers reminded."),
                userName: "System");
            foreach (var r in recipients.Where(r => r.UserId != task.SubmittedBy))
            {
                email.Enqueue(r.Email, $"{(hasTarget ? "Escalated" : "Reminder")}: {Title(task)} is waiting for approval",
                    $"Hello {r.Name},\n\n{Title(task)} for {task.Amount:N2}, submitted by {task.SubmittedByName ?? "someone"}, has waited about {hours} hours " +
                    $"at level {task.Level} ({task.LevelName}).{(hasTarget ? " It has been escalated to you, so you can approve it now." : "")}\n\n" +
                    $"Open it: {Link(task.Kind, task.DocumentId)}\n",
                    "approval.escalated");
            }
        }

        return due.Count;
    }

    public Task<List<ApprovalHistory>> HistoryAsync(ApprovalKind kind, Guid documentId, CancellationToken ct) =>
        db.Set<ApprovalHistory>().AsNoTracking().Where(h => h.Kind == kind && h.DocumentId == documentId).OrderBy(h => h.At).ToListAsync(ct);

    private async Task<bool> OpenNextAsync(ApprovalKind kind, IApprovable document, ApprovalSubject subject, int afterLevel, CancellationToken ct)
    {
        var submitterName = afterLevel == 0 ? null : await db.Set<ApprovalHistory>().AsNoTracking()
            .Where(h => h.Kind == kind && h.DocumentId == document.Id && h.Action == ApprovalStepAction.Submitted)
            .OrderByDescending(h => h.At).Select(h => h.UserName).FirstOrDefaultAsync(ct);
        var configured = await db.Set<ApprovalLevel>().AsNoTracking().Where(l => l.Kind == kind).ToListAsync(ct);
        var next = Route(configured, subject, afterLevel);

        if (next is null)
        {
            document.PendingApprovalLevel = null;
            return false;
        }

        document.PendingApprovalLevel = next.Level;
        var task = new ApprovalTask
        {
            Kind = kind,
            DocumentId = document.Id,
            DocumentNo = subject.DocumentNo,
            Summary = subject.Summary,
            Amount = subject.Amount,
            CompanyId = subject.CompanyId,
            Level = next.Level,
            LevelName = next.Name,
            ApproverRoleId = next.RoleId,
            ApproverUserId = next.UserId,
            SubmittedBy = document.SubmittedBy,
            SubmittedByName = submitterName ?? context.UserName,
            SubmittedAt = clock.GetUtcNow(),
            EscalateAt = next.EscalateAfterHours is int hours and > 0 ? clock.GetUtcNow().AddHours(hours) : null,
            EscalateToUserId = next.EscalateToUserId,
            EscalateToRoleId = next.EscalateToRoleId,
        };
        db.Add(task);
        await NotifyApproversAsync(kind, document, task, ct);
        return true;
    }

    // ---------- E-mail ----------

    public static string DocumentPath(ApprovalKind kind, Guid id) => kind switch
    {
        ApprovalKind.Invoice => $"/sales/invoices/{id}",
        ApprovalKind.Expense => $"/expenses/{id}",
        ApprovalKind.TravelRequest => $"/travel/{id}",
        ApprovalKind.Advance => $"/advances/{id}",
        _ => $"/reimbursements/{id}",
    };

    private string Link(ApprovalKind kind, Guid id) => $"{(configuration["Email:AppUrl"] ?? "http://localhost:5173").TrimEnd('/')}{DocumentPath(kind, id)}";

    private static string Title(ApprovalTask task) => $"{task.Summary}{(task.DocumentNo is null ? "" : $" ({task.DocumentNo})")}";

    private async Task NotifyApproversAsync(ApprovalKind kind, IApprovable document, ApprovalTask task, CancellationToken ct)
    {
        var recipients = (await directory.ApproversAsync(task.ApproverUserId, task.ApproverRoleId, ApprovePermission(kind), task.CompanyId, ct))
            .Where(r => r.UserId != document.SubmittedBy).ToList();
        foreach (var r in recipients)
        {
            email.Enqueue(r.Email, $"Approval needed: {Title(task)}",
                $"Hello {r.Name},\n\n{task.SubmittedByName ?? "Someone"} submitted {Title(task)} for {task.Amount:N2}. " +
                $"It is waiting for your approval at level {task.Level} ({task.LevelName}).\n\nOpen it: {Link(kind, task.DocumentId)}\n",
                "approval.pending");
        }

        // People covering for an approver hear about it too.
        var today = Today;
        var ids = recipients.Select(r => r.UserId).ToList();
        var delegations = await db.Set<ApprovalDelegation>().AsNoTracking()
            .Where(d => ids.Contains(d.FromUserId) && d.CancelledAt == null && d.StartsOn <= today && d.EndsOn >= today).ToListAsync(ct);
        foreach (var group in delegations.Where(d => d.ToUserId != document.SubmittedBy && !ids.Contains(d.ToUserId)).GroupBy(d => d.ToUserId))
        {
            if (await directory.UserAsync(group.Key, ct) is not { } r) continue;
            var forWhom = string.Join(", ", group.Select(d => d.FromUserName).Distinct());
            email.Enqueue(r.Email, $"Approval needed (for {forWhom}): {Title(task)}",
                $"Hello {r.Name},\n\nYou are covering approvals for {forWhom}. {task.SubmittedByName ?? "Someone"} submitted {Title(task)} for {task.Amount:N2}, " +
                $"waiting at level {task.Level} ({task.LevelName}).\n\nOpen it: {Link(kind, task.DocumentId)}\n",
                "approval.pending");
        }
    }

    private async Task NotifySubmitterAsync(ApprovalKind kind, IApprovable document, ApprovalTask task, string outcome, string? remarks, CancellationToken ct)
    {
        if (document.SubmittedBy is not { } submitter || submitter == context.UserId) return;
        if (await directory.UserAsync(submitter, ct) is not { } r) return;
        var note = string.IsNullOrWhiteSpace(remarks) ? "" : $"\n\nRemarks from {context.UserName ?? "the approver"}: {remarks.Trim()}";
        email.Enqueue(r.Email, $"{Title(task)} was {outcome}",
            $"Hello {r.Name},\n\n{Title(task)} for {task.Amount:N2} was {outcome} by {context.UserName ?? "an approver"}.{note}\n\n" +
            $"Open it: {Link(kind, task.DocumentId)}\n",
            $"approval.{outcome.Split(' ')[0]}");
    }

    /// <summary>
    /// Picks the next level after <paramref name="afterLevel"/>. Per level number the most specific rule whose
    /// department and project match wins (project beats department beats general); the level applies if the amount
    /// reaches that rule's minimum. With no rules at all, or none matching this department/project, there is one
    /// default level so a document never skips approval just because its department has no rule.
    /// </summary>
    public static ApprovalLevel? Route(IReadOnlyList<ApprovalLevel> configured, ApprovalSubject subject, int afterLevel)
    {
        var matching = configured
            .Where(l => l.Department is null || string.Equals(l.Department.Trim(), subject.Department?.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(l => l.ProjectId is null || l.ProjectId == subject.ProjectId)
            .ToList();
        if (matching.Count == 0) return afterLevel == 0 ? new ApprovalLevel { Level = 1, Name = "Approval" } : null;

        return matching.GroupBy(l => l.Level).OrderBy(g => g.Key)
            .Where(g => g.Key > afterLevel)
            .Select(g => g.OrderByDescending(l => (l.ProjectId is null ? 0 : 2) + (l.Department is null ? 0 : 1)).First())
            .FirstOrDefault(l => subject.Amount >= l.MinAmount);
    }

    private async Task<ApprovalTask> OpenTaskAsync(ApprovalKind kind, Guid documentId, CancellationToken ct) =>
        await db.Set<ApprovalTask>().SingleOrDefaultAsync(t => t.Kind == kind && t.DocumentId == documentId && t.Status == ApprovalTaskStatus.Open, ct)
        ?? throw new BusinessRuleException("This document has no open approval.");

    private void Record(ApprovalKind kind, Guid documentId, int level, ApprovalStepAction action, string? remarks, string? onBehalfOf = null, string? userName = null) =>
        db.Add(new ApprovalHistory
        {
            Kind = kind,
            DocumentId = documentId,
            Level = level,
            Action = action,
            UserId = userName is null ? context.UserId : null,
            UserName = userName ?? context.UserName,
            Remarks = remarks?.Trim(),
            OnBehalfOfName = onBehalfOf,
            At = clock.GetUtcNow(),
        });
}
