using Platform.Modules.Expenses.Domain;
using Platform.Modules.Masters.Services;
using Platform.Modules.People.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;

namespace Platform.Modules.Expenses.Endpoints;

public sealed record ExpenseCategoryDto(Guid Id, string Code, string Name, Guid? TaxCategoryId, bool RequiresProject, RecordStatus Status, uint RowVersion);

public sealed record ExpenseCategoryRequest(string Code, string Name, Guid? TaxCategoryId, bool? RequiresProject, RecordStatus? Status, uint? RowVersion)
    : IVersionedRequest;

/// <summary>Body for workflow actions. Payment fields are used by pay; refund reference by settle.</summary>
public sealed record ClaimActionRequest(string? Remarks, uint? RowVersion, DateOnly? PaidOn = null, PayoutMode? PaymentMode = null, string? PaymentReference = null, decimal? Amount = null);

/// <summary>A row in any claim list: expenses, travel, advances and reimbursements share it.</summary>
public sealed record ClaimSummaryDto(
    Guid Id, string? DocumentNo, DateOnly DocumentDate, Guid? EmployeeId, string? EmployeeName, string? PayeeName, string? ProjectCode, string Title,
    decimal Amount, ClaimStatus Status, uint RowVersion);

public sealed record ClaimHeaderDto(
    Guid Id, string? DocumentNo, DateOnly DocumentDate, Guid CompanyId, Guid? EmployeeId, string? EmployeeCode, string? EmployeeName, Guid? ProjectId,
    string? ProjectCode, string? Remarks, ClaimStatus Status, int? PendingApprovalLevel, DateTimeOffset? ApprovedAt, string? RejectReason,
    string? CancelReason, DateOnly? PaidOn, PayoutMode? PaymentMode, string? PaymentReference, Guid? CreatedBy, uint RowVersion,
    string? EmployeeDepartment, string? EmployeeDesignation);

// ---------- Expenses ----------

public sealed record ExpenseLineRequest(Guid CategoryId, string? Description, DateOnly? SpentOn, decimal Amount, Guid? TaxCategoryId);

public sealed record ExpenseRequest(
    DateOnly DocumentDate, Guid CompanyId, PayeeType PayeeType, Guid? EmployeeId, Guid? VendorId, Guid? ProjectId, Guid? CostCenterId, Guid? AdvanceId,
    string? BillNo, string? Remarks, List<ExpenseLineRequest>? Lines, List<Guid>? DeductionIds, uint? RowVersion);

public sealed record ExpenseLineDto(int LineNo, Guid CategoryId, string CategoryName, string Description, DateOnly? SpentOn, decimal Amount, Guid? TaxCategoryId,
    decimal TaxAmount, decimal LineTotal);

public sealed record ExpenseTaxLineDto(int LineNo, ExpenseTaxKind Kind, Guid TaxId, string Code, string Name, decimal Rate, decimal BaseAmount, decimal Amount);

public sealed record ExpenseDto(
    ClaimHeaderDto Header, PayeeType PayeeType, Guid? VendorId, string? VendorName, string? BillNo, Guid? CostCenterId, Guid? AdvanceId, string? AdvanceNo,
    decimal TaxableTotal, decimal TaxTotal, decimal GrossTotal, decimal DeductionTotal, decimal NetTotal,
    List<ExpenseLineDto> Lines, List<ExpenseTaxLineDto> TaxLines, Guid? ReimbursementId, string? ReimbursementNo,
    decimal PaidAmount = 0, decimal Balance = 0, List<VendorPaymentDto>? Payments = null, PartyDto? Vendor = null);

public sealed record VendorPaymentDto(Guid Id, string PaymentNo, DateOnly PaidOn, decimal Amount, PayoutMode Mode, string? Reference);

// ---------- Travel ----------

public sealed record TravelRequestRequest(
    DateOnly DocumentDate, Guid CompanyId, Guid? EmployeeId, Guid? ProjectId, string Purpose, string FromLocation, string ToLocation, DateOnly DepartOn,
    DateOnly ReturnOn, decimal EstimatedCost, string? Remarks, uint? RowVersion);

public sealed record TravelRequestDto(
    ClaimHeaderDto Header, string Purpose, string FromLocation, string ToLocation, DateOnly DepartOn, DateOnly ReturnOn, decimal EstimatedCost,
    decimal AdvancedAmount);

// ---------- Advances ----------

public sealed record AdvanceRequest(
    DateOnly DocumentDate, Guid CompanyId, Guid? EmployeeId, Guid? ProjectId, Guid? TravelRequestId, string Purpose, decimal Amount, DateOnly? RequiredBy,
    string? Remarks, uint? RowVersion);

public sealed record AdvanceExpenseDto(Guid ExpenseId, string? ExpenseNo, DateOnly ExpenseDate, decimal NetTotal, ClaimStatus Status, decimal? AdjustedAmount);

public sealed record AdvanceDto(
    ClaimHeaderDto Header, string Purpose, decimal Amount, Guid? TravelRequestId, string? TravelRequestNo, DateOnly? RequiredBy, decimal SettledExpenses,
    decimal RefundAmount, string? RefundReference, decimal AdditionalAmount, DateOnly? SettledOn, List<AdvanceExpenseDto> Expenses,
    Guid? ReimbursementId, string? ReimbursementNo);

// ---------- Reimbursements ----------

public sealed record ReimbursementRequest(Guid ExpenseId, string? Remarks);

public sealed record ReimbursementDto(ClaimHeaderDto Header, Guid? ExpenseId, string? ExpenseNo, Guid? AdvanceId, string? AdvanceNo, decimal Amount);

public sealed record EmployeeOptionDto(Guid Id, string Code, string Name, Guid CompanyId);
