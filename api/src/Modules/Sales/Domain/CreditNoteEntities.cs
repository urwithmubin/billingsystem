using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Sales.Domain;

public enum CreditNoteStatus
{
    Draft = 1,
    Posted = 2,
    Cancelled = 3,
}

/// <summary>
/// A credit note against a posted invoice (goods returned, price corrected, service not delivered). It copies the
/// invoice's supply type, tax categories and deductions so the GST reversed matches the GST charged, and on posting
/// reduces the invoice's outstanding amount and releases value back to its PO.
/// </summary>
public sealed class CreditNote : TenantEntity
{
    public string? CreditNoteNo { get; set; }
    public DateOnly CreditNoteDate { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public Guid InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public Guid? ProjectId { get; set; }
    public required string Reason { get; set; }
    public SupplyType SupplyType { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal AdditionTotal { get; set; }
    public decimal GrossTotal { get; set; }
    public decimal DeductionTotal { get; set; }
    public decimal NetTotal { get; set; }
    public CreditNoteStatus Status { get; set; } = CreditNoteStatus.Draft;
    public DateTimeOffset? PostedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public List<CreditNoteLine> Lines { get; set; } = [];
    public List<CreditNoteTaxLine> TaxLines { get; set; } = [];
}

public sealed class CreditNoteLine : TenantEntity
{
    public Guid CreditNoteId { get; set; }
    public int LineNo { get; set; }

    /// <summary>The invoice line being credited.</summary>
    public int InvoiceLineNo { get; set; }
    public required string Description { get; set; }
    public string? HsnSac { get; set; }
    public decimal Quantity { get; set; }
    public decimal TaxableAmount { get; set; }
    public Guid? TaxCategoryId { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
}

public sealed class CreditNoteTaxLine : TenantEntity
{
    public Guid CreditNoteId { get; set; }
    public int LineNo { get; set; }
    public TaxLineKind Kind { get; set; }
    public Guid TaxId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public decimal Rate { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal Amount { get; set; }
}
