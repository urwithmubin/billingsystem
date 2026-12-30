using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Services;
using Platform.Modules.Sales.Domain;

namespace Platform.Modules.Sales.Endpoints;

public sealed record AddressSnapshot(string? Line1, string? Line2, string? City, string? State, string? PostalCode, string? Country);

public sealed record ActionRequest(string? Remarks, uint? RowVersion);

// ---------- Customer orders ----------

public sealed record OrderLineModel(Guid? MaterialId, Guid? ServiceId, string Description, Guid? UomId, decimal Quantity, decimal Rate);

public sealed record CustomerOrderRequest(
    CustomerOrderType OrderType, string CustomerReference, DateOnly OrderDate, Guid CompanyId, Guid CustomerId, Guid? ProjectId,
    DateOnly? ValidFrom, DateOnly? ValidTo, decimal ApprovedValue, bool? EnforceValue, string? Remarks, List<OrderLineModel>? Lines, uint? RowVersion);

public sealed record CustomerOrderDto(
    Guid Id, CustomerOrderType OrderType, string? OrderNo, string CustomerReference, DateOnly OrderDate, Guid CompanyId,
    Guid CustomerId, string CustomerCode, string CustomerName, Guid? ProjectId, string? ProjectCode, DateOnly? ValidFrom, DateOnly? ValidTo,
    decimal ApprovedValue, bool EnforceValue, decimal BilledAmount, decimal RemainingValue, string? Remarks, CustomerOrderStatus Status,
    List<OrderLineDto> Lines, uint RowVersion);

public sealed record OrderLineDto(int LineNo, Guid? MaterialId, Guid? ServiceId, string Description, Guid? UomId, decimal Quantity, decimal Rate, decimal Amount);

// ---------- Invoices ----------

public sealed record InvoiceLineRequest(
    InvoiceItemKind ItemKind, Guid? MaterialId, Guid? ServiceId, Guid? BrandId, string? Description, Guid? UomId,
    decimal Quantity, decimal Rate, decimal? DiscountPercent, Guid? TaxCategoryId);

public sealed record InvoiceRequest(
    DateOnly InvoiceDate, DateOnly? DueDate, Guid CompanyId, Guid? BranchId, Guid CustomerId, Guid? CustomerOrderId, Guid? ProjectId,
    string? PlaceOfSupply, List<Guid>? DeductionIds, string? Remarks, string? Terms, List<InvoiceLineRequest>? Lines, uint? RowVersion);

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
    PartyDto? Customer = null);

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
