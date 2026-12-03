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
        if (!await CanApproveAsync(kind, task, document.SubmittedBy, ct))
        {
            throw new PermissionDeniedException(ApprovePermission(kind));
        }

        task.Status = ApprovalTaskStatus.Done;
        Record(kind, document.Id, level, ApprovalStepAction.Approved, remarks);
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
        if (!await CanApproveAsync(kind, task, null, ct))
        {
            throw new PermissionDeniedException(ApprovePermission(kind));
        }

        task.Status = ApprovalTaskStatus.Done;
        document.PendingApprovalLevel = null;
        Record(kind, document.Id, level, ApprovalStepAction.Returned, remarks);
        await NotifySubmitterAsync(kind, document, task, "returned for correction", remarks, ct);
    }

    /// <summary>Rejects the document outright; the caller moves it to its rejected status.</summary>
    public async Task RejectAsync(ApprovalKind kind, IApprovable document, string? remarks, CancellationToken ct)
    {
        var level = document.PendingApprovalLevel ?? throw new BusinessRuleException("This document is not waiting for approval.");
        if (string.IsNullOrWhiteSpace(remarks)) throw new BusinessRuleException("Give a reason for rejecting.", "remarks");
        var task = await OpenTaskAsync(kind, document.Id, ct);
        if (!await CanApproveAsync(kind, task, document.SubmittedBy, ct))
        {
            throw new PermissionDeniedException(ApprovePermission(kind));
        }

        task.Status = ApprovalTaskStatus.Done;
        document.PendingApprovalLevel = null;
        Record(kind, document.Id, level, ApprovalStepAction.Rejected, remarks);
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
    public async Task<bool> CanApproveAsync(ApprovalKind kind, ApprovalTask task, Guid? submittedBy, CancellationToken ct)
    {
        var admin = await access.IsTenantAdminAsync(ct);
        if (admin) return true;
        if (submittedBy is not null && submittedBy == context.UserId) return false;
        if (task.ApproverUserId is { } userId) return userId == context.UserId;
        if (task.ApproverRoleId is { } roleId) return (await access.RoleIdsAsync(ct)).Contains(roleId);
        return await access.HasPermissionAsync(ApprovePermission(kind), ct);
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
        var recipients = await directory.ApproversAsync(task.ApproverUserId, task.ApproverRoleId, ApprovePermission(kind), task.CompanyId, ct);
        foreach (var r in recipients.Where(r => r.UserId != document.SubmittedBy))
        {
            email.Enqueue(r.Email, $"Approval needed: {Title(task)}",
                $"Hello {r.Name},\n\n{task.SubmittedByName ?? "Someone"} submitted {Title(task)} for {task.Amount:N2}. " +
                $"It is waiting for your approval at level {task.Level} ({task.LevelName}).\n\nOpen it: {Link(kind, task.DocumentId)}\n",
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

    private void Record(ApprovalKind kind, Guid documentId, int level, ApprovalStepAction action, string? remarks) =>
        db.Add(new ApprovalHistory
        {
            Kind = kind,
            DocumentId = documentId,
            Level = level,
            Action = action,
            UserId = context.UserId,
            UserName = context.UserName,
            Remarks = remarks?.Trim(),
            At = clock.GetUtcNow(),
        });
}
