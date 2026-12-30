namespace Platform.SharedKernel.Numbering;

/// <summary>Values that may appear in a numbering pattern. Unused values are ignored.</summary>
public sealed record NumberingContext(
    DateOnly Date,
    Guid? CompanyId = null,
    string? CompanyCode = null,
    string? BranchCode = null,
    string? FinancialYearCode = null,
    string? ProjectCode = null,
    string? CustomerCode = null);

/// <summary>
/// Issues human-readable document numbers such as INV/2026-27/HO/00001. Numbers are allocated inside the
/// caller's transaction, so a rolled-back save does not consume a number and concurrent saves never collide.
/// </summary>
public interface INumberGenerator
{
    Task<string> NextAsync(string documentType, NumberingContext context, CancellationToken ct = default);
}

public static class DocumentTypes
{
    public const string Invoice = "INV";
    public const string Receipt = "REC";
    public const string Expense = "EXP";
    public const string CustomerPo = "PO";
    public const string WorkOrder = "WO";
    public const string StockReceipt = "GRN";
    public const string StockIssue = "ISS";
    public const string StockTransfer = "TRF";
    public const string StockReturn = "RTN";
    public const string StockAdjustment = "ADJ";
    public const string TravelRequest = "TRV";
    public const string Advance = "ADV";
    public const string Reimbursement = "RMB";
    public const string VendorBill = "VB";
    public const string CreditNote = "CN";
    public const string VendorPayment = "VP";
    public const string JournalVoucher = "JV";
    public const string PaymentVoucher = "PV";
    public const string ReceiptVoucher = "RV";
    public const string ContraVoucher = "CV";
    public const string OpeningVoucher = "OB";
    public const string Quote = "QT";
    public const string SalesOrder = "SO";
    public const string DeliveryChallan = "DC";
}
