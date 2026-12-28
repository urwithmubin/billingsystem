using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Workflow.Domain;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Sales.Domain;

// ---------- Customer POs and work orders (PRD section 17) ----------

public enum CustomerOrderType
{
    PurchaseOrder = 1,
    WorkOrder = 2,

    /// <summary>Our own order document, with prices and taxes, for customers who do not send a PO.</summary>
    SalesOrder = 3,
}

public enum CustomerOrderStatus
{
    Draft = 1,
    Active = 2,
    Closed = 3,
    Cancelled = 4,
}

/// <summary>A sales order, or a customer's own PO or work order, that challans deliver and invoices bill against, with an approved (pre-tax) value.</summary>
public sealed class CustomerOrder : SalesDocument
{
    public CustomerOrderType OrderType { get; set; }

    /// <summary>Our number (SO/{FY}/{SEQ}, PO/{FY}/{CUSTOMER}/{SEQ}), issued on activation.</summary>
    public string? OrderNo { get; set; }

    /// <summary>The customer's own PO or WO number; empty when a sales order has none.</summary>
    public string CustomerReference { get; set; } = "";
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDelivery { get; set; }

    /// <summary>The quote this order was made from.</summary>
    public Guid? QuoteId { get; set; }
    public Quote? Quote { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }

    /// <summary>Contract value before tax. For a sales order it is the taxable value of the lines.</summary>
    public decimal ApprovedValue { get; set; }

    /// <summary>When true, posting an invoice beyond the remaining value needs the over-billing permission.</summary>
    public bool EnforceValue { get; set; } = true;

    /// <summary>Taxable value of posted, uncancelled invoices against this order.</summary>
    public decimal BilledAmount { get; set; }
    public CustomerOrderStatus Status { get; set; } = CustomerOrderStatus.Draft;
    public List<CustomerOrderLine> Lines { get; set; } = [];
    public List<CustomerOrderTax> TaxLines { get; set; } = [];
}

/// <summary>An order line; a PO's scope line may name no material or service.</summary>
public sealed class CustomerOrderLine : SalesDocumentLine;

public sealed class CustomerOrderTax : SalesDocumentTax;

// ---------- Invoices (PRD section 18) ----------

public enum InvoiceStatus
{
    Draft = 1,
    Submitted = 2,
    Approved = 3,
    Posted = 4,
    PartiallyPaid = 5,
    Paid = 6,
    Cancelled = 7,
}

public enum InvoiceItemKind
{
    Material = 1,
    Service = 2,
}

public sealed class Invoice : TenantEntity, IApprovable
{
    public string? InvoiceNo { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public DateOnly DueDate { get; set; }
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public Guid? BranchId { get; set; }
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public Guid? CustomerOrderId { get; set; }
    public CustomerOrder? CustomerOrder { get; set; }

    /// <summary>The quote this invoice was made from.</summary>
    public Guid? QuoteId { get; set; }
    public Quote? Quote { get; set; }
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>Customer details as billed, kept even if the customer master changes later.</summary>
    public string CustomerName { get; set; } = "";
    public string? CustomerTaxNo { get; set; }
    public Address BillingAddress { get; set; } = new();
    public string? PlaceOfSupply { get; set; }
    public SupplyType SupplyType { get; set; }

    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal AdditionTotal { get; set; }
    public decimal GrossTotal { get; set; }
    public decimal DeductionTotal { get; set; }

    /// <summary>Gross minus deductions: what the customer is expected to pay.</summary>
    public decimal NetTotal { get; set; }
    public decimal ReceivedAmount { get; set; }

    /// <summary>Net value of posted credit notes against this invoice.</summary>
    public decimal CreditedAmount { get; set; }

    public string? Remarks { get; set; }
    public string? Terms { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public int? PendingApprovalLevel { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public List<InvoiceLine> Lines { get; set; } = [];
    public List<InvoiceTaxLine> TaxLines { get; set; } = [];

    public decimal Outstanding => NetTotal - ReceivedAmount - CreditedAmount;
}

public sealed class InvoiceLine : TenantEntity
{
    public Guid InvoiceId { get; set; }
    public int LineNo { get; set; }
    public InvoiceItemKind ItemKind { get; set; }
    public Guid? MaterialId { get; set; }
    public Guid? ServiceId { get; set; }
    public Guid? BrandId { get; set; }
    public required string Description { get; set; }

    /// <summary>HSN for goods, SAC for services, copied from the master.</summary>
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

public enum TaxLineKind
{
    Addition = 1,
    Deduction = 2,
}

/// <summary>A tax as applied: rate and amounts are copied so later master changes never rewrite the invoice.</summary>
public sealed class InvoiceTaxLine : TenantEntity
{
    public Guid InvoiceId { get; set; }

    /// <summary>Invoice line number, or 0 for document-level deductions.</summary>
    public int LineNo { get; set; }
    public TaxLineKind Kind { get; set; }
    public Guid TaxId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public decimal Rate { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal Amount { get; set; }
}

// ---------- Receipts (PRD section 19) ----------

public enum PaymentMode
{
    Cash = 1,
    Bank = 2,
    Cheque = 3,
    Card = 4,
    Online = 5,
    Other = 6,
}

public enum ReceiptStatus
{
    Posted = 1,
    Cancelled = 2,
}

public sealed class Receipt : TenantEntity
{
    public string ReceiptNo { get; set; } = "";
    public DateOnly ReceiptDate { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public Guid? ProjectId { get; set; }
    public PaymentMode Mode { get; set; }
    public string? InstrumentNo { get; set; }
    public DateOnly? InstrumentDate { get; set; }
    public string? BankName { get; set; }
    public decimal Amount { get; set; }
    public decimal AllocatedAmount { get; set; }
    public string? Remarks { get; set; }
    public ReceiptStatus Status { get; set; } = ReceiptStatus.Posted;
    public string? CancelReason { get; set; }
    public List<ReceiptAllocation> Allocations { get; set; } = [];

    public decimal Unallocated => Amount - AllocatedAmount;
}

/// <summary>Part of a receipt applied to an invoice. Never deleted: reversal marks it so history stays intact.</summary>
public sealed class ReceiptAllocation : TenantEntity
{
    public Guid ReceiptId { get; set; }
    public Guid InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public decimal Amount { get; set; }
    public DateOnly AllocatedOn { get; set; }
    public bool IsReversed { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
}
