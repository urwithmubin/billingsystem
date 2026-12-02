using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Store.Domain;

public sealed class Warehouse : MasterEntity
{
    public required string Name { get; set; }
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public Guid? BranchId { get; set; }
    public string? Address { get; set; }

    /// <summary>When false, posting is refused if it would take available stock below zero.</summary>
    public bool AllowNegativeStock { get; set; }
    public List<StoreLocation> Locations { get; set; } = [];
}

/// <summary>Rack, bin or zone inside a store.</summary>
public sealed class StoreLocation : TenantEntity
{
    public Guid WarehouseId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
}

public enum StockDocumentType
{
    Opening = 1,
    Receipt = 2,
    Issue = 3,
    Transfer = 4,
    ReturnToVendor = 5,
    ReturnFromProject = 6,
    Adjustment = 7,
    Count = 8,
}

public enum StockDocumentStatus
{
    Draft = 1,

    /// <summary>Waiting for approval (adjustments and counts).</summary>
    Submitted = 2,
    Approved = 3,
    Posted = 4,
    Cancelled = 5,
}

/// <summary>Header of a store transaction. Lines become immutable stock movements when posted.</summary>
public sealed class StockDocument : TenantEntity
{
    public StockDocumentType DocumentType { get; set; }
    public string? DocumentNo { get; set; }
    public DateOnly DocumentDate { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public Guid? ToWarehouseId { get; set; }
    public Warehouse? ToWarehouse { get; set; }
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public Guid? VendorId { get; set; }
    public Vendor? Vendor { get; set; }
    public string? ReferenceNo { get; set; }
    public string? Remarks { get; set; }
    public StockDocumentStatus Status { get; set; } = StockDocumentStatus.Draft;
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public List<StockDocumentLine> Lines { get; set; } = [];
}

public sealed class StockDocumentLine : TenantEntity
{
    public Guid StockDocumentId { get; set; }
    public int LineNo { get; set; }
    public Guid MaterialId { get; set; }
    public Material? Material { get; set; }
    public Guid? BrandId { get; set; }
    public Guid UomId { get; set; }
    public Uom? Uom { get; set; }

    /// <summary>Quantity in <see cref="UomId"/>. For adjustments it is signed (+ adds stock, − removes it). For counts it is the counted quantity.</summary>
    public decimal Quantity { get; set; }

    /// <summary>Quantity converted to the material's base unit when the document is saved.</summary>
    public decimal BaseQuantity { get; set; }

    /// <summary>Cost per <see cref="UomId"/> unit; required for receipts and opening stock, optional for stock added by adjustment.</summary>
    public decimal? UnitCost { get; set; }
    public Guid? LocationId { get; set; }
    public Guid? ToLocationId { get; set; }
    public string? BatchNo { get; set; }
    public string? Remarks { get; set; }
}

public enum MovementType
{
    Opening = 1,
    Receipt = 2,
    Issue = 3,
    TransferOut = 4,
    TransferIn = 5,
    ReturnToVendor = 6,
    ReturnFromProject = 7,
    Adjustment = 8,
    Reversal = 9,
}

/// <summary>Immutable stock ledger row (PRD section 34.2). Quantity is signed and in the material's base unit.</summary>
[NotAudited]
public sealed class StockMovement : TenantEntity
{
    public MovementType MovementType { get; set; }
    public DateOnly MovementDate { get; set; }
    public Guid MaterialId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid? LocationId { get; set; }
    public string? BatchNo { get; set; }
    public Guid? BrandId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Value { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? VendorId { get; set; }
    public string SourceDocumentType { get; set; } = "STOCK";
    public Guid SourceDocumentId { get; set; }
    public string? SourceDocumentNo { get; set; }

    /// <summary>On-hand quantity in this store after the movement, for the running ledger.</summary>
    public decimal BalanceAfter { get; set; }
}

/// <summary>Current stock per material, store, location and batch, valued at moving weighted-average cost.</summary>
[NotAudited]
public sealed class StockBalance : TenantEntity
{
    public Guid MaterialId { get; set; }
    public Material? Material { get; set; }
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public Guid? LocationId { get; set; }
    public string? BatchNo { get; set; }
    public decimal Quantity { get; set; }
    public decimal AverageCost { get; set; }
    public decimal Value { get; set; }
}
