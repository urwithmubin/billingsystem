namespace Platform.SharedKernel.Domain;

/// <summary>Base for every persisted entity. Internal ids are UUIDv7 and never shown as business numbers.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
}

/// <summary>Entity with who/when columns, filled in by <see cref="Persistence.PlatformDbContext"/>.</summary>
public abstract class AuditableEntity : Entity
{
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }

    /// <summary>Optimistic concurrency token, mapped to PostgreSQL's xmin system column.</summary>
    public uint RowVersion { get; set; }
}

/// <summary>Marks a row as owned by one tenant. Every such row is filtered by tenant in EF Core and in PostgreSQL row-level security.</summary>
public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

public abstract class TenantEntity : AuditableEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
}

public enum RecordStatus
{
    Active = 1,
    Inactive = 2,
}
