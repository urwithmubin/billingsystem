using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Masters.Services;
using Platform.Modules.Sales.Domain;

namespace Platform.Modules.Sales.Endpoints;

public sealed record AddressSnapshot(string? Line1, string? Line2, string? City, string? State, string? PostalCode, string? Country);

public sealed record ActionRequest(string? Remarks, uint? RowVersion);

// ---------- Quotes, sales orders and challans ----------

/// <summary>A line of a quote, order or challan. Unit, tax category and HSN/SAC come from the item when left out.</summary>
public sealed record SalesLineRequest(Guid? MaterialId, Guid? ServiceId, string? Description, Guid? UomId, decimal Quantity, decimal Rate,
    decimal? DiscountPercent = null, Guid? TaxCategoryId = null);

/// <summary>The part of a request that quotes, orders and challans share. A missing delivery address uses the customer's.</summary>
public interface ISalesHeader
{
    Guid CompanyId { get; }
    Guid? BranchId { get; }
    Guid CustomerId { get; }
    Guid? ProjectId { get; }
    string? PlaceOfSupply { get; }
    AddressModel? ShippingAddress { get; }
    string? Remarks { get; }
    string? Terms { get; }
    List<SalesLineRequest>? Lines { get; }
}

public sealed record SalesLineDto(int LineNo, InvoiceItemKind? ItemKind, Guid? MaterialId, Guid? ServiceId, string Description, string? HsnSac, Guid? UomId,
    string? UomCode, decimal Quantity, decimal Rate, decimal DiscountPercent, decimal DiscountAmount, decimal TaxableAmount, Guid? TaxCategoryId,
    decimal TaxAmount, decimal LineTotal)
{
    /// <summary>On an order: the quantity on issued challans, in the line's unit.</summary>
    public decimal? DeliveredQuantity { get; init; }
}

public abstract record SalesDocumentDto
{
    public Guid Id { get; init; }
    public Guid CompanyId { get; init; }
    public Guid? BranchId { get; init; }
    public Guid CustomerId { get; init; }
    public string CustomerCode { get; init; } = "";
    public string CustomerName { get; init; } = "";
    public Guid? ProjectId { get; init; }
    public string? ProjectCode { get; init; }
    public AddressModel? ShippingAddress { get; init; }
    public string? PlaceOfSupply { get; init; }
    public SupplyType SupplyType { get; init; }
    public decimal Subtotal { get; init; }
    public decimal DiscountTotal { get; init; }
    public decimal TaxableTotal { get; init; }
    public decimal AdditionTotal { get; init; }
    public decimal GrossTotal { get; init; }
    public string? Remarks { get; init; }
    public string? Terms { get; init; }
    public List<SalesLineDto> Lines { get; init; } = [];
    public List<InvoiceTaxLineDto> TaxLines { get; init; } = [];
    public PartyDto? Customer { get; init; }
    public uint RowVersion { get; init; }
}

/// <summary>Another document made from, or behind, this one.</summary>
public sealed record LinkedDocumentDto(Guid Id, string? Number, DateOnly? Date, int Status);

public sealed record CustomerOrderRequest(
    CustomerOrderType OrderType, string? CustomerReference, DateOnly OrderDate, Guid CompanyId, Guid CustomerId, Guid? ProjectId,
    DateOnly? ValidFrom, DateOnly? ValidTo, decimal ApprovedValue, bool? EnforceValue, string? Remarks, List<SalesLineRequest>? Lines, uint? RowVersion,
    Guid? BranchId = null, string? PlaceOfSupply = null, AddressModel? ShippingAddress = null, string? Terms = null, DateOnly? ExpectedDelivery = null,
    Guid? QuoteId = null) : ISalesHeader;

public sealed record CustomerOrderDto : SalesDocumentDto
{
    public CustomerOrderType OrderType { get; init; }
    public string? OrderNo { get; init; }
    public string CustomerReference { get; init; } = "";
    public DateOnly OrderDate { get; init; }
    public DateOnly? ExpectedDelivery { get; init; }
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidTo { get; init; }
    public decimal ApprovedValue { get; init; }
    public bool EnforceValue { get; init; }
    public decimal BilledAmount { get; init; }
    public decimal RemainingValue { get; init; }
    public CustomerOrderStatus Status { get; init; }
    public LinkedDocumentDto? Quote { get; init; }
    public List<LinkedDocumentDto> Challans { get; init; } = [];
    public List<LinkedDocumentDto> Invoices { get; init; } = [];
}

