using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Reports.Accounting;

/// <summary>
/// Which ledger in the accounting package (Tally, an ERP, …) a platform record posts to (PRD section 31). Mapped per
/// record: customers, vendors, employees, taxes, expense categories and payment modes, plus a few fixed ledgers
/// such as sales. Projects map to a cost centre. Nothing here is specific to one accounting package.
/// </summary>
public sealed class AccountingMapping : TenantEntity
{
    /// <summary>One of <see cref="MappingTypes"/>.</summary>
    public required string Type { get; set; }

    /// <summary>The record's id, or a fixed key such as "Cash" or "sales".</summary>
    public required string Key { get; set; }
    public required string Ledger { get; set; }
}

public static class MappingTypes
{
    public const string Customer = "customer";
    public const string Vendor = "vendor";
    public const string Employee = "employee";
    public const string Tax = "tax";
    public const string ExpenseCategory = "expense-category";
    public const string PaymentMode = "payment-mode";
    public const string Project = "project";
    public const string General = "general";

    /// <summary>An account of our own chart, for vouchers entered by hand.</summary>
    public const string Account = "account";

    public static readonly string[] All = [Customer, Vendor, Employee, Tax, ExpenseCategory, PaymentMode, Project, General, Account];
}

/// <summary>A batch of documents handed to the accounting system. Each document is exported once.</summary>
public sealed class AccountingExport : TenantEntity
{
    public required string ExportNo { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string CreatedByName { get; set; } = "";
    public int Documents { get; set; }
    public decimal TotalDebit { get; set; }
}

/// <summary>
/// Trace from a source document to its export batch and the accounting system's own voucher reference,
/// so every posting can be followed both ways.
/// </summary>
[NotAudited]
public sealed class AccountingEntry : TenantEntity
{
    public Guid ExportId { get; set; }
    public required string SourceType { get; set; }
    public Guid SourceId { get; set; }
    public required string DocumentNo { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }

    /// <summary>The voucher exactly as exported (JSON), so the file can be downloaded again unchanged.</summary>
    public required string VoucherJson { get; set; }
    public string? ExternalReference { get; set; }
    public DateTimeOffset? ReferencedAt { get; set; }
}

internal sealed class AccountingMappingConfiguration : IEntityTypeConfiguration<AccountingMapping>
{
    public void Configure(EntityTypeBuilder<AccountingMapping> b)
    {
        b.ToTable("mappings", "accounting");
        b.Property(x => x.Type).HasMaxLength(30);
        b.Property(x => x.Key).HasMaxLength(60);
        b.Property(x => x.Ledger).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Type, x.Key }).IsUnique();
    }
}

internal sealed class AccountingExportConfiguration : IEntityTypeConfiguration<AccountingExport>
{
    public void Configure(EntityTypeBuilder<AccountingExport> b)
    {
        b.ToTable("exports", "accounting");
        b.Property(x => x.ExportNo).HasMaxLength(30);
        b.Property(x => x.CreatedByName).HasMaxLength(200);
        b.Property(x => x.TotalDebit).HasPrecision(18, 2);
        b.HasIndex(x => new { x.TenantId, x.ExportNo }).IsUnique();
    }
}

internal sealed class AccountingEntryConfiguration : IEntityTypeConfiguration<AccountingEntry>
{
    public void Configure(EntityTypeBuilder<AccountingEntry> b)
    {
        b.ToTable("entries", "accounting");
        b.Property(x => x.SourceType).HasMaxLength(30);
        b.Property(x => x.DocumentNo).HasMaxLength(50);
        b.Property(x => x.ExternalReference).HasMaxLength(100);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.VoucherJson).HasColumnType("jsonb");
        b.HasIndex(x => new { x.TenantId, x.SourceType, x.SourceId }).IsUnique();
        b.HasIndex(x => x.ExportId);
        b.HasOne<AccountingExport>().WithMany().HasForeignKey(x => x.ExportId).OnDelete(DeleteBehavior.Cascade);
    }
}
