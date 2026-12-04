using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;

namespace Platform.Modules.Masters.Domain;

public abstract class MasterEntity : TenantEntity, ICoded
{
    public string Code { get; set; } = "";
    public RecordStatus Status { get; set; } = RecordStatus.Active;
}

// ---------- Units of measure ----------

public sealed class Uom : MasterEntity
{
    public required string Name { get; set; }

    /// <summary>Decimal places allowed for quantities in this unit (0 for PCS, 3 for KG).</summary>
    public short DecimalPlaces { get; set; }
}

/// <summary>
/// 1 <see cref="FromUomId"/> = <see cref="Factor"/> × <see cref="ToUomId"/>. With a material, ToUom must be the
/// material's base UOM (e.g. 1 BOX = 20 PCS for one keyboard model). Without a material it applies to all.
/// </summary>
public sealed class UomConversion : TenantEntity
{
    public Guid? MaterialId { get; set; }
    public Guid FromUomId { get; set; }
    public Uom? FromUom { get; set; }
    public Guid ToUomId { get; set; }
    public Uom? ToUom { get; set; }
    public decimal Factor { get; set; }
}

// ---------- Taxes ----------

[Flags]
public enum TaxApplicability
{
    None = 0,
    Sales = 1,
    Purchase = 2,
    Expense = 4,
    All = Sales | Purchase | Expense,
}

/// <summary>Tax added on top of the taxable amount (CGST, SGST, IGST, VAT, cess).</summary>
public sealed class TaxAddition : MasterEntity
{
    public required string Name { get; set; }
    public decimal Rate { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public TaxApplicability AppliesTo { get; set; } = TaxApplicability.All;

    /// <summary>Lower runs first; a tax with <see cref="OnPreviousTaxes"/> is charged on the running total (e.g. cess on tax).</summary>
    public int Sequence { get; set; } = 10;
    public bool OnPreviousTaxes { get; set; }
}

/// <summary>Tax or deduction reduced from the payable/receivable (TDS, withholding, retention).</summary>
public sealed class TaxDeduction : MasterEntity
{
    public required string Name { get; set; }
    public decimal Rate { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public TaxApplicability AppliesTo { get; set; } = TaxApplicability.All;
    public string? Section { get; set; }
    public int Sequence { get; set; } = 10;
}

public enum SupplyType
{
    /// <summary>Applies to every supply (e.g. VAT).</summary>
    Any = 0,

    /// <summary>Supplier and place of supply in the same state (CGST + SGST in India).</summary>
    IntraState = 1,

    /// <summary>Different states (IGST in India).</summary>
    InterState = 2,
}

/// <summary>A set of addition taxes assigned to materials and services, e.g. "GST 18%".</summary>
public sealed class TaxCategory : MasterEntity
{
    public required string Name { get; set; }
    public List<TaxCategoryComponent> Components { get; set; } = [];
}

public sealed class TaxCategoryComponent : TenantEntity
{
    public Guid TaxCategoryId { get; set; }
    public Guid TaxAdditionId { get; set; }
    public TaxAddition? TaxAddition { get; set; }
    public SupplyType SupplyType { get; set; }
}

// ---------- Parties ----------

public sealed class Customer : MasterEntity
{
    public required string LegalName { get; set; }
    public string? TradeName { get; set; }
    public string? Category { get; set; }
    public string? TaxRegistrationNo { get; set; }
    public string? Pan { get; set; }
    public Address BillingAddress { get; set; } = new();
    public Address ShippingAddress { get; set; } = new();
    public string? ContactName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public int PaymentTermsDays { get; set; } = 30;
    public decimal? CreditLimit { get; set; }
    public Guid? CurrencyId { get; set; }

    /// <summary>Deduction the customer usually withholds (e.g. TDS 194J), pre-filled on invoices.</summary>
    public Guid? DefaultTaxDeductionId { get; set; }

