using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.People.Domain;
using Platform.Modules.People.Services;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.People.Endpoints;

public sealed record CostRateModel(DateOnly EffectiveFrom, decimal HourlyCost, decimal MonthlyCost);

public sealed record EmployeeDto(
    Guid Id, string Code, string Name, Guid CompanyId, string? Email, string? Phone, string? Department, string? Designation, Guid? ManagerId,
    string? ManagerName, Guid? UserId, Guid? CostCenterId, DateOnly? JoinedOn, DateOnly? LeftOn, CostMethod CostMethod, List<CostRateModel> CostRates,
    RecordStatus Status, uint RowVersion);

public sealed record EmployeeRequest(
    string Code, string Name, Guid CompanyId, string? Email, string? Phone, string? Department, string? Designation, Guid? ManagerId,
    Guid? UserId, Guid? CostCenterId, DateOnly? JoinedOn, DateOnly? LeftOn, CostMethod? CostMethod, List<CostRateModel>? CostRates,
    RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record AllocationRequest(Guid EmployeeId, Guid ProjectId, string? Role, decimal AllocationPercent, DateOnly FromDate, DateOnly? ToDate);

public sealed record AllocationDto(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid ProjectId, string ProjectCode, string ProjectName,
    string? Role, decimal AllocationPercent, DateOnly FromDate, DateOnly? ToDate);

public sealed record TimesheetLine(Guid ProjectId, DateOnly WorkDate, decimal Hours, string? Description);

public sealed record TimesheetRequest(Guid EmployeeId, List<TimesheetLine> Entries);

public sealed record TimesheetDto(Guid Id, Guid EmployeeId, string EmployeeName, Guid ProjectId, string ProjectCode, DateOnly WorkDate, decimal Hours, string? Description);

internal static class PeopleEndpoints
{
    private static readonly CrudImport<EmployeeRequest> EmployeeImport = new()
    {
        Columns =
        [
            new("Code", true, Example: "EMP-001"),
            new("Name", true, Example: "Anita Desai"),
            new("Company code", Hint: "Blank uses your only company.", Field: "companyId"),
            new("Email", Example: "anita@example.com"),
            new("Phone"),
            new("Department", Example: "Projects"),
            new("Designation", Example: "Site engineer"),
            new("Manager code", Hint: "Code of an existing employee.", Field: "managerId"),
            new("Cost center code", Field: "costCenterId"),
            new("Joined on", Hint: "yyyy-mm-dd or dd/mm/yyyy.", Example: "2025-06-01", Field: "joinedOn"),
            new("Left on", Field: "leftOn"),
            new("Cost method", Hint: "Timesheet or Allocation.", Example: "Timesheet"),
            new("Hourly cost", Example: "450", Field: "costRates"),
            new("Monthly cost", Example: "72000"),
            new("Rate from", Hint: "Effective date of the costs. Blank uses the joining date."),
            MasterImports.StatusColumn,
        ],
        Build = async row =>
        {
            var hourly = row.Decimal("Hourly cost");
            var monthly = row.Decimal("Monthly cost");
            var joined = row.Date("Joined on");
            List<CostRateModel>? rates = null;
            if (hourly is not null || monthly is not null)
            {
                var from = row.Date("Rate from") ?? joined;
                if (from is null) row.Fail("Rate from", "Give the date the costs apply from, or a joining date.");
                else rates = [new CostRateModel(from.Value, hourly ?? 0, monthly ?? 0)];
            }

            return new EmployeeRequest(row.Required("Code"), row.Required("Name"), await MasterImports.CompanyAsync(row), row.Text("Email"), row.Text("Phone"),
                row.Text("Department"), row.Text("Designation"), await row.RefAsync<Employee>("Manager code"), null,
                await row.RefAsync<CostCenter>("Cost center code"), joined, row.Date("Left on"), row.Enum<CostMethod>("Cost method"), rates,
                row.Enum<RecordStatus>("Status"), null);
        },
    };

    private const string View = Permissions.Employees.View, Manage = Permissions.Employees.Manage;

    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapCrud("/employees", "Employees", new CrudSpec<Employee, EmployeeDto, EmployeeRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Import = EmployeeImport,
            Project = e => new EmployeeDto(e.Id, e.Code, e.Name, e.CompanyId, e.Email, e.Phone, e.Department, e.Designation, e.ManagerId,
                e.Manager == null ? null : e.Manager.Name, e.UserId, e.CostCenterId, e.JoinedOn, e.LeftOn, e.CostMethod,
                e.CostRates.OrderBy(r => r.EffectiveFrom).Select(r => new CostRateModel(r.EffectiveFrom, r.HourlyCost, r.MonthlyCost)).ToList(),
                e.Status, e.RowVersion),
            Create = r => new Employee { Name = r.Name },
            Apply = (e, r) =>
            {
                e.Name = r.Name.Trim(); e.CompanyId = r.CompanyId; e.Email = r.Email?.Trim(); e.Phone = r.Phone?.Trim();
                e.Department = r.Department?.Trim(); e.Designation = r.Designation?.Trim(); e.ManagerId = r.ManagerId; e.UserId = r.UserId;
                e.CostCenterId = r.CostCenterId; e.JoinedOn = r.JoinedOn; e.LeftOn = r.LeftOn; e.CostMethod = r.CostMethod ?? e.CostMethod;
                e.Status = r.Status ?? e.Status;
            },
            Include = q => q.Include(e => e.CostRates),
            Filter = (q, http) =>
            {
                if (Guid.TryParse(http.Query["companyId"], out var companyId)) q = q.Where(e => e.CompanyId == companyId);
                if (http.Query["department"] is { Count: > 0 } d) q = q.Where(e => e.Department == d.ToString());
                return q;
            },
            Validate = async (r, id, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name, 150).MaxLength("email", r.Email, 254).MaxLength("department", r.Department, 100)
                    .MaxLength("designation", r.Designation, 100)
                    .Must(r.LeftOn is null || r.JoinedOn is null || r.LeftOn >= r.JoinedOn, "leftOn", "Must be after the joining date.")
                    .Must(r.ManagerId is null || r.ManagerId != id, "managerId", "An employee cannot manage themselves.");
                if (!await db.Set<Company>().AnyAsync(c => c.Id == r.CompanyId, ct)) v.Add("companyId", "Unknown company.");
                if (r.ManagerId is { } m && !await db.Set<Employee>().AnyAsync(e => e.Id == m, ct)) v.Add("managerId", "Unknown employee.");
                if (r.CostCenterId is { } cc && !await db.Set<CostCenter>().AnyAsync(c => c.Id == cc, ct)) v.Add("costCenterId", "Unknown cost center.");
                if (r.UserId is { } u && await db.Set<Employee>().AnyAsync(e => e.UserId == u && e.Id != id, ct)) v.Add("userId", "This user is linked to another employee.");
                var rates = r.CostRates ?? [];
                if (rates.Select(x => x.EffectiveFrom).Distinct().Count() != rates.Count) v.Add("costRates", "One rate per effective date.");
                if (rates.Any(x => x.HourlyCost < 0 || x.MonthlyCost < 0)) v.Add("costRates", "Rates cannot be negative.");
                return v;
            },
            AfterApply = (e, r, db, _) =>
            {
                db.RemoveRange(e.CostRates);
                e.CostRates.Clear();
                foreach (var rate in r.CostRates ?? [])
                {
                    var row = new EmployeeCostRate { EmployeeId = e.Id, EffectiveFrom = rate.EffectiveFrom, HourlyCost = rate.HourlyCost, MonthlyCost = rate.MonthlyCost };
                    e.CostRates.Add(row);
                    db.Add(row);
                }

                return Task.CompletedTask;
            },
            SearchOn = [e => e.Code, e => e.Name, e => e.Department, e => e.Email],
        });

        // The signed-in user's own employee record, for self-service screens.
        api.MapGet("/employees/me", async (PlatformDbContext db, ITenantContext context, CancellationToken ct) =>
            await db.Set<Employee>().AsNoTracking().Where(e => e.UserId == context.UserId)
                .Select(e => new { e.Id, e.Code, e.Name, e.CompanyId, e.Department }).SingleOrDefaultAsync(ct) is { } me
                ? Results.Ok(me) : Results.NoContent()).WithTags("Employees");

        MapAllocations(api);
        MapTimesheets(api);

        api.MapGet("/reports/project-employee-cost", async (DateOnly? from, DateOnly? to, Guid? projectId, EmployeeCostCalculator calculator,
            IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var start = from ?? new DateOnly(today.Year, today.Month, 1);
            var end = to ?? today;
            if (end < start) return Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["Must be on or after the start date."] });
            return Results.Ok(await calculator.CalculateAsync(start, end, projectId, await access.AllowedCompanyIdsAsync(ct), ct));
        }).WithTags("Reports").RequirePermission(View, Manage, Permissions.Reports.View);
    }

    private static void MapAllocations(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/project-allocations").WithTags("Employees");
        group.MapGet("/", async (Guid? projectId, Guid? employeeId, PlatformDbContext db, CancellationToken ct) =>
        {
            var q = db.Set<ProjectAllocation>().AsNoTracking();
            if (projectId is not null) q = q.Where(a => a.ProjectId == projectId);
            if (employeeId is not null) q = q.Where(a => a.EmployeeId == employeeId);
            return await q.OrderBy(a => a.Project!.Code).ThenBy(a => a.Employee!.Code)
                .Select(a => new AllocationDto(a.Id, a.EmployeeId, a.Employee!.Code, a.Employee.Name, a.ProjectId, a.Project!.Code, a.Project.Name,
                    a.Role, a.AllocationPercent, a.FromDate, a.ToDate))
                .ToListAsync(ct);
        }).RequirePermission(View, Manage, Permissions.Projects.View);

        async Task<IResult> Save(Guid? id, AllocationRequest r, PlatformDbContext db, CancellationToken ct)
        {
            var v = new Validator()
                .Must(r.AllocationPercent is > 0 and <= 100, "allocationPercent", "Must be between 0 and 100.")
                .Must(r.ToDate is null || r.ToDate >= r.FromDate, "toDate", "Must be on or after the start date.")
                .MaxLength("role", r.Role, 100);
            if (!await db.Set<Employee>().AnyAsync(e => e.Id == r.EmployeeId, ct)) v.Add("employeeId", "Unknown employee.");
            if (!await db.Set<Project>().AnyAsync(p => p.Id == r.ProjectId, ct)) v.Add("projectId", "Unknown project.");
            var overlapping = await db.Set<ProjectAllocation>()
                .Where(a => a.EmployeeId == r.EmployeeId && a.Id != id && a.FromDate <= (r.ToDate ?? DateOnly.MaxValue) && (a.ToDate == null || a.ToDate >= r.FromDate))
                .SumAsync(a => a.AllocationPercent, ct);
            if (overlapping + r.AllocationPercent > 100) v.Add("allocationPercent", $"The employee is already allocated {overlapping:0.##}% in this period.");
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);

            var allocation = id is null ? new ProjectAllocation() : await db.Set<ProjectAllocation>().SingleOrDefaultAsync(a => a.Id == id, ct);
            if (allocation is null) return Results.NotFound();
            if (id is null) db.Add(allocation);
            allocation.EmployeeId = r.EmployeeId;
            allocation.ProjectId = r.ProjectId;
            allocation.Role = r.Role?.Trim();
            allocation.AllocationPercent = r.AllocationPercent;
            allocation.FromDate = r.FromDate;
            allocation.ToDate = r.ToDate;
            await db.SaveChangesAsync(ct);
            return id is null ? Results.Created($"/api/v1/project-allocations/{allocation.Id}", allocation.Id) : Results.NoContent();
        }

        group.MapPost("/", (AllocationRequest r, PlatformDbContext db, CancellationToken ct) => Save(null, r, db, ct)).RequirePermission(Manage);
        group.MapPut("/{id:guid}", (Guid id, AllocationRequest r, PlatformDbContext db, CancellationToken ct) => Save(id, r, db, ct)).RequirePermission(Manage);
        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, CancellationToken ct) =>
        {
            var a = await db.Set<ProjectAllocation>().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (a is null) return Results.NotFound();
            db.Remove(a);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Manage);
    }

    /// <summary>Employees book their own hours; people with employees.manage can book for anyone.</summary>
    private static async Task<bool> CanBookAsync(Guid employeeId, PlatformDbContext db, IAccessControl access, ITenantContext context, CancellationToken ct) =>
        await access.HasPermissionAsync(Manage, ct) || await db.Set<Employee>().AnyAsync(e => e.Id == employeeId && e.UserId == context.UserId, ct);

    private static void MapTimesheets(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/timesheets").WithTags("Employees");
        group.MapGet("/", async (Guid? employeeId, Guid? projectId, DateOnly? from, DateOnly? to, PlatformDbContext db, IAccessControl access,
            ITenantContext context, CancellationToken ct) =>
        {
            var q = db.Set<TimesheetEntry>().AsNoTracking();
            if (!await access.HasPermissionAsync(View, ct) && !await access.HasPermissionAsync(Manage, ct))
                q = q.Where(t => t.Employee!.UserId == context.UserId);
            if (employeeId is not null) q = q.Where(t => t.EmployeeId == employeeId);
            if (projectId is not null) q = q.Where(t => t.ProjectId == projectId);
            if (from is not null) q = q.Where(t => t.WorkDate >= from);
            if (to is not null) q = q.Where(t => t.WorkDate <= to);
            return await q.OrderByDescending(t => t.WorkDate).Take(1000)
                .Select(t => new TimesheetDto(t.Id, t.EmployeeId, t.Employee!.Name, t.ProjectId, t.Project!.Code, t.WorkDate, t.Hours, t.Description))
                .ToListAsync(ct);
        });

        group.MapPost("/", async (TimesheetRequest r, PlatformDbContext db, IAccessControl access, ITenantContext context, CancellationToken ct) =>
        {
            if (!await CanBookAsync(r.EmployeeId, db, access, context, ct)) throw new PermissionDeniedException(Manage);
            var v = new Validator().Must(r.Entries.Count is > 0 and <= 100, "entries", "Add between 1 and 100 entries.");
            var projectIds = r.Entries.Select(e => e.ProjectId).Distinct().ToList();
            if (await db.Set<Project>().CountAsync(p => projectIds.Contains(p.Id), ct) != projectIds.Count) v.Add("entries", "Unknown project.");
            for (var i = 0; i < r.Entries.Count; i++)
            {
                v.Must(r.Entries[i].Hours is > 0 and <= 24, $"entries[{i}].hours", "Between 0 and 24 hours.").MaxLength($"entries[{i}].description", r.Entries[i].Description, 500);
            }

            var dates = r.Entries.Select(e => e.WorkDate).Distinct().ToList();
            var booked = await db.Set<TimesheetEntry>().Where(t => t.EmployeeId == r.EmployeeId && dates.Contains(t.WorkDate))
                .GroupBy(t => t.WorkDate).Select(g => new { g.Key, Hours = g.Sum(t => t.Hours) }).ToDictionaryAsync(x => x.Key, x => x.Hours, ct);
            foreach (var day in r.Entries.GroupBy(e => e.WorkDate))
            {
                if (booked.GetValueOrDefault(day.Key) + day.Sum(e => e.Hours) > 24) v.Add("entries", $"More than 24 hours on {day.Key:dd-MM-yyyy}.");
            }

            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            foreach (var e in r.Entries)
            {
                db.Add(new TimesheetEntry { EmployeeId = r.EmployeeId, ProjectId = e.ProjectId, WorkDate = e.WorkDate, Hours = e.Hours, Description = e.Description?.Trim() });
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, ITenantContext context, CancellationToken ct) =>
        {
            var t = await db.Set<TimesheetEntry>().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return Results.NotFound();
            if (!await CanBookAsync(t.EmployeeId, db, access, context, ct)) throw new PermissionDeniedException(Manage);
            db.Remove(t);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }
}
