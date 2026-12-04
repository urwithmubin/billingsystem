using Microsoft.EntityFrameworkCore;
using Platform.Modules.Workflow.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Workflow.Services;

/// <summary>What the inbox shows for a document waiting for approval.</summary>
public sealed record ApprovalSubject(string? DocumentNo, string Summary, decimal Amount, Guid? CompanyId);

/// <summary>
/// Multi-level approval (PRD section 28): submit → level 1 … level N → approved, with return for correction at
/// any level. Levels come from <see cref="ApprovalLevel"/> rows for the kind whose minimum amount the document
/// reaches; with none configured there is one level open to holders of the kind's approve permission.
/// The submitter cannot approve their own document unless they are a tenant admin.
/// </summary>
public sealed class ApprovalEngine(PlatformDbContext db, IAccessControl access, ITenantContext context, TimeProvider clock)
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
        return !await OpenNextAsync(kind, document, subject, level, ct);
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
        var configured = await db.Set<ApprovalLevel>().AsNoTracking().Where(l => l.Kind == kind).OrderBy(l => l.Level).ToListAsync(ct);
        var next = configured.Count == 0
            ? afterLevel == 0 ? new ApprovalLevel { Kind = kind, Level = 1, Name = "Approval" } : null
            : configured.FirstOrDefault(l => l.Level > afterLevel && subject.Amount >= l.MinAmount);

        if (next is null)
        {
            document.PendingApprovalLevel = null;
            return false;
        }

        document.PendingApprovalLevel = next.Level;
        db.Add(new ApprovalTask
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
        });
        return true;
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
