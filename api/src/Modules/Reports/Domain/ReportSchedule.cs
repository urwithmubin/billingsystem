using Platform.SharedKernel.Domain;

namespace Platform.Modules.Reports.Domain;

public enum ReportFrequency
{
    /// <summary>Every day, covering the previous day.</summary>
    Daily = 1,

    /// <summary>Every Monday, covering the previous Monday to Sunday.</summary>
    Weekly = 2,

    /// <summary>On the 1st, covering the previous calendar month.</summary>
    Monthly = 3,
}

/// <summary>
/// E-mails a report as an Excel or CSV attachment on a schedule (PRD section 30: scheduled report delivery).
/// The report runs as the owner through the same endpoint and permission checks as a download, so it never shows
/// more than the owner could see.
/// </summary>
public sealed class ReportSchedule : TenantEntity
{
    public required string Name { get; set; }

    /// <summary>Key from <c>ReportCatalog</c>, e.g. "invoice-register".</summary>
    public required string Report { get; set; }
    public string Format { get; set; } = "xlsx";
    public ReportFrequency Frequency { get; set; } = ReportFrequency.Monthly;
    public List<string> Recipients { get; set; } = [];
    public DateOnly NextRunOn { get; set; }
    public Guid OwnerUserId { get; set; }
    public string OwnerName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastRunAt { get; set; }
    public string? LastError { get; set; }
    public int SentCount { get; set; }
}
