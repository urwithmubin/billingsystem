using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Services;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Services;
using Platform.Modules.Store.Domain;
using Platform.Modules.Store.Endpoints;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Store.Services;

/// <summary>
/// Store transactions (PRD section 14): drafts are edited freely; adjustments and counts go through
/// submit and approve; posting writes the ledger; cancelling a posted document writes reversing movements.
/// </summary>
public sealed class StockDocumentService(
    PlatformDbContext db,
    IAccessControl access,
    UomConverter uom,
    DocumentPeriods periods,
    INumberGenerator numbers,
    StockLedger ledger,
    IAuditLog audit,
    ITenantContext context,
    TimeProvider clock)
{
    public const string AuditEntity = "StockDocument";

    public static bool NeedsApproval(StockDocumentType type) => type is StockDocumentType.Adjustment or StockDocumentType.Count;

    public static string NumberingType(StockDocumentType type) => type switch
    {
        StockDocumentType.Receipt => DocumentTypes.StockReceipt,
        StockDocumentType.Issue => DocumentTypes.StockIssue,
        StockDocumentType.Transfer => DocumentTypes.StockTransfer,
        StockDocumentType.ReturnToVendor or StockDocumentType.ReturnFromProject => DocumentTypes.StockReturn,
        _ => DocumentTypes.StockAdjustment,
    };

    /// <summary>Validates the request and copies it onto <paramref name="document"/> (a new or draft document).</summary>
    public async Task<Validator> ApplyAsync(StockDocument document, StockDocumentRequest r, CancellationToken ct)
    {
        var v = new Validator()
            .MaxLength("referenceNo", r.ReferenceNo, 50)
            .MaxLength("remarks", r.Remarks, 1000)
            .Must(Enum.IsDefined(r.DocumentType), "documentType", "Unknown document type.");
        if (document.Status != StockDocumentStatus.Draft) v.Add("status", "Only draft documents can be edited.");

        var warehouse = await db.Set<Warehouse>().AsNoTracking().Include(w => w.Locations).SingleOrDefaultAsync(w => w.Id == r.WarehouseId, ct);
        if (warehouse is null || !await access.CanAccessCompanyAsync(warehouse.CompanyId, ct)) { v.Add("warehouseId", "Unknown store."); return v; }
        if (warehouse.Status != RecordStatus.Active) v.Add("warehouseId", "This store is inactive.");

        var toWarehouse = warehouse;
        if (r.DocumentType == StockDocumentType.Transfer)
        {
            toWarehouse = r.ToWarehouseId is null ? null
                : await db.Set<Warehouse>().AsNoTracking().Include(w => w.Locations).SingleOrDefaultAsync(w => w.Id == r.ToWarehouseId, ct);
            if (toWarehouse is null) v.Add("toWarehouseId", "Pick the store to transfer to.");
            else if (toWarehouse.CompanyId != warehouse.CompanyId) v.Add("toWarehouseId", "Transfers must stay within one company.");
            else if (toWarehouse.Status != RecordStatus.Active) v.Add("toWarehouseId", "This store is inactive.");
        }

        Project? project = null;
        if (r.ProjectId is { } projectId)
        {
            project = await db.Set<Project>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId, ct);
            if (project is null || project.CompanyId != warehouse.CompanyId) v.Add("projectId", "Unknown project for this company.");
            else if (project.Status != RecordStatus.Active || project.ProjectStatus is ProjectStatus.Completed or ProjectStatus.Cancelled)
                v.Add("projectId", "This project is not open.");
        }

        if (r.DocumentType is StockDocumentType.Issue or StockDocumentType.ReturnFromProject && r.ProjectId is null)
            v.Add("projectId", "Pick the project.");
        if (r.VendorId is { } vendorId && !await db.Set<Vendor>().AnyAsync(x => x.Id == vendorId, ct)) v.Add("vendorId", "Unknown vendor.");
        if (r.DocumentType == StockDocumentType.ReturnToVendor && r.VendorId is null) v.Add("vendorId", "Pick the vendor.");

        var lines = r.Lines ?? [];
        if (lines.Count == 0) v.Add("lines", "Add at least one line.");
        var materialIds = lines.Select(l => l.MaterialId).Distinct().ToList();
        var materials = await db.Set<Material>().AsNoTracking().Where(m => materialIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        var brandIds = lines.Where(l => l.BrandId != null).Select(l => l.BrandId!.Value).Distinct().ToList();
        var brandCount = await db.Set<Brand>().CountAsync(b => brandIds.Contains(b.Id), ct);
        if (brandCount != brandIds.Count) v.Add("lines", "Unknown brand.");

        var newLines = new List<StockDocumentLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var f = $"lines[{i}]";
            if (!materials.TryGetValue(l.MaterialId, out var material)) { v.Add($"{f}.materialId", "Unknown material."); continue; }
            if (material.Status != RecordStatus.Active) v.Add($"{f}.materialId", $"{material.Code} is inactive.");
            if (!material.IsStockable) v.Add($"{f}.materialId", $"{material.Code} is not a stock item.");
            if (r.DocumentType == StockDocumentType.Issue && !material.CanIssue) v.Add($"{f}.materialId", $"{material.Code} cannot be issued.");

            var quantityOk = r.DocumentType switch
            {
                StockDocumentType.Adjustment => l.Quantity != 0,
                StockDocumentType.Count => l.Quantity >= 0,
                _ => l.Quantity > 0,
            };
            if (!quantityOk) v.Add($"{f}.quantity", r.DocumentType == StockDocumentType.Adjustment ? "Cannot be zero." : "Must be greater than zero.");
            if (l.UnitCost is < 0) v.Add($"{f}.unitCost", "Cannot be negative.");
            if (r.DocumentType is StockDocumentType.Opening or StockDocumentType.Receipt && l.UnitCost is null) v.Add($"{f}.unitCost", "Enter the unit cost.");
            if (l.LocationId is { } loc && warehouse.Locations.All(x => x.Id != loc)) v.Add($"{f}.locationId", "This location is not in the store.");
            if (l.ToLocationId is { } toLoc && (toWarehouse is null || toWarehouse.Locations.All(x => x.Id != toLoc))) v.Add($"{f}.toLocationId", "This location is not in the destination store.");
            if (r.DocumentType == StockDocumentType.Transfer && toWarehouse?.Id == warehouse.Id && l.LocationId == l.ToLocationId)
                v.Add($"{f}.toLocationId", "Pick a different store or location to transfer to.");
            v.MaxLength($"{f}.batchNo", l.BatchNo, 50).MaxLength($"{f}.remarks", l.Remarks, 500);

            decimal baseQuantity = 0;
            try
            {
                baseQuantity = await uom.ToBaseAsync(l.MaterialId, l.UomId, l.Quantity, ct);
            }
            catch (UomConversionException e)
            {
                v.Add($"{f}.uomId", e.Message);
            }

            newLines.Add(new StockDocumentLine
            {
                StockDocumentId = document.Id,
                LineNo = i + 1,
                MaterialId = l.MaterialId,
                BrandId = l.BrandId,
                UomId = l.UomId,
                Quantity = l.Quantity,
                BaseQuantity = baseQuantity,
                UnitCost = l.UnitCost,
                LocationId = l.LocationId,
                ToLocationId = r.DocumentType == StockDocumentType.Transfer ? l.ToLocationId : null,
                BatchNo = string.IsNullOrWhiteSpace(l.BatchNo) ? null : l.BatchNo.Trim().ToUpperInvariant(),
                Remarks = l.Remarks?.Trim(),
            });
        }

        if (r.DocumentType == StockDocumentType.Count &&
            newLines.GroupBy(l => (l.MaterialId, l.LocationId, l.BatchNo)).Any(g => g.Count() > 1))
        {
            v.Add("lines", "Count each material, location and batch once.");
        }

        if (!v.IsValid) return v;
        await periods.EnsureOpenAsync(warehouse.CompanyId, r.DocumentDate, ct);

        document.DocumentType = r.DocumentType;
        document.DocumentDate = r.DocumentDate;
        document.CompanyId = warehouse.CompanyId;
        document.WarehouseId = warehouse.Id;
        document.ToWarehouseId = r.DocumentType == StockDocumentType.Transfer ? toWarehouse!.Id : null;
        document.ProjectId = r.ProjectId;
        document.VendorId = r.VendorId;
        document.ReferenceNo = r.ReferenceNo?.Trim();
        document.Remarks = r.Remarks?.Trim();

        db.RemoveRange(document.Lines);
        document.Lines.Clear();
        foreach (var line in newLines)
        {
            db.Add(line);
        }

        return v;
    }

    public async Task SubmitAsync(StockDocument document, CancellationToken ct)
    {
        Require(NeedsApproval(document.DocumentType), "Only adjustments and counts need approval; post this document directly.");
        Require(document.Status == StockDocumentStatus.Draft, "Only drafts can be submitted.");
        await AssignNumberAsync(document, ct);
        document.Status = StockDocumentStatus.Submitted;
        audit.Record(AuditEntity, document.Id, AuditActions.Submit);
    }

    public async Task ApproveAsync(StockDocument document, string? remarks, CancellationToken ct)
    {
        Require(document.Status == StockDocumentStatus.Submitted, "Only submitted documents can be approved.");
        await RequirePermissionAsync(Permissions.Store.ApproveAdjustment, ct);
        document.Status = StockDocumentStatus.Approved;
        document.ApprovedBy = context.UserId;
        document.ApprovedAt = clock.GetUtcNow();
        audit.Record(AuditEntity, document.Id, AuditActions.Approve, remarks);
    }

    public async Task RejectAsync(StockDocument document, string? remarks, CancellationToken ct)
    {
        Require(document.Status == StockDocumentStatus.Submitted, "Only submitted documents can be returned.");
        Require(!string.IsNullOrWhiteSpace(remarks), "Give a reason for returning the document.", "remarks");
        await RequirePermissionAsync(Permissions.Store.ApproveAdjustment, ct);
        document.Status = StockDocumentStatus.Draft;
        audit.Record(AuditEntity, document.Id, AuditActions.Return, remarks);
    }

    /// <summary>Writes the document's movements. The caller owns the transaction and saves.</summary>
    public async Task PostAsync(StockDocument document, CancellationToken ct)
    {
        var expected = NeedsApproval(document.DocumentType) ? StockDocumentStatus.Approved : StockDocumentStatus.Draft;
        Require(document.Status == expected,
            expected == StockDocumentStatus.Approved ? "This document must be approved before posting." : "Only drafts can be posted.");
        await periods.EnsureOpenAsync(document.CompanyId, document.DocumentDate, ct);
        await AssignNumberAsync(document, ct);

        var toWarehouseId = document.ToWarehouseId ?? document.WarehouseId;
        var keys = document.Lines.Select(l => From(document, l))
            .Concat(document.DocumentType == StockDocumentType.Transfer ? document.Lines.Select(l => new StockKey(l.MaterialId, toWarehouseId, l.ToLocationId, l.BatchNo)) : []);
        await ledger.LockAsync(keys, ct);

        var source = new MovementSource(NumberingType(document.DocumentType), document.Id, document.DocumentNo, document.DocumentDate, document.ProjectId, document.VendorId);
        foreach (var line in document.Lines.OrderBy(l => l.LineNo))
        {
            var key = From(document, line);
            var cost = BaseUnitCost(line);
            var qty = line.BaseQuantity;
            switch (document.DocumentType)
            {
                case StockDocumentType.Opening:
                    await ledger.MoveAsync(key, qty, cost, MovementType.Opening, source, line.BrandId, ct);
                    break;
                case StockDocumentType.Receipt:
                    await ledger.MoveAsync(key, qty, cost, MovementType.Receipt, source, line.BrandId, ct);
                    break;
                case StockDocumentType.Issue:
                    await ledger.MoveAsync(key, -qty, null, MovementType.Issue, source, line.BrandId, ct);
                    break;
                case StockDocumentType.ReturnToVendor:
                    await ledger.MoveAsync(key, -qty, null, MovementType.ReturnToVendor, source, line.BrandId, ct);
                    break;
                case StockDocumentType.ReturnFromProject:
                    await ledger.MoveAsync(key, qty, cost ?? (await ledger.BalanceAsync(key, ct)).AverageCost, MovementType.ReturnFromProject, source, line.BrandId, ct);
                    break;
                case StockDocumentType.Transfer:
                    var outgoing = await ledger.MoveAsync(key, -qty, null, MovementType.TransferOut, source, line.BrandId, ct);
                    await ledger.MoveAsync(new StockKey(line.MaterialId, toWarehouseId, line.ToLocationId, line.BatchNo), qty, outgoing.UnitCost, MovementType.TransferIn, source, line.BrandId, ct);
                    break;
                case StockDocumentType.Adjustment:
                    await ledger.MoveAsync(key, qty, qty > 0 ? cost ?? (await ledger.BalanceAsync(key, ct)).AverageCost : null, MovementType.Adjustment, source, line.BrandId, ct);
                    break;
                case StockDocumentType.Count:
                    var balance = await ledger.BalanceAsync(key, ct);
                    var variance = qty - balance.Quantity;
                    if (variance != 0)
                    {
                        await ledger.MoveAsync(key, variance, variance > 0 ? cost ?? balance.AverageCost : null, MovementType.Adjustment, source, line.BrandId, ct);
                    }

                    break;
            }
        }

        document.Status = StockDocumentStatus.Posted;
        document.PostedAt = clock.GetUtcNow();
        audit.Record(AuditEntity, document.Id, AuditActions.Post);
    }

    /// <summary>Cancels a document. A posted one is reversed with new movements dated today. The caller owns the transaction.</summary>
    public async Task CancelAsync(StockDocument document, string? reason, CancellationToken ct)
    {
        Require(document.Status != StockDocumentStatus.Cancelled, "This document is already cancelled.");
        Require(!string.IsNullOrWhiteSpace(reason), "Give a reason for cancelling.", "remarks");
        if (document.Status == StockDocumentStatus.Posted)
        {
            if (NeedsApproval(document.DocumentType)) await RequirePermissionAsync(Permissions.Store.ApproveAdjustment, ct);
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            await periods.EnsureOpenAsync(document.CompanyId, today, ct);

            var originals = await db.Set<StockMovement>().AsNoTracking()
                .Where(m => m.SourceDocumentId == document.Id && m.MovementType != MovementType.Reversal)
                .ToListAsync(ct);
            await ledger.LockAsync(originals.Select(Key), ct);
            var source = new MovementSource(NumberingType(document.DocumentType), document.Id, document.DocumentNo, today, document.ProjectId, document.VendorId);

            // Put stock back before taking it away, so reversing a transfer never trips the negative-stock check on the source.
            foreach (var m in originals.OrderBy(m => m.Quantity))
            {
                await ledger.MoveAsync(Key(m), -m.Quantity, m.UnitCost, MovementType.Reversal, source with { ProjectId = m.ProjectId }, m.BrandId, ct);
            }
        }

        document.Status = StockDocumentStatus.Cancelled;
        audit.Record(AuditEntity, document.Id, AuditActions.Cancel, reason!.Trim());
    }

    private static StockKey From(StockDocument d, StockDocumentLine l) => new(l.MaterialId, d.WarehouseId, l.LocationId, l.BatchNo);

    private static StockKey Key(StockMovement m) => new(m.MaterialId, m.WarehouseId, m.LocationId, m.BatchNo);

    /// <summary>The line's cost is per entered unit; the ledger stores cost per base unit.</summary>
    private static decimal? BaseUnitCost(StockDocumentLine l) =>
        l.UnitCost is not { } cost ? null
        : l.BaseQuantity == 0 || l.Quantity == l.BaseQuantity ? cost
        : Math.Round(cost * l.Quantity / l.BaseQuantity, 4, MidpointRounding.AwayFromZero);

    private async Task AssignNumberAsync(StockDocument document, CancellationToken ct)
    {
        if (document.DocumentNo is not null) return;
        var warehouse = await db.Set<Warehouse>().AsNoTracking().SingleAsync(w => w.Id == document.WarehouseId, ct);
        var numbering = await periods.ContextAsync(document.CompanyId, warehouse.BranchId, document.DocumentDate, ct: ct);
        document.DocumentNo = await numbers.NextAsync(NumberingType(document.DocumentType), numbering, ct);
    }

    private async Task RequirePermissionAsync(string permission, CancellationToken ct)
    {
        if (!await access.HasPermissionAsync(permission, ct))
        {
            throw new PermissionDeniedException(permission);
        }
    }

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
