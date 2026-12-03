using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Reports.Domain;

namespace Platform.Modules.Reports.Persistence;

internal sealed class ReportScheduleConfiguration : IEntityTypeConfiguration<ReportSchedule>
{
    public void Configure(EntityTypeBuilder<ReportSchedule> b)
    {
        b.ToTable("report_schedules", "reports");
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Report).HasMaxLength(50);
        b.Property(x => x.Format).HasMaxLength(10);
        b.Property(x => x.OwnerName).HasMaxLength(200);
        b.Property(x => x.LastError).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.IsActive, x.NextRunOn });
    }
}
