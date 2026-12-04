using Platform.SharedKernel.Domain;

namespace Platform.SharedKernel.Auditing;

/// <summary>
/// One immutable audit record. Data changes are captured automatically on save; business actions
/// (submit, approve, post, cancel, export) are recorded explicitly through <see cref="IAuditLog"/>.
/// A database trigger rejects UPDATE and DELETE on this table.
/// </summary>
public sealed class AuditEvent : Entity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public required string EntityType { get; set; }
    public Guid EntityId { get; set; }
    public required string Action { get; set; }
    public Guid? UserId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? IpAddress { get; set; }

    /// <summary>JSON object of changed fields: { "field": { "old": ..., "new": ... } }.</summary>
    public string? Changes { get; set; }
    public string? Remarks { get; set; }
}

public static class AuditActions
{
    public const string Create = "CREATE";
    public const string Update = "UPDATE";
    public const string Delete = "DELETE";
    public const string Submit = "SUBMIT";
    public const string Approve = "APPROVE";
    public const string Reject = "REJECT";
    public const string Return = "RETURN";
    public const string Post = "POST";
    public const string Cancel = "CANCEL";
    public const string Pay = "PAY";
    public const string Settle = "SETTLE";
    public const string Export = "EXPORT";
}

/// <summary>Entities marked with this are not captured by automatic change auditing (e.g. tokens, logs).</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class NotAuditedAttribute : Attribute;

public interface IAuditLog
{
    /// <summary>Adds an audit event to the current unit of work; it is saved with the next SaveChanges.</summary>
    void Record(string entityType, Guid entityId, string action, string? remarks = null);
}
