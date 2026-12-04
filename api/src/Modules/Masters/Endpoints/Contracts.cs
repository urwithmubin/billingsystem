using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;

namespace Platform.Modules.Masters.Endpoints;

public sealed record AddressModel(string? Line1, string? Line2, string? City, string? State, string? PostalCode, string? Country);

public sealed record UomDto(Guid Id, string Code, string Name, short DecimalPlaces, RecordStatus Status, uint RowVersion);
public sealed record UomRequest(string Code, string Name, short DecimalPlaces, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record ConversionDto(Guid Id, Guid? MaterialId, Guid FromUomId, string FromUomCode, Guid ToUomId, string ToUomCode, decimal Factor);
public sealed record ConversionRequest(Guid? MaterialId, Guid FromUomId, Guid ToUomId, decimal Factor);

public sealed record TaxAdditionDto(Guid Id, string Code, string Name, decimal Rate, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    TaxApplicability AppliesTo, int Sequence, bool OnPreviousTaxes, RecordStatus Status, uint RowVersion);
public sealed record TaxAdditionRequest(string Code, string Name, decimal Rate, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    TaxApplicability? AppliesTo, int? Sequence, bool OnPreviousTaxes, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record TaxDeductionDto(Guid Id, string Code, string Name, decimal Rate, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    TaxApplicability AppliesTo, string? Section, int Sequence, RecordStatus Status, uint RowVersion);
public sealed record TaxDeductionRequest(string Code, string Name, decimal Rate, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    TaxApplicability? AppliesTo, string? Section, int? Sequence, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record TaxComponentModel(Guid TaxAdditionId, SupplyType SupplyType, string? TaxCode = null, decimal? Rate = null);
public sealed record TaxCategoryDto(Guid Id, string Code, string Name, IReadOnlyList<TaxComponentModel> Components, RecordStatus Status, uint RowVersion);
public sealed record TaxCategoryRequest(string Code, string Name, IReadOnlyList<TaxComponentModel>? Components, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record CustomerDto(Guid Id, string Code, string LegalName, string? TradeName, string? Category, string? TaxRegistrationNo, string? Pan,
    AddressModel BillingAddress, AddressModel ShippingAddress, string? ContactName, string? Email, string? Phone, int PaymentTermsDays,
    decimal? CreditLimit, Guid? CurrencyId, Guid? DefaultTaxDeductionId, RecordStatus Status, uint RowVersion, bool RequiresPurchaseOrder = false);
public sealed record CustomerRequest(string Code, string LegalName, string? TradeName, string? Category, string? TaxRegistrationNo, string? Pan,
    AddressModel? BillingAddress, AddressModel? ShippingAddress, string? ContactName, string? Email, string? Phone, int? PaymentTermsDays,
    decimal? CreditLimit, Guid? CurrencyId, Guid? DefaultTaxDeductionId, RecordStatus? Status, uint? RowVersion, bool? RequiresPurchaseOrder = null) : IVersionedRequest;

public sealed record VendorDocumentModel(string DocumentType, string? DocumentNo, DateOnly? ExpiryDate);
public sealed record VendorDto(Guid Id, string Code, string LegalName, string? TradeName, VendorType VendorType, string? TaxRegistrationNo, string? Pan,
    AddressModel Address, string? ContactName, string? Email, string? Phone, int PaymentTermsDays, string? BankAccountName, string? BankAccountNo,
    string? BankIfsc, string? BankName, Guid? DefaultTaxDeductionId, IReadOnlyList<VendorDocumentModel> Documents, RecordStatus Status, uint RowVersion);
public sealed record VendorRequest(string Code, string LegalName, string? TradeName, VendorType? VendorType, string? TaxRegistrationNo, string? Pan,
    AddressModel? Address, string? ContactName, string? Email, string? Phone, int? PaymentTermsDays, string? BankAccountName, string? BankAccountNo,
    string? BankIfsc, string? BankName, Guid? DefaultTaxDeductionId, IReadOnlyList<VendorDocumentModel>? Documents, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record NamedDto(Guid Id, string Code, string Name, Guid? ParentId, string? ParentName, RecordStatus Status, uint RowVersion);
public sealed record NamedRequest(string Code, string Name, Guid? ParentId, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record BrandDto(Guid Id, string Code, string Name, string? Manufacturer, string? Country, RecordStatus Status, uint RowVersion);
public sealed record BrandRequest(string Code, string Name, string? Manufacturer, string? Country, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record MaterialBrandModel(Guid BrandId, bool IsPreferred, string? BrandName = null);
public sealed record MaterialDto(Guid Id, string Code, string Name, string? Description, Guid MaterialTypeId, string MaterialTypeName,
    Guid MaterialSubtypeId, string MaterialSubtypeName, Guid BaseUomId, string BaseUomCode, string? HsnCode, Guid? TaxCategoryId, string? TaxCategoryName,
    bool IsStockable, bool CanPurchase, bool CanSell, bool CanIssue, decimal? ReorderLevel, decimal? StandardRate,
    IReadOnlyList<MaterialBrandModel> Brands, RecordStatus Status, uint RowVersion);
public sealed record MaterialRequest(string Code, string Name, string? Description, Guid MaterialSubtypeId, Guid BaseUomId, string? HsnCode,
    Guid? TaxCategoryId, bool? IsStockable, bool? CanPurchase, bool? CanSell, bool? CanIssue, decimal? ReorderLevel, decimal? StandardRate,
    IReadOnlyList<MaterialBrandModel>? Brands, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record ServiceDto(Guid Id, string Code, string Name, string? Description, Guid ServiceCategoryId, string ServiceCategoryName,
    Guid ServiceSubcategoryId, string ServiceSubcategoryName, string? SacCode, Guid? DefaultUomId, string? DefaultUomCode, decimal? StandardRate,
    Guid? TaxCategoryId, string? TaxCategoryName, RecordStatus Status, uint RowVersion);
public sealed record ServiceRequest(string Code, string Name, string? Description, Guid ServiceSubcategoryId, string? SacCode, Guid? DefaultUomId,
    decimal? StandardRate, Guid? TaxCategoryId, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record CostCenterDto(Guid Id, string Code, string Name, string? Department, RecordStatus Status, uint RowVersion);
public sealed record CostCenterRequest(string Code, string Name, string? Department, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;

public sealed record ProjectDto(Guid Id, string Code, string Name, Guid CompanyId, string CompanyCode, Guid? CustomerId, string? CustomerName,
    Guid? ProjectManagerUserId, Guid? CostCenterId, string? CostCenterName, string? Department, DateOnly? StartDate, DateOnly? EndDate,
    decimal? BudgetAmount, ProjectStatus ProjectStatus, RecordStatus Status, uint RowVersion);
public sealed record ProjectRequest(string Code, string Name, Guid CompanyId, Guid? CustomerId, Guid? ProjectManagerUserId, Guid? CostCenterId,
    string? Department, DateOnly? StartDate, DateOnly? EndDate, decimal? BudgetAmount, ProjectStatus? ProjectStatus, RecordStatus? Status, uint? RowVersion) : IVersionedRequest;
