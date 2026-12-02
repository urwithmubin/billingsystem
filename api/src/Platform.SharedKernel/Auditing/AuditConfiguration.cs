using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Platform.SharedKernel.Auditing;

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> b)
    {
        b.ToTable("audit_events", "audit");
        b.Property(x => x.EntityType).HasMaxLength(100);
        b.Property(x => x.Action).HasMaxLength(20);
        b.Property(x => x.IpAddress).HasMaxLength(45);
        b.Property(x => x.Changes).HasColumnType("jsonb");
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.EntityType, x.EntityId });
        b.HasIndex(x => new { x.TenantId, x.OccurredAt });
    }
}

public static class AuditSql
{
    /// <summary>Makes audit rows append-only for every database role, including the table owner.</summary>
    public const string MakeImmutable = """
        CREATE OR REPLACE FUNCTION audit.reject_change() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'audit records are immutable';
        END $$;
        CREATE TRIGGER audit_events_immutable BEFORE UPDATE OR DELETE ON audit.audit_events
            FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
        """;
}
