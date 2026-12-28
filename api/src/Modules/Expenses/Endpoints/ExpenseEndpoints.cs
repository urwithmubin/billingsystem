using System.Linq.Expressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Expenses.Services;
using Platform.Modules.Masters.Services;
using Platform.Modules.People.Domain;
using Platform.Modules.Workflow.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Expenses.Endpoints;

internal static class ExpenseEndpoints
{
    private const string View = Permissions.Expenses.View, Manage = Permissions.Expenses.Manage, Approve = Permissions.Expenses.Approve, Pay = Permissions.Expenses.Pay;
    private static readonly string[] Readers = [View, Manage, Approve, Pay];

    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapCrud("/expense-categories", "Expenses", new CrudSpec<ExpenseCategory, ExpenseCategoryDto, ExpenseCategoryRequest>
        {
            // Everyone who raises expenses needs the list; master-data managers maintain it.
            ViewPermission = Manage,
            ManagePermission = Permissions.Masters.Manage,
            Project = c => new ExpenseCategoryDto(c.Id, c.Code, c.Name, c.TaxCategoryId, c.RequiresProject, c.Status, c.RowVersion),
            Create = r => new ExpenseCategory { Name = r.Name },
            Apply = (c, r) =>
            {
                c.Name = r.Name.Trim();
                c.TaxCategoryId = r.TaxCategoryId;
                c.RequiresProject = r.RequiresProject ?? false;
                c.Status = r.Status ?? c.Status;
            },
            Validate = async (r, _, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name, 150);
                if (r.TaxCategoryId is { } t && !await db.Set<Platform.Modules.Masters.Domain.TaxCategory>().AnyAsync(x => x.Id == t, ct)) v.Add("taxCategoryId", "Unknown tax category.");
                return v;
            },
            SearchOn = [c => c.Code, c => c.Name],
        });

        // Employees a user may raise documents for: everyone in finance, otherwise just themselves.
        api.MapGet("/claim-employees", async (Guid? companyId, PlatformDbContext db, ClaimService service, CancellationToken ct) =>
        {
            var q = db.Set<Employee>().AsNoTracking().Where(e => e.Status == RecordStatus.Active);
            if (!await service.SeesAllAsync(ct))
            {
                var me = await service.MyEmployeeIdAsync(ct);
                q = q.Where(e => e.Id == me);
            }

            if (companyId is not null) q = q.Where(e => e.CompanyId == companyId);
            return await q.OrderBy(e => e.Name).Select(e => new EmployeeOptionDto(e.Id, e.Code, e.Name, e.CompanyId)).ToListAsync(ct);
        }).WithTags("Expenses").RequirePermission(Readers);

        MapExpenses(api);
        MapTravel(api);
        MapAdvances(api);
        MapReimbursements(api);
    }

    private static Expression<Func<T, ClaimHeaderDto>> Header<T>() where T : ClaimDocument => d => new ClaimHeaderDto(
        d.Id, d.DocumentNo, d.DocumentDate, d.CompanyId, d.EmployeeId, d.Employee == null ? null : d.Employee.Code, d.Employee == null ? null : d.Employee.Name,
        d.ProjectId, d.Project == null ? null : d.Project.Code, d.Remarks, d.Status, d.PendingApprovalLevel, d.ApprovedAt, d.RejectReason, d.CancelReason,
        d.PaidOn, d.PaymentMode, d.PaymentReference, d.CreatedBy, d.RowVersion,
        d.Employee == null ? null : d.Employee.Department, d.Employee == null ? null : d.Employee.Designation);

    private static async Task<ClaimHeaderDto> HeaderOf<T>(PlatformDbContext db, Guid id, CancellationToken ct) where T : ClaimDocument =>
        await db.Set<T>().AsNoTracking().Where(d => d.Id == id).Select(Header<T>()).SingleAsync(ct);

    /// <summary>List with the filters every claim document shares.</summary>
    private static async Task<PagedResult<ClaimSummaryDto>> ListAsync<T>(
        ClaimService service, PageQuery page, ClaimFilter f, Expression<Func<T, ClaimSummaryDto>> project, Func<IQueryable<T>, IQueryable<T>>? filter,
        Func<IQueryable<T>, string, IQueryable<T>>? search, CancellationToken ct) where T : ClaimDocument
    {
        var q = (await service.VisibleAsync<T>(ct)).AsNoTracking();
        if (filter is not null) q = filter(q);
        if (f.Mine == true)
        {
            var me = await service.MyEmployeeIdAsync(ct);
            q = q.Where(d => d.EmployeeId == me);
        }

        if (f.EmployeeId is not null) q = q.Where(d => d.EmployeeId == f.EmployeeId);
        if (f.ProjectId is not null) q = q.Where(d => d.ProjectId == f.ProjectId);
        if (f.Status is not null) q = q.Where(d => d.Status == f.Status);
        if (f.From is not null) q = q.Where(d => d.DocumentDate >= f.From);
        if (f.To is not null) q = q.Where(d => d.DocumentDate <= f.To);
        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            var term = $"%{page.Search.Trim()}%";
            q = search?.Invoke(q, term) ?? q.Where(d => EF.Functions.ILike(d.DocumentNo ?? "", term) || EF.Functions.ILike(d.Employee!.Name, term));
        }

        return await q.OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.Id).Select(project).ToPagedAsync(page, ct);
    }

    internal sealed record ClaimFilter(Guid? EmployeeId, Guid? ProjectId, ClaimStatus? Status, DateOnly? From, DateOnly? To, bool? Mine);

    /// <summary>Maps the shared actions: submit, approve, return, reject, cancel, plus document-specific ones.</summary>
    private static void MapActions<T>(
        RouteGroupBuilder group, ApprovalKind kind, Func<IQueryable<T>, IQueryable<T>> include, Func<PlatformDbContext, Guid, CancellationToken, Task<object>> detail,
        Func<T, decimal> amount, Func<ClaimService, T, CancellationToken, Task> submit,
        params (string Name, string[] Permissions, Func<ClaimService, T, ClaimActionRequest, CancellationToken, Task> Run)[] extra) where T : ClaimDocument
    {
        void Action(string name, string[] permissions, Func<ClaimService, T, ClaimActionRequest, CancellationToken, Task> run) =>
            group.MapPost($"/{{id:guid}}/{name}", async (Guid id, ClaimActionRequest? r, PlatformDbContext db, ClaimService service, CancellationToken ct) =>
            {
                r ??= new ClaimActionRequest(null, null);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var doc = await include(await service.VisibleAsync<T>(ct)).SingleOrDefaultAsync(d => d.Id == id, ct);
                if (doc is null) return Results.NotFound();
                Concurrency.Expect(db, doc, r.RowVersion);
                await run(service, doc, r, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await detail(db, id, ct));
            }).RequirePermission(permissions);

        Action("submit", [Manage], (s, d, _, ct) => submit(s, d, ct));
        Action("approve", [Approve], (s, d, r, ct) => s.ApproveAsync(d, kind, amount(d), r.Remarks, ct));
        Action("return", [Approve], (s, d, r, ct) => s.ReturnAsync(d, kind, r.Remarks, ct));
        Action("reject", [Approve], (s, d, r, ct) => s.RejectAsync(d, kind, r.Remarks, ct));
        Action("cancel", [Manage, Approve, Pay], (s, d, r, ct) => s.CancelAsync(d, kind, r.Remarks, ct));
        foreach (var (name, permissions, run) in extra) Action(name, permissions, run);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, ClaimService service, CancellationToken ct) =>
        {
            var doc = await include(await service.VisibleAsync<T>(ct)).SingleOrDefaultAsync(d => d.Id == id, ct);
            if (doc is null) return Results.NotFound();
            if (doc.Status != ClaimStatus.Draft || doc.DocumentNo is not null)
            {
                throw new BusinessRuleException("Only unnumbered drafts can be deleted. Cancel it instead.");
            }

            db.Remove(doc);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Manage);
    }

    /// <summary>Create and update for documents edited as a whole.</summary>
    private static void MapEditing<T, TRequest>(
        RouteGroupBuilder group, string path, Func<T> create, Func<IQueryable<T>, IQueryable<T>> include,
        Func<ClaimService, T, TRequest, CancellationToken, Task<Validator>> apply, Func<TRequest, uint?> version,
        Func<PlatformDbContext, Guid, CancellationToken, Task<object>> detail) where T : ClaimDocument
    {
        group.MapPost("/", async (TRequest r, PlatformDbContext db, ClaimService service, CancellationToken ct) =>
        {
            var doc = create();
            var v = await apply(service, doc, r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            db.Add(doc);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1{path}/{doc.Id}", await detail(db, doc.Id, ct));
        }).RequirePermission(Manage);

        group.MapPut("/{id:guid}", async (Guid id, TRequest r, PlatformDbContext db, ClaimService service, CancellationToken ct) =>
        {
            var doc = await include(await service.VisibleAsync<T>(ct)).SingleOrDefaultAsync(d => d.Id == id, ct);
            if (doc is null) return Results.NotFound();
            Concurrency.Expect(db, doc, version(r));
            var v = await apply(service, doc, r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await detail(db, id, ct));
        }).RequirePermission(Manage);
    }

    private static void MapGet<T>(RouteGroupBuilder group, Func<PlatformDbContext, Guid, CancellationToken, Task<object>> detail) where T : ClaimDocument =>
        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, ClaimService service, CancellationToken ct) =>
            await (await service.VisibleAsync<T>(ct)).AnyAsync(d => d.Id == id, ct) ? Results.Ok(await detail(db, id, ct)) : Results.NotFound())
            .RequirePermission(Readers);

    // ---------- Expenses ----------

    private static async Task<object> ExpenseDetail(PlatformDbContext db, Guid id, CancellationToken ct)
    {
        var header = await HeaderOf<Expense>(db, id, ct);
        var dto = await db.Set<Expense>().AsNoTracking().Where(e => e.Id == id).Select(e => new ExpenseDto(
            header, e.PayeeType, e.VendorId, e.Vendor == null ? null : e.Vendor.LegalName, e.BillNo, e.CostCenterId, e.AdvanceId,
            db.Set<Advance>().Where(a => a.Id == e.AdvanceId).Select(a => a.DocumentNo).FirstOrDefault(),
            e.TaxableTotal, e.TaxTotal, e.GrossTotal, e.DeductionTotal, e.NetTotal,
            e.Lines.OrderBy(l => l.LineNo).Select(l => new ExpenseLineDto(l.LineNo, l.CategoryId, l.Category!.Name, l.Description, l.SpentOn, l.Amount,
                l.TaxCategoryId, l.TaxAmount, l.LineTotal)).ToList(),
            e.TaxLines.OrderBy(t => t.Kind).ThenBy(t => t.LineNo).ThenBy(t => t.Code)
                .Select(t => new ExpenseTaxLineDto(t.LineNo, t.Kind, t.TaxId, t.Code, t.Name, t.Rate, t.BaseAmount, t.Amount)).ToList(),
            null, null, e.PaidAmount, e.PayeeType == PayeeType.Vendor && e.Status != ClaimStatus.Cancelled ? e.NetTotal - e.PaidAmount : 0,
            e.Payments.OrderBy(p => p.PaidOn).ThenBy(p => p.CreatedAt).Select(p => new VendorPaymentDto(p.Id, p.PaymentNo, p.PaidOn, p.Amount, p.Mode, p.Reference)).ToList(), null))
            .SingleAsync(ct);
        var claim = await db.Set<Reimbursement>().AsNoTracking().Where(x => x.ExpenseId == id && x.Status != ClaimStatus.Cancelled && x.Status != ClaimStatus.Rejected)
            .Select(x => new { x.Id, x.DocumentNo }).FirstOrDefaultAsync(ct);
        return dto with { ReimbursementId = claim?.Id, ReimbursementNo = claim?.DocumentNo, Vendor = await PartyDetails.VendorAsync(db, dto.VendorId, ct) };
    }

    private static void MapExpenses(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/expenses").WithTags("Expenses");
        static IQueryable<Expense> Include(IQueryable<Expense> q) => q.Include(e => e.Lines).Include(e => e.TaxLines);

        group.MapGet("/", ([AsParameters] PageQuery page, Guid? employeeId, Guid? projectId, ClaimStatus? status, DateOnly? from, DateOnly? to,
            bool? mine, Guid? vendorId, PayeeType? payeeType, Guid? advanceId, ClaimService service, CancellationToken ct) =>
            ListAsync<Expense>(service, page, new ClaimFilter(employeeId, projectId, status, from, to, mine),
                e => new ClaimSummaryDto(e.Id, e.DocumentNo, e.DocumentDate, e.EmployeeId, e.Employee == null ? null : e.Employee.Name,
                    e.Vendor != null ? e.Vendor.LegalName : e.Employee == null ? null : e.Employee.Name, e.Project == null ? null : e.Project.Code,
                    e.Lines.OrderBy(l => l.LineNo).Select(l => l.Description).FirstOrDefault() ?? "", e.NetTotal, e.Status, e.RowVersion),
                q =>
                {
                    if (vendorId is not null) q = q.Where(e => e.VendorId == vendorId);
                    if (payeeType is not null) q = q.Where(e => e.PayeeType == payeeType);
                    if (advanceId is not null) q = q.Where(e => e.AdvanceId == advanceId);
                    return q;
                },
                (q, term) => q.Where(e => EF.Functions.ILike(e.DocumentNo ?? "", term) || EF.Functions.ILike(e.BillNo ?? "", term)
                    || EF.Functions.ILike(e.Employee!.Name, term) || EF.Functions.ILike(e.Vendor!.LegalName, term)), ct))
            .RequirePermission(Readers);

        MapGet<Expense>(group, ExpenseDetail);
        MapEditing<Expense, ExpenseRequest>(group, "/expenses", () => new Expense(), Include, (s, e, r, ct) => s.ApplyExpenseAsync(e, r, ct), r => r.RowVersion, ExpenseDetail);
        MapActions<Expense>(group, ApprovalKind.Expense, Include, ExpenseDetail, e => e.NetTotal, (s, e, ct) => s.SubmitExpenseAsync(e, ct),
            ("pay", [Pay], (s, e, r, ct) => s.PayExpenseAsync(e, r, ct)));
    }

    // ---------- Travel requests ----------

    private static async Task<object> TravelDetail(PlatformDbContext db, Guid id, CancellationToken ct)
    {
        var header = await HeaderOf<TravelRequest>(db, id, ct);
        return await db.Set<TravelRequest>().AsNoTracking().Where(t => t.Id == id).Select(t => new TravelRequestDto(
            header, t.Purpose, t.FromLocation, t.ToLocation, t.DepartOn, t.ReturnOn, t.EstimatedCost,
            db.Set<Advance>().Where(a => a.TravelRequestId == t.Id && a.Status != ClaimStatus.Cancelled && a.Status != ClaimStatus.Rejected).Sum(a => a.Amount)))
            .SingleAsync(ct);
    }

    private static void MapTravel(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/travel-requests").WithTags("Expenses");
        static IQueryable<TravelRequest> Include(IQueryable<TravelRequest> q) => q;

        group.MapGet("/", ([AsParameters] PageQuery page, Guid? employeeId, Guid? projectId, ClaimStatus? status, DateOnly? from, DateOnly? to, bool? mine,
            ClaimService service, CancellationToken ct) =>
            ListAsync<TravelRequest>(service, page, new ClaimFilter(employeeId, projectId, status, from, to, mine),
                t => new ClaimSummaryDto(t.Id, t.DocumentNo, t.DocumentDate, t.EmployeeId, t.Employee!.Name, t.Employee.Name, t.Project == null ? null : t.Project.Code,
                    t.FromLocation + " → " + t.ToLocation, t.EstimatedCost, t.Status, t.RowVersion), null, null, ct))
            .RequirePermission(Readers);

        MapGet<TravelRequest>(group, TravelDetail);
        MapEditing<TravelRequest, TravelRequestRequest>(group, "/travel-requests", () => new TravelRequest { Purpose = "", FromLocation = "", ToLocation = "" },
            Include, (s, t, r, ct) => s.ApplyTravelAsync(t, r, ct), r => r.RowVersion, TravelDetail);
        MapActions<TravelRequest>(group, ApprovalKind.TravelRequest, Include, TravelDetail, t => t.EstimatedCost, (s, t, ct) => s.SubmitTravelAsync(t, ct),
            ("complete", [Manage, Approve], (s, t, _, ct) => s.CompleteTravelAsync(t, ct)));
    }

    // ---------- Advances ----------

    private static async Task<object> AdvanceDetail(PlatformDbContext db, Guid id, CancellationToken ct)
    {
        var header = await HeaderOf<Advance>(db, id, ct);
        var dto = await db.Set<Advance>().AsNoTracking().Where(a => a.Id == id).Select(a => new AdvanceDto(
            header, a.Purpose, a.Amount, a.TravelRequestId, a.TravelRequest == null ? null : a.TravelRequest.DocumentNo, a.RequiredBy, a.SettledExpenses,
            a.RefundAmount, a.RefundReference, a.AdditionalAmount, a.SettledOn,
            db.Set<Expense>().Where(e => e.AdvanceId == a.Id && e.Status != ClaimStatus.Cancelled).OrderBy(e => e.DocumentDate)
                .Select(e => new AdvanceExpenseDto(e.Id, e.DocumentNo, e.DocumentDate, e.NetTotal, e.Status,
                    a.Settlements.Where(s => s.ExpenseId == e.Id).Select(s => (decimal?)s.AdjustedAmount).FirstOrDefault())).ToList(),
            null, null)).SingleAsync(ct);
        var claim = await db.Set<Reimbursement>().AsNoTracking().Where(x => x.AdvanceId == id && x.Status != ClaimStatus.Cancelled)
            .Select(x => new { x.Id, x.DocumentNo }).FirstOrDefaultAsync(ct);
        return dto with { ReimbursementId = claim?.Id, ReimbursementNo = claim?.DocumentNo };
    }

    private static void MapAdvances(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/advances").WithTags("Expenses");
        static IQueryable<Advance> Include(IQueryable<Advance> q) => q.Include(a => a.Settlements);

        group.MapGet("/", ([AsParameters] PageQuery page, Guid? employeeId, Guid? projectId, ClaimStatus? status, DateOnly? from, DateOnly? to, bool? mine,
            ClaimService service, CancellationToken ct) =>
            ListAsync<Advance>(service, page, new ClaimFilter(employeeId, projectId, status, from, to, mine),
                a => new ClaimSummaryDto(a.Id, a.DocumentNo, a.DocumentDate, a.EmployeeId, a.Employee!.Name, a.Employee.Name, a.Project == null ? null : a.Project.Code,
                    a.Purpose, a.Amount, a.Status, a.RowVersion), null, null, ct))
            .RequirePermission(Readers);

        MapGet<Advance>(group, AdvanceDetail);
        MapEditing<Advance, AdvanceRequest>(group, "/advances", () => new Advance { Purpose = "" }, Include, (s, a, r, ct) => s.ApplyAdvanceAsync(a, r, ct),
            r => r.RowVersion, AdvanceDetail);
        MapActions<Advance>(group, ApprovalKind.Advance, Include, AdvanceDetail, a => a.Amount, (s, a, ct) => s.SubmitAdvanceAsync(a, ct),
            ("pay", [Pay], (s, a, r, ct) => s.PayAdvanceAsync(a, r, ct)),
            ("settle", [Pay], (s, a, r, ct) => s.SettleAdvanceAsync(a, r, ct)));
    }

    // ---------- Reimbursements ----------

    private static async Task<object> ReimbursementDetail(PlatformDbContext db, Guid id, CancellationToken ct)
    {
        var header = await HeaderOf<Reimbursement>(db, id, ct);
        return await db.Set<Reimbursement>().AsNoTracking().Where(x => x.Id == id).Select(x => new ReimbursementDto(
            header, x.ExpenseId, x.Expense == null ? null : x.Expense.DocumentNo, x.AdvanceId, x.Advance == null ? null : x.Advance.DocumentNo, x.Amount))
            .SingleAsync(ct);
    }

    private static void MapReimbursements(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/reimbursements").WithTags("Expenses");
        static IQueryable<Reimbursement> Include(IQueryable<Reimbursement> q) => q;

        group.MapGet("/", ([AsParameters] PageQuery page, Guid? employeeId, Guid? projectId, ClaimStatus? status, DateOnly? from, DateOnly? to, bool? mine,
            ClaimService service, CancellationToken ct) =>
            ListAsync<Reimbursement>(service, page, new ClaimFilter(employeeId, projectId, status, from, to, mine),
                x => new ClaimSummaryDto(x.Id, x.DocumentNo, x.DocumentDate, x.EmployeeId, x.Employee!.Name, x.Employee.Name, x.Project == null ? null : x.Project.Code,
                    x.Expense != null ? "Expense " + x.Expense.DocumentNo : x.Advance != null ? "Beyond advance " + x.Advance.DocumentNo : "Claim",
                    x.Amount, x.Status, x.RowVersion), null, null, ct))
            .RequirePermission(Readers);

        MapGet<Reimbursement>(group, ReimbursementDetail);
        group.MapPost("/", async (ReimbursementRequest r, PlatformDbContext db, ClaimService service, CancellationToken ct) =>
        {
            var claim = await service.CreateReimbursementAsync(r, ct);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/reimbursements/{claim.Id}", await ReimbursementDetail(db, claim.Id, ct));
        }).RequirePermission(Manage);

        MapActions<Reimbursement>(group, ApprovalKind.Reimbursement, Include, ReimbursementDetail, x => x.Amount, (s, x, ct) => s.SubmitReimbursementAsync(x, ct),
            ("pay", [Pay], (s, x, r, ct) => s.PayReimbursementAsync(x, r, ct)));
    }
}
