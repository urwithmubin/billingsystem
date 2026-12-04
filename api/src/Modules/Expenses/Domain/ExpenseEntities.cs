using Platform.Modules.Masters.Domain;
using Platform.Modules.People.Domain;
using Platform.Modules.Workflow.Domain;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Expenses.Domain;

/// <summary>
/// One status set for every expense-side document, so screens and reports read them the same way.
/// Not every document uses every status: travel requests end at Approved or Completed, advances go on to Paid and Settled.
/// </summary>
public enum ClaimStatus
{
    Draft = 1,
    Submitted = 2,
    Approved = 3,
    Rejected = 4,
    Paid = 5,
    Settled = 6,
    Completed = 7,
    Cancelled = 8,

    /// <summary>A vendor bill with some, but not all, of its net amount paid.</summary>
    PartiallyPaid = 9,
}

public enum PayoutMode
{
    Cash = 1,
    Bank = 2,
    Cheque = 3,
    Card = 4,
    Online = 5,
    Other = 6,
}

/// <summary>Fields shared by expenses, travel requests, advances and reimbursements, including the approval state.</summary>
public abstract class ClaimDocument : TenantEntity, IApprovable
{
    /// <summary>EXP/TRV/ADV/RMB number, issued when first submitted.</summary>
    public string? DocumentNo { get; set; }
    public DateOnly DocumentDate { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public string? Remarks { get; set; }
    public ClaimStatus Status { get; set; } = ClaimStatus.Draft;
    public int? PendingApprovalLevel { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectReason { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>Payout details, for documents that are paid.</summary>
    public DateOnly? PaidOn { get; set; }
    public PayoutMode? PaymentMode { get; set; }
    public string? PaymentReference { get; set; }
}

public sealed class ExpenseCategory : MasterEntity
{
    public required string Name { get; set; }

    /// <summary>Default GST category for lines of this category, e.g. hotel stays.</summary>
    public Guid? TaxCategoryId { get; set; }

    /// <summary>When true, expenses with a line in this category must name a project.</summary>
    public bool RequiresProject { get; set; }
}

public enum PayeeType
{
    Employee = 1,
    Vendor = 2,
}

/// <summary>
/// An expense (PRD section 20): either an employee's out-of-pocket spend, reimbursed or settled against an advance,
/// or a vendor bill paid directly.
/// </summary>
public sealed class Expense : ClaimDocument
{
    public PayeeType PayeeType { get; set; }
    public Guid? VendorId { get; set; }
    public Vendor? Vendor { get; set; }

    /// <summary>The vendor's own bill number, for vendor expenses.</summary>
    public string? BillNo { get; set; }
    public Guid? CostCenterId { get; set; }

    /// <summary>Advance this employee expense is to be settled against.</summary>
    public Guid? AdvanceId { get; set; }
    public SupplyType SupplyType { get; set; } = SupplyType.IntraState;

    public decimal TaxableTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal GrossTotal { get; set; }
    public decimal DeductionTotal { get; set; }

    /// <summary>Gross minus deductions: what is owed to the payee.</summary>
    public decimal NetTotal { get; set; }

    /// <summary>Sum of vendor payments made so far.</summary>
    public decimal PaidAmount { get; set; }
    public List<ExpenseLine> Lines { get; set; } = [];
    public List<VendorPayment> Payments { get; set; } = [];
    public List<ExpenseTaxLine> TaxLines { get; set; } = [];
}

public sealed class ExpenseLine : TenantEntity
{
    public Guid ExpenseId { get; set; }
    public int LineNo { get; set; }
    public Guid CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }
    public required string Description { get; set; }
    public DateOnly? SpentOn { get; set; }
    public decimal Amount { get; set; }
    public Guid? TaxCategoryId { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
}

public enum ExpenseTaxKind
{
    Addition = 1,
    Deduction = 2,
}

/// <summary>Tax or deduction as applied, with the rate copied.</summary>
public sealed class ExpenseTaxLine : TenantEntity
{
    public Guid ExpenseId { get; set; }
    public int LineNo { get; set; }
    public ExpenseTaxKind Kind { get; set; }
    public Guid TaxId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public decimal Rate { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>Travel request (PRD section 22) with its estimate; approval allows an advance to be raised against it.</summary>
public sealed class TravelRequest : ClaimDocument
{
    public required string Purpose { get; set; }
    public required string FromLocation { get; set; }
    public required string ToLocation { get; set; }
    public DateOnly DepartOn { get; set; }
    public DateOnly ReturnOn { get; set; }
    public decimal EstimatedCost { get; set; }
}

/// <summary>Money paid to an employee ahead of spending, later settled against their approved expenses.</summary>
public sealed class Advance : ClaimDocument
{
    public required string Purpose { get; set; }
    public decimal Amount { get; set; }
    public Guid? TravelRequestId { get; set; }
    public TravelRequest? TravelRequest { get; set; }
    public DateOnly? RequiredBy { get; set; }

    /// <summary>Approved expenses adjusted against the advance at settlement.</summary>
    public decimal SettledExpenses { get; set; }

    /// <summary>Unspent balance the employee returns.</summary>
    public decimal RefundAmount { get; set; }
    public string? RefundReference { get; set; }

    /// <summary>Expenses beyond the advance, paid through a reimbursement.</summary>
    public decimal AdditionalAmount { get; set; }
    public DateOnly? SettledOn { get; set; }
    public List<AdvanceSettlement> Settlements { get; set; } = [];
}

public sealed class AdvanceSettlement : TenantEntity
{
    public Guid AdvanceId { get; set; }
    public Guid ExpenseId { get; set; }
    public Expense? Expense { get; set; }
    public decimal AdjustedAmount { get; set; }
}

/// <summary>A claim to pay an employee: for an approved expense, or for the excess over an advance.</summary>
public sealed class Reimbursement : ClaimDocument
{
    public Guid? ExpenseId { get; set; }
    public Expense? Expense { get; set; }
    public Guid? AdvanceId { get; set; }
    public Advance? Advance { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>One payment against a vendor bill. A bill can be paid in several instalments.</summary>
public sealed class VendorPayment : TenantEntity
{
    public Guid ExpenseId { get; set; }
    public required string PaymentNo { get; set; }
    public DateOnly PaidOn { get; set; }
    public decimal Amount { get; set; }
    public PayoutMode Mode { get; set; }
    public string? Reference { get; set; }
}
