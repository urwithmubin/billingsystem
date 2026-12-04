using Platform.SharedKernel.Domain;

namespace Platform.Modules.Sales.Domain;

/// <summary>How often a recurring invoice repeats; the value is the number of months.</summary>
public enum RecurrenceFrequency
{
    Monthly = 1,
    Quarterly = 3,
    HalfYearly = 6,
    Yearly = 12,
}

/// <summary>
/// Raises a draft invoice on a schedule (PRD section 30: recurring invoice generation), copied from an existing
/// invoice: same company, customer, order, project, lines, taxes and deductions, dated on the run date.
/// Drafts are not submitted automatically; the owner is e-mailed to review and submit. Runs as the owner, so their
/// company access applies. If a run fails (say the customer was deactivated) the schedule pauses and the owner is told.
/// </summary>
public sealed class RecurringInvoice : TenantEntity
{
    public required string Name { get; set; }
    public Guid SourceInvoiceId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public Guid? ProjectId { get; set; }

    /// <summary>Net amount of the source invoice, for the list; each run recalculates with current tax rates.</summary>
    public decimal Amount { get; set; }

    /// <summary>The invoice request (JSON) each run starts from.</summary>
    public required string TemplateJson { get; set; }
    public RecurrenceFrequency Frequency { get; set; } = RecurrenceFrequency.Monthly;
    public DateOnly StartOn { get; set; }
    public DateOnly NextRunOn { get; set; }
    public DateOnly? EndOn { get; set; }
    public int DueInDays { get; set; }
    public Guid OwnerUserId { get; set; }
    public string OwnerName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int GeneratedCount { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public Guid? LastInvoiceId { get; set; }
    public string? LastError { get; set; }

    /// <summary>Run dates follow the start date's day of month (the 31st becomes the month's last day).</summary>
    public DateOnly RunDate(int occurrence) => StartOn.AddMonths((int)Frequency * occurrence);
}
