using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Workflow.Domain;

/// <summary>Kinds of document that go through approval (PRD section 28).</summary>
public enum ApprovalKind
{
    Invoice = 1,
    Expense = 2,
    TravelRequest = 3,
    Advance = 4,
    Reimbursement = 5,
}

/// <summary>
/// One approval step for a kind of document. A level applies when the document amount is at least
/// <see cref="MinAmount"/>, so small invoices can need one approval and large ones two. Approvers are the given
/// user, holders of the given role, or (when neither is set) anyone with the kind's approve permission.
/// A rule may be narrowed to a department and/or a project (PRD: amount/project/department-based routing);
/// at each level the most specific matching rule wins, so a general rule acts as the fallback.
/// </summary>
public sealed class ApprovalLevel : TenantEntity
{
    public ApprovalKind Kind { get; set; }
    public int Level { get; set; }
    public required string Name { get; set; }
    public decimal MinAmount { get; set; }
    public Guid? RoleId { get; set; }
    public Guid? UserId { get; set; }

    /// <summary>Only documents of this department (case-insensitive), or any department when null.</summary>
    public string? Department { get; set; }

    /// <summary>Only documents of this project, or any project when null.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>
    /// Escalate when the document has waited this many hours at this level. The escalation user or role can then
    /// approve too, and is e-mailed; with neither set, the level's approvers get a reminder.
    /// </summary>
    public int? EscalateAfterHours { get; set; }
    public Guid? EscalateToUserId { get; set; }
    public Guid? EscalateToRoleId { get; set; }
}

public enum ApprovalStepAction
{
    Submitted = 1,
    Approved = 2,
    Returned = 3,
    Cancelled = 4,
    Rejected = 5,
    Escalated = 6,
}

/// <summary>Append-only history of who did what at which level.</summary>
[NotAudited]
public sealed class ApprovalHistory : TenantEntity
{
    public ApprovalKind Kind { get; set; }
    public Guid DocumentId { get; set; }
    public int Level { get; set; }
    public ApprovalStepAction Action { get; set; }
    public Guid? UserId { get; set; }
    public string? UserName { get; set; }
    public string? Remarks { get; set; }
    public DateTimeOffset At { get; set; }

    /// <summary>Set when a delegate acted for the approver, e.g. while they were on leave.</summary>
    public string? OnBehalfOfName { get; set; }
}

public enum ApprovalTaskStatus
{
    Open = 1,
    Done = 2,
}

/// <summary>An open approval for the inbox: one row per document waiting at a level.</summary>
[NotAudited]
public sealed class ApprovalTask : TenantEntity
{
    public ApprovalKind Kind { get; set; }
    public Guid DocumentId { get; set; }
    public string? DocumentNo { get; set; }
    public string Summary { get; set; } = "";
    public decimal Amount { get; set; }
    public Guid? CompanyId { get; set; }
    public int Level { get; set; }
    public string LevelName { get; set; } = "";
    public Guid? ApproverRoleId { get; set; }
    public Guid? ApproverUserId { get; set; }
    public Guid? SubmittedBy { get; set; }
    public string? SubmittedByName { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public ApprovalTaskStatus Status { get; set; } = ApprovalTaskStatus.Open;

    /// <summary>When the task escalates if still open (from the level's rule), or null for never.</summary>
    public DateTimeOffset? EscalateAt { get; set; }
    public DateTimeOffset? EscalatedAt { get; set; }
    public Guid? EscalateToUserId { get; set; }
    public Guid? EscalateToRoleId { get; set; }
}

/// <summary>
/// Hands one user's approvals to another for a date range (PRD section 28: delegation). While active the delegate
/// can act on anything the delegator could; history records "on behalf of". The delegate cannot approve their own
/// documents this way.
/// </summary>
public sealed class ApprovalDelegation : TenantEntity
{
    public Guid FromUserId { get; set; }
    public string FromUserName { get; set; } = "";
    public Guid ToUserId { get; set; }
    public string ToUserName { get; set; } = "";
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
}

/// <summary>Implemented by documents that use the approval engine.</summary>
public interface IApprovable
{
    Guid Id { get; }

    /// <summary>Level the document is waiting at, or null when it is not waiting for approval.</summary>
    int? PendingApprovalLevel { get; set; }
    Guid? SubmittedBy { get; set; }
}
