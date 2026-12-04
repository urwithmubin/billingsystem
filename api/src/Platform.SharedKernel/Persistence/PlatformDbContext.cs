using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Tenancy;

namespace Platform.SharedKernel.Persistence;

/// <summary>
/// One DbContext for the modular monolith. Each module contributes its entity configurations.
/// Tenant isolation is applied twice: an EF Core query filter here, and PostgreSQL row-level security
/// (see <see cref="TenantConnectionInterceptor"/>).
/// </summary>
public class PlatformDbContext(
    DbContextOptions<PlatformDbContext> options,
    ITenantContext tenant,
    ModuleCatalog modules,
    TimeProvider clock) : DbContext(options)
{
    private static readonly MethodInfo ApplyTenantFilterMethod =
        typeof(PlatformDbContext).GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>Read by the query filter on every query; EF Core evaluates it per context instance.</summary>
    public Guid? CurrentTenantId => tenant.TenantId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PlatformDbContext).Assembly);
        foreach (var assembly in modules.Assemblies)
        {
            modelBuilder.ApplyConfigurationsFromAssembly(assembly);
        }

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clr = entityType.ClrType;
            if (typeof(AuditableEntity).IsAssignableFrom(clr))
            {
                modelBuilder.Entity(clr).Property(nameof(AuditableEntity.RowVersion)).IsRowVersion();
            }

            if (typeof(ITenantOwned).IsAssignableFrom(clr) && entityType.BaseType is null)
            {
                ApplyTenantFilterMethod.MakeGenericMethod(clr).Invoke(this, [modelBuilder]);
                modelBuilder.Entity(clr).HasIndex(nameof(ITenantOwned.TenantId));
            }
        }
    }

    private void ApplyTenantFilter<T>(ModelBuilder modelBuilder) where T : class, ITenantOwned =>
        modelBuilder.Entity<T>().HasQueryFilter(e => e.TenantId == CurrentTenantId);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampChanges();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampChanges();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void StampChanges()
    {
        var now = clock.GetUtcNow();
        var tenantId = tenant.TenantId;
        var userId = tenant.UserId;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is ITenantOwned owned)
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        if (tenantId is null)
                        {
                            throw new TenantIsolationException("Cannot save tenant-owned data without a tenant context.");
                        }

                        if (owned.TenantId == Guid.Empty)
                        {
                            owned.TenantId = tenantId.Value;
                        }
                        else if (owned.TenantId != tenantId)
                        {
                            throw new TenantIsolationException("Cannot write data for another tenant.");
                        }

                        break;
                    case EntityState.Modified or EntityState.Deleted:
                        if (owned.TenantId != tenantId ||
                            (entry.State == EntityState.Modified && entry.Property(nameof(ITenantOwned.TenantId)).IsModified))
                        {
                            throw new TenantIsolationException("Cannot change data across tenants.");
                        }

                        break;
                }
            }

            if (entry.Entity is AuditEvent && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("Audit records are immutable.");
            }

            if (entry.Entity is AuditableEntity auditable)
            {
                if (entry.State == EntityState.Added)
                {
                    auditable.CreatedAt = now;
                    auditable.CreatedBy = userId;
                }
                else if (entry.State == EntityState.Modified)
                {
                    auditable.UpdatedAt = now;
                    auditable.UpdatedBy = userId;
                }
            }
        }

        if (tenantId is { } tid)
        {
            foreach (var auditEvent in AuditCapture.Collect(ChangeTracker, tid, userId, tenant.IpAddress, now))
            {
                Add(auditEvent);
            }
        }
    }
}

public sealed class TenantIsolationException(string message) : InvalidOperationException(message);
