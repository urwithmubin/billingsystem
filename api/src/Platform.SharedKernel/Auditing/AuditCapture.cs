using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Platform.SharedKernel.Domain;

namespace Platform.SharedKernel.Auditing;

/// <summary>Builds audit events from EF Core change tracking, including owned value objects such as addresses.</summary>
internal static class AuditCapture
{
    private static readonly HashSet<string> Ignored =
    [
        nameof(AuditableEntity.CreatedAt), nameof(AuditableEntity.CreatedBy), nameof(AuditableEntity.UpdatedAt),
        nameof(AuditableEntity.UpdatedBy), nameof(AuditableEntity.RowVersion), nameof(ITenantOwned.TenantId), nameof(Entity.Id),

        // Sign-in bookkeeping is recorded in auth.login_history instead.
        "LastLoginAt", "FailedLoginCount", "LockedUntil", "MfaLastStep",
    ];

    private static readonly HashSet<string> Secret = ["PasswordHash", "TokenHash", "MfaSecret", "MfaRecoveryCodes", "PasswordEncrypted", "AccessTokenEncrypted"];

    public static List<AuditEvent> Collect(ChangeTracker tracker, Guid tenantId, Guid? userId, string? ip, DateTimeOffset now)
    {
        var events = new Dictionary<(Type, Guid), (string Action, Dictionary<string, object?> Changes)>();

        foreach (var entry in tracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var (root, prefix) = ResolveRoot(entry);
            if (root is null || root.Entity is AuditEvent || root.Entity is not ITenantOwned ||
                root.Entity.GetType().GetCustomAttribute<NotAuditedAttribute>() is not null)
            {
                continue;
            }

            var id = (Guid)root.Property(nameof(Entity.Id)).CurrentValue!;
            var key = (root.Entity.GetType(), id);
            var action = root.State switch
            {
                EntityState.Added => AuditActions.Create,
                EntityState.Deleted => AuditActions.Delete,
                _ => AuditActions.Update,
            };

            if (!events.TryGetValue(key, out var item))
            {
                item = (action, new Dictionary<string, object?>());
                events[key] = item;
            }

            foreach (var property in entry.Properties)
            {
                var name = property.Metadata.Name;
                if (Ignored.Contains(name) || property.Metadata.IsShadowProperty() || property.Metadata.IsForeignKey() && prefix is not null)
                {
                    continue;
                }

                var field = prefix is null ? name : $"{prefix}.{name}";
                var secret = Secret.Contains(name);
                switch (entry.State)
                {
                    case EntityState.Added:
                        if (property.CurrentValue is not null)
                        {
                            item.Changes[field] = new { @new = secret ? "***" : property.CurrentValue };
                        }

                        break;
                    case EntityState.Modified when property.IsModified && !Equals(property.OriginalValue, property.CurrentValue):
                        item.Changes[field] = secret ? new { old = "***", @new = "***" } : new { old = property.OriginalValue, @new = property.CurrentValue };
                        break;
                    case EntityState.Deleted:
                        item.Changes[field] = new { old = secret ? "***" : property.OriginalValue };
                        break;
                }
            }
        }

        return events
            .Where(e => e.Value.Action != AuditActions.Update || e.Value.Changes.Count > 0)
            .Select(e => new AuditEvent
            {
                TenantId = tenantId,
                EntityType = e.Key.Item1.Name,
                EntityId = e.Key.Item2,
                Action = e.Value.Action,
                UserId = userId,
                OccurredAt = now,
                IpAddress = ip,
                Changes = JsonSerializer.Serialize(e.Value.Changes, JsonSerializerOptions.Web),
            })
            .ToList();
    }

    /// <summary>For an owned entry (e.g. Company.Address) returns the owning entity's entry and the navigation name.</summary>
    private static (EntityEntry? Root, string? Prefix) ResolveRoot(EntityEntry entry)
    {
        var ownership = entry.Metadata.FindOwnership();
        if (ownership is null)
        {
            return (entry, null);
        }

        var ownerType = ownership.PrincipalEntityType;
        var keyValues = ownership.Properties.Select(p => entry.Property(p.Name).CurrentValue).ToArray();
        var owner = entry.Context.ChangeTracker.Entries()
            .FirstOrDefault(e => e.Metadata == ownerType && ((IEntityType)e.Metadata).FindPrimaryKey()!.Properties
                .Select(p => e.Property(p.Name).CurrentValue).SequenceEqual(keyValues));
        return (owner, ownership.PrincipalToDependent?.Name);
    }
}