    /// <summary>When true, every invoice for this customer must reference one of their POs or work orders (PRD section 17).</summary>
    public bool RequiresPurchaseOrder { get; set; }
}

public enum VendorType
{
    ServiceProvider = 1,
    MaterialSupplier = 2,
    Both = 3,
}

public sealed class Vendor : MasterEntity
{
    public required string LegalName { get; set; }
    public string? TradeName { get; set; }
    public VendorType VendorType { get; set; } = VendorType.Both;
    public string? TaxRegistrationNo { get; set; }
    public string? Pan { get; set; }
    public Address Address { get; set; } = new();
    public string? ContactName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public int PaymentTermsDays { get; set; } = 30;
    public string? BankAccountName { get; set; }
    public string? BankAccountNo { get; set; }
    public string? BankIfsc { get; set; }
    public string? BankName { get; set; }
    public Guid? DefaultTaxDeductionId { get; set; }
    public List<VendorDocument> Documents { get; set; } = [];
}

/// <summary>Registration, licence or insurance on file for a vendor, tracked for expiry.</summary>
public sealed class VendorDocument : TenantEntity
{
    public Guid VendorId { get; set; }
    public required string DocumentType { get; set; }
    public string? DocumentNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
}

// ---------- Materials ----------

public sealed class MaterialType : MasterEntity
{
    public required string Name { get; set; }
}

public sealed class MaterialSubtype : MasterEntity
{
    public Guid MaterialTypeId { get; set; }
    public MaterialType? MaterialType { get; set; }
    public required string Name { get; set; }
}

public sealed class Material : MasterEntity
{
    public Guid MaterialSubtypeId { get; set; }
    public MaterialSubtype? MaterialSubtype { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public Guid BaseUomId { get; set; }
    public Uom? BaseUom { get; set; }
    public string? HsnCode { get; set; }
    public Guid? TaxCategoryId { get; set; }
    public TaxCategory? TaxCategory { get; set; }
    public bool IsStockable { get; set; } = true;
    public bool CanPurchase { get; set; } = true;
    public bool CanSell { get; set; } = true;
    public bool CanIssue { get; set; } = true;
    public decimal? ReorderLevel { get; set; }
    public decimal? StandardRate { get; set; }
    public List<MaterialBrand> Brands { get; set; } = [];
}

public sealed class Brand : MasterEntity
{
    public required string Name { get; set; }
    public string? Manufacturer { get; set; }
    public string? Country { get; set; }
}

public sealed class MaterialBrand : TenantEntity
{
    public Guid MaterialId { get; set; }
    public Guid BrandId { get; set; }
    public Brand? Brand { get; set; }
    public bool IsPreferred { get; set; }
}

// ---------- Services ----------

public sealed class ServiceCategory : MasterEntity
{
    public required string Name { get; set; }
}

public sealed class ServiceSubcategory : MasterEntity
{
    public Guid ServiceCategoryId { get; set; }
    public ServiceCategory? ServiceCategory { get; set; }
    public required string Name { get; set; }
}

public sealed class Service : MasterEntity
{
    public Guid ServiceSubcategoryId { get; set; }
    public ServiceSubcategory? ServiceSubcategory { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string? SacCode { get; set; }
    public Guid? DefaultUomId { get; set; }
    public Uom? DefaultUom { get; set; }
    public decimal? StandardRate { get; set; }
    public Guid? TaxCategoryId { get; set; }
    public TaxCategory? TaxCategory { get; set; }
}

// ---------- Projects ----------

public sealed class CostCenter : MasterEntity
{
    public required string Name { get; set; }
    public string? Department { get; set; }
}

public enum ProjectStatus
{
    Planned = 1,
    Active = 2,
    OnHold = 3,
    Completed = 4,
    Cancelled = 5,
}

public sealed class Project : MasterEntity
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public required string Name { get; set; }
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public Guid? ProjectManagerUserId { get; set; }
    public Guid? CostCenterId { get; set; }
    public CostCenter? CostCenter { get; set; }
    public string? Department { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal? BudgetAmount { get; set; }
    public ProjectStatus ProjectStatus { get; set; } = ProjectStatus.Active;
}
