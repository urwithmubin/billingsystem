using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Workflow.Domain;

namespace Platform.Modules.Workflow.Persistence;

internal sealed class ApprovalLevelConfiguration : IEntityTypeConfiguration<ApprovalLevel>
{
    public void Configure(EntityTypeBuilder<ApprovalLevel> b)
    {
        b.ToTable("approval_levels", "workflow");
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.MinAmount).HasPrecision(18, 2);
        b.Property(x => x.Department).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.Kind, x.Level });
    }
}

internal sealed class ApprovalHistoryConfiguration : IEntityTypeConfiguration<ApprovalHistory>
{
    public void Configure(EntityTypeBuilder<ApprovalHistory> b)
    {
        b.ToTable("approval_history", "workflow");
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.UserName).HasMaxLength(100);
        b.Property(x => x.OnBehalfOfName).HasMaxLength(100);
        b.HasIndex(x => new { x.Kind, x.DocumentId });
    }
}

internal sealed class ApprovalDelegationConfiguration : IEntityTypeConfiguration<ApprovalDelegation>
{
    public void Configure(EntityTypeBuilder<ApprovalDelegation> b)
    {
        b.ToTable("approval_delegations", "workflow");
        b.Property(x => x.FromUserName).HasMaxLength(200);
        b.Property(x => x.ToUserName).HasMaxLength(200);
        b.Property(x => x.Reason).HasMaxLength(300);
        b.HasIndex(x => new { x.TenantId, x.ToUserId, x.EndsOn });
        b.HasIndex(x => new { x.TenantId, x.FromUserId, x.EndsOn });
    }
}

internal sealed class ApprovalTaskConfiguration : IEntityTypeConfiguration<ApprovalTask>
{
    public void Configure(EntityTypeBuilder<ApprovalTask> b)
    {
        b.ToTable("approval_tasks", "workflow");
        b.Property(x => x.DocumentNo).HasMaxLength(50);
        b.Property(x => x.Summary).HasMaxLength(300);
        b.Property(x => x.LevelName).HasMaxLength(100);
        b.Property(x => x.SubmittedByName).HasMaxLength(100);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasIndex(x => new { x.TenantId, x.Status, x.Kind });
        b.HasIndex(x => new { x.Kind, x.DocumentId });
        b.HasIndex(x => new { x.Status, x.EscalateAt });
    }
}