public sealed record CustomerOrderSummaryDto(
    Guid Id, CustomerOrderType OrderType, string? OrderNo, string CustomerReference, DateOnly OrderDate, DateOnly? ExpectedDelivery, DateOnly? ValidTo,
    Guid CompanyId, Guid CustomerId, string CustomerCode, string CustomerName, Guid? ProjectId, string? ProjectCode, decimal ApprovedValue, decimal GrossTotal,
    decimal BilledAmount, decimal RemainingValue, CustomerOrderStatus Status);

public sealed record QuoteRequest(
    DateOnly QuoteDate, DateOnly? ValidUntil, string? ReferenceNo, string? Subject, Guid CompanyId, Guid? BranchId, Guid CustomerId, Guid? ProjectId,
    string? PlaceOfSupply, AddressModel? ShippingAddress, string? Remarks, string? Terms, Dictionary<string, string?>? CustomFields,
    List<SalesLineRequest>? Lines, uint? RowVersion) : ISalesHeader;

public sealed record QuoteDto : SalesDocumentDto
{
    public string QuoteNo { get; init; } = "";
    public DateOnly QuoteDate { get; init; }
    public DateOnly? ValidUntil { get; init; }
    public string? ReferenceNo { get; init; }
    public string? Subject { get; init; }
    public QuoteStatus Status { get; init; }
    public DateTimeOffset? EmailedAt { get; init; }
    public string? DeclineReason { get; init; }
    public Dictionary<string, string> CustomFields { get; init; } = [];
    public List<LinkedDocumentDto> Orders { get; init; } = [];
    public List<LinkedDocumentDto> Invoices { get; init; } = [];
}

public sealed record QuoteSummaryDto(Guid Id, DateOnly QuoteDate, string QuoteNo, string? ReferenceNo, string CustomerCode, string CustomerName, string? ProjectCode,
    DateOnly? ValidUntil, QuoteStatus Status, decimal TaxableTotal, decimal GrossTotal, bool Emailed, Dictionary<string, string> CustomFields);

public sealed record QuotePreferencesDto(int ValidityDays, string? Terms, string? Remarks);

public sealed record CustomFieldModel(Guid? Id, string? Label, CustomFieldType Type, List<string>? Choices, bool Required, bool ShowInList, bool ShowInPrint, bool IsActive);

public sealed record QuoteSettingsDto(QuotePreferencesDto Preferences, List<CustomFieldModel> CustomFields);

public sealed record QuoteSendRequest(string? To, string? Note);

public sealed record ChallanRequest(
    DateOnly ChallanDate, ChallanType ChallanType, string? ReferenceNo, Guid? CustomerOrderId, Guid CompanyId, Guid? BranchId, Guid CustomerId, Guid? ProjectId,
    string? PlaceOfSupply, AddressModel? ShippingAddress, TransportMode? TransportMode, string? TransporterName, string? VehicleNo, string? TransportDocNo,
    string? Remarks, string? Terms, List<SalesLineRequest>? Lines, uint? RowVersion) : ISalesHeader;

public sealed record ChallanDto : SalesDocumentDto
{
    public string? ChallanNo { get; init; }
    public DateOnly ChallanDate { get; init; }
    public ChallanType ChallanType { get; init; }
    public string? ReferenceNo { get; init; }
    public Guid? CustomerOrderId { get; init; }
    public string? CustomerOrderNo { get; init; }
    public Guid? InvoiceId { get; init; }
    public string? InvoiceNo { get; init; }
    public TransportMode? TransportMode { get; init; }
    public string? TransporterName { get; init; }
    public string? VehicleNo { get; init; }
    public string? TransportDocNo { get; init; }
    public ChallanStatus Status { get; init; }
    public DateOnly? DeliveredOn { get; init; }
    public string? CloseReason { get; init; }
    public LinkedDocumentDto? EwayBill { get; init; }
}

public sealed record ChallanSummaryDto(Guid Id, DateOnly ChallanDate, string? ChallanNo, string? ReferenceNo, string CustomerCode, string CustomerName,
    string? CustomerOrderNo, string? InvoiceNo, ChallanType ChallanType, ChallanStatus Status, decimal GrossTotal);

public sealed record ChallanActionRequest(string? Remarks, DateOnly? Date, uint? RowVersion);

// ---------- E-way bills ----------

public sealed record EwayBillRequest(Guid? InvoiceId, Guid? ChallanId, int? SubSupplyType, string? SubSupplyDescription, AddressModel? DispatchAddress,
    AddressModel? DeliveryAddress, TransportMode? TransportMode, int DistanceKm, string? TransporterId, string? TransporterName, string? VehicleNo,
    bool OverDimensional, string? TransportDocNo, DateOnly? TransportDocDate, uint? RowVersion);

