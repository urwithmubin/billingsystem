using Platform.Modules.Masters.Services;
using Platform.Modules.Store.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;

namespace Platform.Modules.Store.Endpoints;

public sealed record LocationModel(Guid? Id, string Code, string Name);

public sealed record StoreDto(
    Guid Id, string Code, string Name, Guid CompanyId, string CompanyCode, Guid? BranchId, string? Address,
    bool AllowNegativeStock, List<LocationModel> Locations, RecordStatus Status, uint RowVersion);

public sealed record StoreRequest(
    string Code, string Name, Guid CompanyId, Guid? BranchId, string? Address, bool AllowNegativeStock,
    List<LocationModel>? Locations, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record StockLineRequest(
    Guid MaterialId, Guid UomId, decimal Quantity, decimal? UnitCost, Guid? BrandId,
    Guid? LocationId, Guid? ToLocationId, string? BatchNo, string? Remarks);

public sealed record StockDocumentRequest(
    StockDocumentType DocumentType, DateOnly DocumentDate, Guid WarehouseId, Guid? ToWarehouseId, Guid? ProjectId,
    Guid? VendorId, string? ReferenceNo, string? Remarks, List<StockLineRequest>? Lines, uint? RowVersion);

public sealed record DocumentActionRequest(string? Remarks, uint? RowVersion);

public sealed record StockDocumentSummaryDto(
    Guid Id, StockDocumentType DocumentType, string? DocumentNo, DateOnly DocumentDate, Guid WarehouseId, string WarehouseCode,
    string? ToWarehouseCode, string? ProjectCode, string? VendorCode, string? ReferenceNo, StockDocumentStatus Status, int LineCount, uint RowVersion);

public sealed record StockLineDto(
    Guid Id, int LineNo, Guid MaterialId, string MaterialCode, string MaterialName, Guid? BrandId, Guid UomId, string UomCode,
    decimal Quantity, decimal BaseQuantity, decimal? UnitCost, Guid? LocationId, Guid? ToLocationId, string? BatchNo, string? Remarks,
    string? BrandName, string? LocationCode, string? ToLocationCode);

public sealed record StoreAddressDto(string Code, string Name, string? Address);

public sealed record MovementDto(
    Guid Id, MovementType MovementType, DateOnly MovementDate, Guid MaterialId, string MaterialCode, Guid WarehouseId, string WarehouseCode,
    Guid? LocationId, string? BatchNo, decimal Quantity, decimal UnitCost, decimal Value, decimal BalanceAfter,
    Guid? ProjectId, string SourceDocumentType, Guid SourceDocumentId, string? SourceDocumentNo);

public sealed record StockDocumentDto(
    Guid Id, StockDocumentType DocumentType, string? DocumentNo, DateOnly DocumentDate, Guid CompanyId, Guid WarehouseId, string WarehouseCode,
    Guid? ToWarehouseId, Guid? ProjectId, Guid? VendorId, string? ReferenceNo, string? Remarks, StockDocumentStatus Status,
    DateTimeOffset CreatedAt, DateTimeOffset? ApprovedAt, DateTimeOffset? PostedAt, List<StockLineDto> Lines, List<MovementDto> Movements, uint RowVersion,
    StoreAddressDto Store, StoreAddressDto? ToStore, string? ProjectCode, string? ProjectName, Guid? ProjectCustomerId,
    PartyDto? Vendor = null, PartyDto? ProjectCustomer = null);

public sealed record StockBalanceDto(
    Guid MaterialId, string MaterialCode, string MaterialName, string BaseUomCode, Guid WarehouseId, string WarehouseCode,
    Guid? LocationId, string? BatchNo, decimal Quantity, decimal AverageCost, decimal Value);

public sealed record LowStockDto(
    Guid MaterialId, string MaterialCode, string MaterialName, string BaseUomCode, decimal ReorderLevel, decimal Quantity, decimal Shortfall);

public sealed record ProjectConsumptionDto(
    Guid ProjectId, string ProjectCode, Guid MaterialId, string MaterialCode, string MaterialName, string BaseUomCode,
    decimal IssuedQuantity, decimal ReturnedQuantity, decimal NetQuantity, decimal NetValue);
