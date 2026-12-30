using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Sales.Domain;

/// <summary>
/// What quotes, sales orders and delivery challans have in common: who they are for (copied, so a later change to the
/// customer master never rewrites a document), the supply type and the totals worked out by <c>SalesPricing</c>.
/// </summary>
public abstract class SalesDocument : TenantEntity
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public Guid? BranchId { get; set; }
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public string CustomerName { get; set; } = "";
    public string? CustomerTaxNo { get; set; }
    public Address BillingAddress { get; set; } = new();
    public Address ShippingAddress { get; set; } = new();
    public string? PlaceOfSupply { get; set; }
    public SupplyType SupplyType { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal AdditionTotal { get; set; }
    public decimal GrossTotal { get; set; }
    public string? Remarks { get; set; }
    public string? Terms { get; set; }
}

public abstract class SalesDocumentLine : TenantEntity
{
    public Guid DocumentId { get; set; }
    public int LineNo { get; set; }
    public Guid? MaterialId { get; set; }
    public Guid? ServiceId { get; set; }
    public string Description { get; set; } = "";
    public string? HsnSac { get; set; }
    public Guid? UomId { get; set; }
    public Uom? Uom { get; set; }
    public decimal Quantity { get; set; }
    public decimal Rate { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxableAmount { get; set; }
    public Guid? TaxCategoryId { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
}

/// <summary>A tax as applied, with the rate used.</summary>
public abstract class SalesDocumentTax : TenantEntity
{
    public Guid DocumentId { get; set; }
    public int LineNo { get; set; }
    public Guid TaxId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Rate { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal Amount { get; set; }
}