/// <summary>What the government portal returned.</summary>
public sealed record EwayBillNumberRequest(string? EwayBillNo, DateOnly GeneratedOn, DateOnly? ValidUntil, uint? RowVersion);

public sealed record EwayBillDto(Guid Id, Guid? InvoiceId, Guid? ChallanId, string DocumentNo, DateOnly DocumentDate, Guid CompanyId, string CompanyName,
    string CustomerName, string? CustomerTaxNo, decimal DocumentValue, int SubSupplyType, string? SubSupplyDescription, AddressModel DispatchAddress,
    AddressModel DeliveryAddress, TransportMode? TransportMode, int DistanceKm, string? TransporterId, string? TransporterName, string? VehicleNo,
    bool OverDimensional, string? TransportDocNo, DateOnly? TransportDocDate, string? EwayBillNo, DateOnly? GeneratedOn, DateOnly? ValidUntil,
    EwayBillStatus Status, string? CancelReason, List<string> Missing, uint RowVersion);

public sealed record EwayBillSummaryDto(Guid Id, string DocumentNo, DateOnly DocumentDate, string CustomerName, string? EwayBillNo, DateOnly? GeneratedOn,
    DateOnly? ValidUntil, string? VehicleNo, decimal DocumentValue, EwayBillStatus Status);

/// <summary>A document that moves goods and has no e-way bill yet.</summary>
public sealed record EwayBillSourceDto(Guid? InvoiceId, Guid? ChallanId, string DocumentNo, DateOnly DocumentDate, string CustomerName, decimal Value);

// ---------- Invoices ----------

public sealed record InvoiceLineRequest(
    InvoiceItemKind ItemKind, Guid? MaterialId, Guid? ServiceId, Guid? BrandId, string? Description, Guid? UomId,
    decimal Quantity, decimal Rate, decimal? DiscountPercent, Guid? TaxCategoryId);

public sealed record InvoiceRequest(
    DateOnly InvoiceDate, DateOnly? DueDate, Guid CompanyId, Guid? BranchId, Guid CustomerId, Guid? CustomerOrderId, Guid? ProjectId,
    string? PlaceOfSupply, List<Guid>? DeductionIds, string? Remarks, string? Terms, List<InvoiceLineRequest>? Lines, uint? RowVersion,
    Guid? QuoteId = null, List<Guid>? ChallanIds = null);

public sealed record InvoiceLineDto(
    int LineNo, InvoiceItemKind ItemKind, Guid? MaterialId, Guid? ServiceId, Guid? BrandId, string Description, string? HsnSac,
    Guid? UomId, string? UomCode, decimal Quantity, decimal Rate, decimal DiscountPercent, decimal DiscountAmount, decimal TaxableAmount,
    Guid? TaxCategoryId, decimal TaxAmount, decimal LineTotal);

public sealed record InvoiceTaxLineDto(int LineNo, TaxLineKind Kind, Guid TaxId, string Code, string Name, decimal Rate, decimal BaseAmount, decimal Amount);

public sealed record InvoiceAllocationDto(Guid ReceiptId, string ReceiptNo, DateOnly AllocatedOn, decimal Amount, bool IsReversed);

public sealed record InvoiceDto(
    Guid Id, string? InvoiceNo, DateOnly InvoiceDate, DateOnly DueDate, Guid CompanyId, string CompanyName, string? CompanyTaxNo, Guid? BranchId,
    Guid CustomerId, string CustomerCode, string CustomerName, string? CustomerTaxNo, AddressSnapshot BillingAddress, string? PlaceOfSupply, SupplyType SupplyType,
    Guid? CustomerOrderId, string? CustomerOrderNo, string? CustomerReference, Guid? ProjectId, string? ProjectCode,
    decimal Subtotal, decimal DiscountTotal, decimal TaxableTotal, decimal AdditionTotal, decimal GrossTotal, decimal DeductionTotal, decimal NetTotal,
    decimal ReceivedAmount, decimal Outstanding, string? Remarks, string? Terms, InvoiceStatus Status, int? PendingApprovalLevel,
    DateTimeOffset? ApprovedAt, DateTimeOffset? PostedAt, string? CancelReason,
    List<InvoiceLineDto> Lines, List<InvoiceTaxLineDto> TaxLines, List<InvoiceAllocationDto> Allocations, uint RowVersion,
    decimal CreditedAmount = 0, List<InvoiceCreditNoteDto>? CreditNotes = null, List<InvoiceBankAccountDto>? BankAccounts = null,
    PartyDto? Customer = null, LinkedDocumentDto? Quote = null, List<LinkedDocumentDto>? Challans = null, LinkedDocumentDto? EwayBill = null);

