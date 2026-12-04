using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.People.Domain;

/// <summary>How an employee's cost reaches projects (PRD section 21).</summary>
public enum CostMethod
{
    /// <summary>Hours booked on timesheets × hourly cost rate.</summary>
    Timesheet = 1,

    /// <summary>Monthly cost × allocation percentage for the days allocated.</summary>
    Allocation = 2,
}

/// <summary>
/// Operational employee record for costing and expense claims. Personal HR data (address, date of birth, bank,
/// salary components) is deliberately not stored here; only the cost rates needed for project costing.
/// </summary>
public sealed class Employee : MasterEntity
{
    public required string Name { get; set; }
    public Guid CompanyId { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Department { get; set; }
    public string? Designation { get; set; }
    public Guid? ManagerId { get; set; }
    public Employee? Manager { get; set; }

    /// <summary>Sign-in user, so employees can raise their own expenses, travel and advances.</summary>
    public Guid? UserId { get; set; }
    public Guid? CostCenterId { get; set; }
    public DateOnly? JoinedOn { get; set; }
    public DateOnly? LeftOn { get; set; }
    public CostMethod CostMethod { get; set; } = CostMethod.Timesheet;
    public List<EmployeeCostRate> CostRates { get; set; } = [];
}

/// <summary>Effective-dated cost rates, so past project costs keep the rate in force at the time.</summary>
public sealed class EmployeeCostRate : TenantEntity
{
    public Guid EmployeeId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal HourlyCost { get; set; }
    public decimal MonthlyCost { get; set; }
}

public sealed class ProjectAllocation : TenantEntity
{
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public string? Role { get; set; }
    public decimal AllocationPercent { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

public sealed class TimesheetEntry : TenantEntity
{
    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public DateOnly WorkDate { get; set; }
    public decimal Hours { get; set; }
    public string? Description { get; set; }
}
