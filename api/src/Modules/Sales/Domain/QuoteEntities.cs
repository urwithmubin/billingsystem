using Platform.SharedKernel.Domain;

namespace Platform.Modules.Sales.Domain;

public enum QuoteStatus
{
    Draft = 1,
    Sent = 2,
    Accepted = 3,
    Declined = 4,

    /// <summary>A sales order was made from it.</summary>
    Ordered = 5,

    /// <summary>An invoice was made from it.</summary>
    Invoiced = 6,

    /// <summary>Never stored: a sent quote past its valid-until date is reported as expired.</summary>
    Expired = 7,
}

/// <summary>A price offer to a customer. It has no effect on accounts or stock until an order or invoice is made from it.</summary>
public sealed class Quote : SalesDocument
{
    public string QuoteNo { get; set; } = "";
    public DateOnly QuoteDate { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public string? ReferenceNo { get; set; }
    public string? Subject { get; set; }
    public QuoteStatus Status { get; set; } = QuoteStatus.Draft;
    public DateTimeOffset? EmailedAt { get; set; }
    public string? DeclineReason { get; set; }

    /// <summary>Values of the tenant's own fields, by <see cref="QuoteCustomField"/> id.</summary>
    public Dictionary<string, string> CustomFields { get; set; } = [];
    public List<QuoteLine> Lines { get; set; } = [];
    public List<QuoteTax> TaxLines { get; set; } = [];
}

public sealed class QuoteLine : SalesDocumentLine;

public sealed class QuoteTax : SalesDocumentTax;

/// <summary>Defaults for new quotes; one row per tenant, made on the first save.</summary>
public sealed class QuotePreferences : TenantEntity
{
    public int ValidityDays { get; set; } = 30;
    public string? Terms { get; set; }
    public string? Remarks { get; set; }
}

public enum CustomFieldType
{
    Text = 1,
    Number = 2,
    Date = 3,
    YesNo = 4,
    Choice = 5,
}

/// <summary>A field the tenant added to its quotes.</summary>
public sealed class QuoteCustomField : TenantEntity
{
    public string Label { get; set; } = "";
    public CustomFieldType Type { get; set; } = CustomFieldType.Text;
    public List<string> Choices { get; set; } = [];
    public bool Required { get; set; }
    public bool ShowInList { get; set; }
    public bool ShowInPrint { get; set; }
    public bool IsActive { get; set; } = true;
    public int Sequence { get; set; }
}