/// <summary>An account of the company the customer can pay into, as it is now (not a copy kept with the invoice).</summary>
public sealed record InvoiceBankAccountDto(Guid Id, string BankName, string? BranchName, string AccountName, string AccountNo, string? Ifsc);

public sealed record InvoiceCreditNoteDto(Guid Id, string? CreditNoteNo, DateOnly CreditNoteDate, decimal NetTotal, CreditNoteStatus Status);

public sealed record InvoiceSummaryDto(
    Guid Id, string? InvoiceNo, DateOnly InvoiceDate, DateOnly DueDate, string CustomerCode, string CustomerName, string? ProjectCode,
    string? CustomerOrderNo, decimal TaxableTotal, decimal GrossTotal, decimal NetTotal, decimal Outstanding, InvoiceStatus Status, uint RowVersion);

// ---------- Credit notes ----------

public sealed record CreditNoteLineRequest(int InvoiceLineNo, decimal? Quantity, decimal? Amount);

public sealed record CreditNoteRequest(Guid InvoiceId, DateOnly CreditNoteDate, string? Reason, List<CreditNoteLineRequest>? Lines, uint? RowVersion);

public sealed record CreditNoteLineDto(int LineNo, int InvoiceLineNo, string Description, string? HsnSac, decimal Quantity, decimal TaxableAmount,
    decimal TaxAmount, decimal LineTotal, string? UomCode);

public sealed record CreditNoteDto(
    Guid Id, string? CreditNoteNo, DateOnly CreditNoteDate, Guid CompanyId, Guid CustomerId, string CustomerCode, string CustomerName,
    Guid InvoiceId, string? InvoiceNo, DateOnly InvoiceDate, Guid? ProjectId, string? ProjectCode, string Reason, SupplyType SupplyType,
    decimal TaxableTotal, decimal AdditionTotal, decimal GrossTotal, decimal DeductionTotal, decimal NetTotal, CreditNoteStatus Status,
    DateTimeOffset? PostedAt, string? CancelReason, List<CreditNoteLineDto> Lines, List<InvoiceTaxLineDto> TaxLines, uint RowVersion,
    string? PlaceOfSupply, PartyDto? Customer = null);

public sealed record CreditNoteSummaryDto(
    Guid Id, string? CreditNoteNo, DateOnly CreditNoteDate, string CustomerCode, string CustomerName, string? InvoiceNo, string Reason,
    decimal TaxableTotal, decimal NetTotal, CreditNoteStatus Status);

// ---------- Receipts ----------

public sealed record AllocationRequest(Guid InvoiceId, decimal Amount);

public sealed record ReceiptRequest(
    DateOnly ReceiptDate, Guid CompanyId, Guid? BranchId, Guid CustomerId, Guid? ProjectId, PaymentMode Mode, string? InstrumentNo,
    DateOnly? InstrumentDate, string? BankName, decimal Amount, string? Remarks, List<AllocationRequest>? Allocations);

public sealed record AllocateRequest(List<AllocationRequest> Allocations, uint? RowVersion);

public sealed record ReceiptAllocationDto(Guid Id, Guid InvoiceId, string? InvoiceNo, DateOnly AllocatedOn, decimal Amount, bool IsReversed);

public sealed record ReceiptDto(
    Guid Id, string ReceiptNo, DateOnly ReceiptDate, Guid CompanyId, Guid CustomerId, string CustomerCode, string CustomerName, Guid? ProjectId,
    PaymentMode Mode, string? InstrumentNo, DateOnly? InstrumentDate, string? BankName, decimal Amount, decimal AllocatedAmount, decimal Unallocated,
    string? Remarks, ReceiptStatus Status, string? CancelReason, List<ReceiptAllocationDto> Allocations, uint RowVersion,
    PartyDto? Customer = null);

public sealed record ReceiptSummaryDto(
    Guid Id, string ReceiptNo, DateOnly ReceiptDate, string CustomerCode, string CustomerName, PaymentMode Mode, string? InstrumentNo,
    decimal Amount, decimal Unallocated, ReceiptStatus Status);

// ---------- Receivables ----------

public sealed record ReceivableDto(
    Guid InvoiceId, string? InvoiceNo, DateOnly InvoiceDate, DateOnly DueDate, Guid CustomerId, string CustomerCode, string CustomerName,
    string? ProjectCode, decimal NetTotal, decimal Outstanding, int DaysOverdue);

public sealed record AgeingDto(Guid CustomerId, string CustomerCode, string CustomerName, decimal NotDue, decimal Days1To30, decimal Days31To60,
    decimal Days61To90, decimal Over90, decimal Total, decimal Unallocated);
