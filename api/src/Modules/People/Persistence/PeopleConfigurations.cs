using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.People.Domain;

namespace Platform.Modules.People.Persistence;

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> b)
    {
        b.ToTable("employees", "people");
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.Email).HasMaxLength(254);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.Department).HasMaxLength(100);
        b.Property(x => x.Designation).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique().HasFilter("user_id IS NOT NULL");
        b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.CostRates).WithOne().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class EmployeeCostRateConfiguration : IEntityTypeConfiguration<EmployeeCostRate>
{
    public void Configure(EntityTypeBuilder<EmployeeCostRate> b)
    {
        b.ToTable("employee_cost_rates", "people");
        b.Property(x => x.HourlyCost).HasPrecision(18, 2);
        b.Property(x => x.MonthlyCost).HasPrecision(18, 2);
        b.HasIndex(x => new { x.EmployeeId, x.EffectiveFrom }).IsUnique();
    }
}

internal sealed class ProjectAllocationConfiguration : IEntityTypeConfiguration<ProjectAllocation>
{
    public void Configure(EntityTypeBuilder<ProjectAllocation> b)
    {
        b.ToTable("project_allocations", "people");
        b.Property(x => x.Role).HasMaxLength(100);
        b.Property(x => x.AllocationPercent).HasPrecision(5, 2);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.ProjectId });
    }
}

internal sealed class TimesheetEntryConfiguration : IEntityTypeConfiguration<TimesheetEntry>
{
    public void Configure(EntityTypeBuilder<TimesheetEntry> b)
    {
        b.ToTable("timesheet_entries", "people");
        b.Property(x => x.Hours).HasPrecision(5, 2);
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.ProjectId, x.WorkDate });
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.WorkDate });
    }
}
