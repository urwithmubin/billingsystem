using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.SharedKernel.Auditing;

public sealed class AuditLog(PlatformDbContext db, ITenantContext context, TimeProvider clock) : IAuditLog
{
    public void Record(string entityType, Guid entityId, string action, string? remarks = null)
    {
        db.Add(new AuditEvent
        {
            TenantId = context.TenantId ?? throw new TenantIsolationException("No tenant context."),
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            UserId = context.UserId,
            OccurredAt = clock.GetUtcNow(),
            IpAddress = context.IpAddress,
            Remarks = remarks,
        });
    }
}
