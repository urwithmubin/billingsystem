using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Services;
using Platform.Modules.Store.Domain;
using Platform.Modules.Store.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Store.Endpoints;

internal static class StoreEndpoints
{
    private const string View = Permissions.Store.View, Manage = Permissions.Store.Manage, Approve = Permissions.Store.ApproveAdjustment;

    public static void Map(IEndpointRouteBuilder api)
    {
        MapStores(api);
        MapDocuments(api);
        MapStock(api);
    }

    private static void MapStores(IEndpointRouteBuilder api)
    {
        api.MapCrud("/stores", "Store", new CrudSpec<Warehouse, StoreDto, StoreRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = w => new StoreDto(w.Id, w.Code, w.Name, w.CompanyId, w.Company!.Code, w.BranchId, w.Address, w.AllowNegativeStock,
                w.Locations.OrderBy(l => l.Code).Select(l => new LocationModel(l.Id, l.Code, l.Name)).ToList(), w.Status, w.RowVersion),
            Create = r => new Warehouse { Name = r.Name },
            Apply = (w, r) =>
            {
                w.Name = r.Name.Trim(); w.CompanyId = r.CompanyId; w.BranchId = r.BranchId; w.Address = r.Address?.Trim();
                w.AllowNegativeStock = r.AllowNegativeStock; w.Status = r.Status ?? w.Status;
            },
            Include = q => q.Include(w => w.Locations),
            Filter = (q, http) => Guid.TryParse(http.Query["companyId"], out var companyId) ? q.Where(w => w.CompanyId == companyId) : q,
            Validate = async (r, id, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name, 100).MaxLength("address", r.Address, 500);
                if (!await db.Set<Company>().AnyAsync(c => c.Id == r.CompanyId, ct)) v.Add("companyId", "Unknown company.");
                if (r.BranchId is { } branchId && !await db.Set<Branch>().AnyAsync(b => b.Id == branchId && b.CompanyId == r.CompanyId, ct))
                    v.Add("branchId", "Unknown branch for this company.");
                if (id is { } existing && await db.Set<StockDocument>().AnyAsync(d => d.WarehouseId == existing && d.CompanyId != r.CompanyId, ct))
                    v.Add("companyId", "This store already has transactions; its company cannot change.");
                var locations = r.Locations ?? [];
                for (var i = 0; i < locations.Count; i++) v.Code($"locations[{i}].code", locations[i].Code).Required($"locations[{i}].name", locations[i].Name, 100);
                if (locations.Select(l => l.Code?.Trim().ToUpperInvariant()).Distinct().Count() != locations.Count) v.Add("locations", "Location codes must be unique.");
                return v;
            },
            AfterApply = (w, r, db, _) =>
            {
                var wanted = r.Locations ?? [];
                foreach (var location in w.Locations.Where(l => wanted.All(x => x.Id != l.Id)).ToList())
                {
                    // Removing a location that stock or documents use fails with a 409 from the foreign key.
                    w.Locations.Remove(location);
                    db.Remove(location);
                }

                foreach (var model in wanted)
                {
                    var location = model.Id is { } lid ? w.Locations.SingleOrDefault(l => l.Id == lid) : null;
                    if (location is null)
                    {
                        location = new StoreLocation { WarehouseId = w.Id, Code = "", Name = "" };
                        w.Locations.Add(location);
                        db.Add(location);
                    }

                    location.Code = Codes.Normalize(model.Code);
                    location.Name = model.Name.Trim();
                }

                return Task.CompletedTask;
            },
            SearchOn = [w => w.Code, w => w.Name],
        });
    }

    // ---------- Stock documents ----------

    private static async Task<IQueryable<StockDocument>> Visible(PlatformDbContext db, IAccessControl access, CancellationToken ct)
    {
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        var q = db.Set<StockDocument>().AsQueryable();
        return allowed is null ? q : q.Where(d => allowed.Contains(d.CompanyId));
    }

    private static void MapDocuments(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/stock-documents").WithTags("Store");
        OpeningStockImport.Map(group);

        group.MapGet("/", async (
            [AsParameters] PageQuery page, StockDocumentType? type, StockDocumentStatus? status, Guid? warehouseId, Guid? projectId,
            DateOnly? from, DateOnly? to, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = (await Visible(db, access, ct)).AsNoTracking();
            if (type is not null) q = q.Where(d => d.DocumentType == type);
            if (status is not null) q = q.Where(d => d.Status == status);
            if (warehouseId is not null) q = q.Where(d => d.WarehouseId == warehouseId || d.ToWarehouseId == warehouseId);
            if (projectId is not null) q = q.Where(d => d.ProjectId == projectId);
            if (from is not null) q = q.Where(d => d.DocumentDate >= from);
            if (to is not null) q = q.Where(d => d.DocumentDate <= to);
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(d => EF.Functions.ILike(d.DocumentNo ?? "", term) || EF.Functions.ILike(d.ReferenceNo ?? "", term));
            }

            return await q.OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.Id)
                .Select(d => new StockDocumentSummaryDto(d.Id, d.DocumentType, d.DocumentNo, d.DocumentDate, d.WarehouseId, d.Warehouse!.Code,
                    d.ToWarehouse == null ? null : d.ToWarehouse.Code, d.Project == null ? null : d.Project.Code, d.Vendor == null ? null : d.Vendor.Code,
                    d.ReferenceNo, d.Status, d.Lines.Count, d.RowVersion))
                .ToPagedAsync(page, ct);
        }).RequirePermission(View, Manage);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            await Detail(await Visible(db, access, ct), db, id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequirePermission(View, Manage);

        group.MapPost("/", async (StockDocumentRequest r, PlatformDbContext db, StockDocumentService service, IAccessControl access, CancellationToken ct) =>
        {
            var document = new StockDocument();
            var v = await service.ApplyAsync(document, r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            db.Add(document);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/stock-documents/{document.Id}", await Detail(db.Set<StockDocument>(), db, document.Id, ct));
        }).RequirePermission(Manage);

        group.MapPut("/{id:guid}", async (Guid id, StockDocumentRequest r, PlatformDbContext db, StockDocumentService service, IAccessControl access, CancellationToken ct) =>
        {
            var document = await Load(db, access, id, ct);
            if (document is null) return Results.NotFound();
            Concurrency.Expect(db, document, r.RowVersion);
            var v = await service.ApplyAsync(document, r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await Detail(db.Set<StockDocument>(), db, id, ct));
        }).RequirePermission(Manage);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var document = await Load(db, access, id, ct);
            if (document is null) return Results.NotFound();
            if (document.Status != StockDocumentStatus.Draft || document.DocumentNo is not null)
                return Results.Problem(title: "Only unnumbered drafts can be deleted. Cancel the document instead.", statusCode: StatusCodes.Status422UnprocessableEntity);
            db.Remove(document);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Manage);

        MapAction(group, "submit", Manage, (s, d, _, ct) => s.SubmitAsync(d, ct));
        MapAction(group, "approve", Approve, (s, d, r, ct) => s.ApproveAsync(d, r.Remarks, ct));
        MapAction(group, "reject", Approve, (s, d, r, ct) => s.RejectAsync(d, r.Remarks, ct));
        MapAction(group, "post", Manage, (s, d, _, ct) => s.PostAsync(d, ct));
        MapAction(group, "cancel", Manage, (s, d, r, ct) => s.CancelAsync(d, r.Remarks, ct));
    }

    /// <summary>Workflow actions run in one transaction: the status change, number, ledger and audit commit together or not at all.</summary>
    private static void MapAction(RouteGroupBuilder group, string action, string permission,
        Func<StockDocumentService, StockDocument, DocumentActionRequest, CancellationToken, Task> run)
    {
        group.MapPost($"/{{id:guid}}/{action}", async (Guid id, DocumentActionRequest? r, PlatformDbContext db, StockDocumentService service, IAccessControl access, CancellationToken ct) =>
        {
            r ??= new DocumentActionRequest(null, null);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var document = await Load(db, access, id, ct);
            if (document is null) return Results.NotFound();
            Concurrency.Expect(db, document, r.RowVersion);
            await run(service, document, r, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(await Detail(db.Set<StockDocument>(), db, id, ct));
        }).RequirePermission(permission);
    }

    private static async Task<StockDocument?> Load(PlatformDbContext db, IAccessControl access, Guid id, CancellationToken ct) =>
        await (await Visible(db, access, ct)).Include(d => d.Lines).SingleOrDefaultAsync(d => d.Id == id, ct);

    private static async Task<StockDocumentDto?> Detail(IQueryable<StockDocument> source, PlatformDbContext db, Guid id, CancellationToken ct)
    {
        var dto = await source.AsNoTracking().Where(d => d.Id == id)
            .Select(d => new StockDocumentDto(d.Id, d.DocumentType, d.DocumentNo, d.DocumentDate, d.CompanyId, d.WarehouseId, d.Warehouse!.Code,
                d.ToWarehouseId, d.ProjectId, d.VendorId, d.ReferenceNo, d.Remarks, d.Status, d.CreatedAt, d.ApprovedAt, d.PostedAt,
                d.Lines.OrderBy(l => l.LineNo).Select(l => new StockLineDto(l.Id, l.LineNo, l.MaterialId, l.Material!.Code, l.Material.Name, l.BrandId,
                    l.UomId, l.Uom!.Code, l.Quantity, l.BaseQuantity, l.UnitCost, l.LocationId, l.ToLocationId, l.BatchNo, l.Remarks,
                    db.Set<Brand>().Where(b => b.Id == l.BrandId).Select(b => b.Name).FirstOrDefault(),
                    db.Set<StoreLocation>().Where(x => x.Id == l.LocationId).Select(x => x.Code).FirstOrDefault(),
                    db.Set<StoreLocation>().Where(x => x.Id == l.ToLocationId).Select(x => x.Code).FirstOrDefault())).ToList(),
                new List<MovementDto>(), d.RowVersion, new StoreAddressDto(d.Warehouse.Code, d.Warehouse.Name, d.Warehouse.Address),
                d.ToWarehouse == null ? null : new StoreAddressDto(d.ToWarehouse.Code, d.ToWarehouse.Name, d.ToWarehouse.Address),
                d.Project == null ? null : d.Project.Code, d.Project == null ? null : d.Project.Name, d.Project == null ? null : d.Project.CustomerId, null, null))
            .SingleOrDefaultAsync(ct);
        if (dto is null) return null;
        var movements = await Movements(db, db.Set<StockMovement>().AsNoTracking().Where(m => m.SourceDocumentId == id)).ToListAsync(ct);
        return dto with
        {
            Movements = movements,
            Vendor = await PartyDetails.VendorAsync(db, dto.VendorId, ct),
            ProjectCustomer = await PartyDetails.CustomerAsync(db, dto.ProjectCustomerId, ct),
        };
    }

    private static IQueryable<MovementDto> Movements(PlatformDbContext db, IQueryable<StockMovement> source) =>
        from m in source
        join mat in db.Set<Material>() on m.MaterialId equals mat.Id
        join w in db.Set<Warehouse>() on m.WarehouseId equals w.Id
        orderby m.MovementDate, m.CreatedAt, m.Id
        select new MovementDto(m.Id, m.MovementType, m.MovementDate, m.MaterialId, mat.Code, m.WarehouseId, w.Code, m.LocationId, m.BatchNo,
            m.Quantity, m.UnitCost, m.Value, m.BalanceAfter, m.ProjectId, m.SourceDocumentType, m.SourceDocumentId, m.SourceDocumentNo);

    // ---------- Stock enquiries and reports ----------

    private static async Task<IReadOnlySet<Guid>?> AllowedCompanies(IAccessControl access, CancellationToken ct) => await access.AllowedCompanyIdsAsync(ct);

    private static void MapStock(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("").WithTags("Store");

        group.MapGet("/stock-balances", async (
            [AsParameters] PageQuery page, Guid? warehouseId, Guid? materialId, bool? includeZero, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var allowed = await AllowedCompanies(access, ct);
            var q = db.Set<StockBalance>().AsNoTracking();
            if (allowed is not null) q = q.Where(b => allowed.Contains(b.Warehouse!.CompanyId));
            if (warehouseId is not null) q = q.Where(b => b.WarehouseId == warehouseId);
            if (materialId is not null) q = q.Where(b => b.MaterialId == materialId);
            if (includeZero != true) q = q.Where(b => b.Quantity != 0);
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(b => EF.Functions.ILike(b.Material!.Code, term) || EF.Functions.ILike(b.Material.Name, term) || EF.Functions.ILike(b.BatchNo ?? "", term));
            }

            return await q.OrderBy(b => b.Material!.Code).ThenBy(b => b.Warehouse!.Code).ThenBy(b => b.BatchNo)
                .Select(b => new StockBalanceDto(b.MaterialId, b.Material!.Code, b.Material.Name, b.Material.BaseUom!.Code, b.WarehouseId, b.Warehouse!.Code,
                    b.LocationId, b.BatchNo, b.Quantity, b.AverageCost, b.Value))
                .ToPagedAsync(page, ct);
        }).RequirePermission(View, Manage);

        group.MapGet("/stock-balances/low-stock", async (Guid? warehouseId, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var allowed = await AllowedCompanies(access, ct);
            var balances = db.Set<StockBalance>().AsNoTracking();
            if (allowed is not null) balances = balances.Where(b => allowed.Contains(b.Warehouse!.CompanyId));
            if (warehouseId is not null) balances = balances.Where(b => b.WarehouseId == warehouseId);

            return await db.Set<Material>().AsNoTracking()
                .Where(m => m.ReorderLevel != null && m.IsStockable && m.Status == SharedKernel.Domain.RecordStatus.Active)
                .Select(m => new { m, Quantity = balances.Where(b => b.MaterialId == m.Id).Sum(b => (decimal?)b.Quantity) ?? 0 })
                .Where(x => x.Quantity < x.m.ReorderLevel)
                .OrderBy(x => x.m.Code)
                .Select(x => new LowStockDto(x.m.Id, x.m.Code, x.m.Name, x.m.BaseUom!.Code, x.m.ReorderLevel!.Value, x.Quantity, x.m.ReorderLevel!.Value - x.Quantity))
                .ToListAsync(ct);
        }).RequirePermission(View, Manage);

        group.MapGet("/stock-movements", async (
            [AsParameters] PageQuery page, Guid? warehouseId, Guid? materialId, Guid? projectId, DateOnly? from, DateOnly? to,
            PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var allowed = await AllowedCompanies(access, ct);
            var q = db.Set<StockMovement>().AsNoTracking();
            if (allowed is not null) q = q.Where(m => db.Set<Warehouse>().Any(w => w.Id == m.WarehouseId && allowed.Contains(w.CompanyId)));
            if (warehouseId is not null) q = q.Where(m => m.WarehouseId == warehouseId);
            if (materialId is not null) q = q.Where(m => m.MaterialId == materialId);
            if (projectId is not null) q = q.Where(m => m.ProjectId == projectId);
            if (from is not null) q = q.Where(m => m.MovementDate >= from);
            if (to is not null) q = q.Where(m => m.MovementDate <= to);
            return await Movements(db, q).ToPagedAsync(page, ct);
        }).RequirePermission(View, Manage);

        group.MapGet("/reports/project-material-consumption", async (
            Guid? projectId, DateOnly? from, DateOnly? to, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var allowed = await AllowedCompanies(access, ct);
            var q = db.Set<StockMovement>().AsNoTracking().Where(m => m.ProjectId != null &&
                (m.MovementType == MovementType.Issue || m.MovementType == MovementType.ReturnFromProject ||
                 (m.MovementType == MovementType.Reversal && (m.SourceDocumentType == "ISS" || m.SourceDocumentType == "RTN"))));
            if (allowed is not null) q = q.Where(m => db.Set<Project>().Any(p => p.Id == m.ProjectId && allowed.Contains(p.CompanyId)));
            if (projectId is not null) q = q.Where(m => m.ProjectId == projectId);
            if (from is not null) q = q.Where(m => m.MovementDate >= from);
            if (to is not null) q = q.Where(m => m.MovementDate <= to);

            // Issues are negative movements; consumption is their opposite. Returns from project and reversals net it down.
            var rows = await q.GroupBy(m => new { ProjectId = m.ProjectId!.Value, m.MaterialId })
                .Select(g => new
                {
                    g.Key.ProjectId,
                    g.Key.MaterialId,
                    Issued = -g.Where(m => m.Quantity < 0).Sum(m => m.Quantity),
                    Returned = g.Where(m => m.Quantity > 0).Sum(m => m.Quantity),
                    Value = -g.Sum(m => m.Value),
                })
                .Join(db.Set<Project>(), x => x.ProjectId, p => p.Id, (x, p) => new { x, ProjectCode = p.Code })
                .Join(db.Set<Material>(), y => y.x.MaterialId, m => m.Id, (y, m) => new ProjectConsumptionDto(
                    y.x.ProjectId, y.ProjectCode, y.x.MaterialId, m.Code, m.Name, m.BaseUom!.Code, y.x.Issued, y.x.Returned, y.x.Issued - y.x.Returned, y.x.Value))
                .ToListAsync(ct);
            return rows.OrderBy(r => r.ProjectCode).ThenBy(r => r.MaterialCode).ToList();
        }).RequirePermission(View, Manage, Permissions.Reports.View);
    }
}
