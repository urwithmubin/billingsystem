using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Core.Numbering;

/// <summary>
/// Pattern for one document type, optionally specific to a company. Tokens: {FY} {COMPANY} {BRANCH} {PROJECT}
/// {CUSTOMER} {YYYY} {YY} {MM} {SEQ}. The sequence restarts whenever the text around {SEQ} changes, so
/// INV/{FY}/{BRANCH}/{SEQ} counts separately per financial year and branch.
/// </summary>
public sealed class NumberingRule : TenantEntity
{
    public required string DocumentType { get; set; }
    public required string Name { get; set; }
    public Guid? CompanyId { get; set; }
    public required string Pattern { get; set; }
    public int MinDigits { get; set; } = 5;
}

/// <summary>Last number issued per rule and scope (the pattern rendered without {SEQ}).</summary>
public sealed class NumberingSequence : TenantEntity
{
    public Guid RuleId { get; set; }
    public required string ScopeKey { get; set; }
    public long LastValue { get; set; }
}

public static class NumberingDefaults
{
    public static IReadOnlyList<(string DocumentType, string Name, string Pattern)> Rules { get; } =
    [
        (DocumentTypes.Invoice, "Sales invoice", "INV/{FY}/{BRANCH}/{SEQ}"),
        (DocumentTypes.Quote, "Quote", "QT/{FY}/{SEQ}"),
        (DocumentTypes.SalesOrder, "Sales order", "SO/{FY}/{SEQ}"),
        (DocumentTypes.DeliveryChallan, "Delivery challan", "DC/{FY}/{SEQ}"),
        (DocumentTypes.Receipt, "Receipt", "REC/{FY}/{BRANCH}/{SEQ}"),
        (DocumentTypes.CreditNote, "Credit note", "CN/{FY}/{BRANCH}/{SEQ}"),
        (DocumentTypes.VendorPayment, "Vendor payment", "VP/{FY}/{SEQ}"),
        (DocumentTypes.Expense, "Expense", "EXP/{FY}/{SEQ}"),
        (DocumentTypes.CustomerPo, "Customer purchase order", "PO/{FY}/{CUSTOMER}/{SEQ}"),
        (DocumentTypes.WorkOrder, "Work order", "WO/{FY}/{CUSTOMER}/{SEQ}"),
        (DocumentTypes.StockReceipt, "Material receipt (GRN)", "GRN/{FY}/{SEQ}"),
        (DocumentTypes.StockIssue, "Material issue", "ISS/{FY}/{SEQ}"),
        (DocumentTypes.StockTransfer, "Stock transfer", "TRF/{FY}/{SEQ}"),
        (DocumentTypes.StockReturn, "Material return", "RTN/{FY}/{SEQ}"),
        (DocumentTypes.StockAdjustment, "Stock adjustment", "ADJ/{FY}/{SEQ}"),
        (DocumentTypes.TravelRequest, "Travel request", "TRV/{FY}/{SEQ}"),
        (DocumentTypes.Advance, "Employee advance", "ADV/{FY}/{SEQ}"),
        (DocumentTypes.Reimbursement, "Reimbursement", "RMB/{FY}/{SEQ}"),
        (DocumentTypes.VendorBill, "Vendor bill", "VB/{FY}/{SEQ}"),
        (DocumentTypes.JournalVoucher, "Journal voucher", "JV/{FY}/{SEQ}"),
        (DocumentTypes.PaymentVoucher, "Payment voucher", "PV/{FY}/{SEQ}"),
        (DocumentTypes.ReceiptVoucher, "Receipt voucher", "RV/{FY}/{SEQ}"),
        (DocumentTypes.ContraVoucher, "Contra voucher", "CV/{FY}/{SEQ}"),
        (DocumentTypes.OpeningVoucher, "Opening balance voucher", "OB/{FY}/{SEQ}"),
    ];
}

public static partial class NumberPattern
{
    public static readonly string[] Tokens = ["{FY}", "{COMPANY}", "{BRANCH}", "{PROJECT}", "{CUSTOMER}", "{YYYY}", "{YY}", "{MM}", "{SEQ}"];

    [GeneratedRegex(@"\{[A-Z]+\}")]
    private static partial Regex TokenRegex();

    public static IEnumerable<string> Validate(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            yield return "Required.";
            yield break;
        }

        if (pattern.Split("{SEQ}").Length != 2)
        {
            yield return "Must contain {SEQ} exactly once.";
        }

        foreach (Match token in TokenRegex().Matches(pattern))
        {
            if (!Tokens.Contains(token.Value))
            {
                yield return $"Unknown token {token.Value}.";
            }
        }
    }

    /// <summary>
    /// Renders every token except {SEQ}; the result is the sequence scope. A token with no value (no branch on the
    /// document) is dropped with its separator, so INV/{FY}/{BRANCH}/{SEQ} gives INV/2026-27/00001, not INV/2026-27//00001.
    /// </summary>
    public static string RenderScope(string pattern, NumberingContext c) => System.Text.RegularExpressions.Regex.Replace(Substitute(pattern, c), "([/\\-_.])\\1+", "$1");

    private static string Substitute(string pattern, NumberingContext c) => pattern
        .Replace("{FY}", c.FinancialYearCode ?? c.Date.Year.ToString())
        .Replace("{COMPANY}", c.CompanyCode ?? "")
        .Replace("{BRANCH}", c.BranchCode ?? "")
        .Replace("{PROJECT}", c.ProjectCode ?? "")
        .Replace("{CUSTOMER}", c.CustomerCode ?? "")
        .Replace("{YYYY}", c.Date.ToString("yyyy"))
        .Replace("{YY}", c.Date.ToString("yy"))
        .Replace("{MM}", c.Date.ToString("MM"));

    public static string Format(string scope, long value, int minDigits) => scope.Replace("{SEQ}", value.ToString().PadLeft(minDigits, '0'));
}

public sealed class NumberGenerator(PlatformDbContext db, ITenantContext tenant) : INumberGenerator
{
    public async Task<string> NextAsync(string documentType, NumberingContext context, CancellationToken ct = default)
    {
        var rules = await db.Set<NumberingRule>().AsNoTracking()
            .Where(r => r.DocumentType == documentType && (r.CompanyId == null || r.CompanyId == context.CompanyId))
            .ToListAsync(ct);
        var rule = rules.OrderByDescending(r => r.CompanyId.HasValue).FirstOrDefault() ?? await AddDefaultRuleAsync(documentType, ct);

        var scope = NumberPattern.RenderScope(rule.Pattern, context);

        // Atomic upsert: the row lock is held until the caller's transaction commits, so concurrent
        // callers queue on it and each gets the next value. A rollback releases the number.
        var value = await db.Database.SqlQuery<long>($"""
            INSERT INTO system.numbering_sequences (id, tenant_id, rule_id, scope_key, last_value, created_at)
            VALUES ({Guid.CreateVersion7()}, {tenant.TenantId}, {rule.Id}, {scope}, 1, now())
            ON CONFLICT (rule_id, scope_key) DO UPDATE SET last_value = numbering_sequences.last_value + 1, updated_at = now()
            RETURNING last_value AS "Value"
            """).ToListAsync(ct);

        return NumberPattern.Format(scope, value.Single(), rule.MinDigits);
    }

    /// <summary>Tenants created before a document type existed get its standard rule the first time it is numbered.</summary>
    private async Task<NumberingRule> AddDefaultRuleAsync(string documentType, CancellationToken ct)
    {
        var standard = NumberingDefaults.Rules.FirstOrDefault(r => r.DocumentType == documentType);
        if (standard.DocumentType is null) throw new InvalidOperationException($"No numbering rule for document type {documentType}.");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO system.numbering_rules (id, tenant_id, document_type, name, pattern, min_digits, created_at)
            VALUES ({Guid.CreateVersion7()}, {tenant.TenantId}, {documentType}, {standard.Name}, {standard.Pattern}, 5, now())
            ON CONFLICT DO NOTHING
            """, ct);
        return await db.Set<NumberingRule>().AsNoTracking().SingleAsync(r => r.DocumentType == documentType && r.CompanyId == null, ct);
    }
}

internal sealed class NumberingRuleConfiguration : IEntityTypeConfiguration<NumberingRule>
{
    public void Configure(EntityTypeBuilder<NumberingRule> b)
    {
        b.ToTable("numbering_rules", "system", t => t.HasCheckConstraint("ck_numbering_rules_min_digits", "min_digits BETWEEN 1 AND 12"));
        b.Property(x => x.DocumentType).HasMaxLength(20);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Pattern).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.DocumentType, x.CompanyId }).IsUnique().AreNullsDistinct(false);
    }
}

internal sealed class NumberingSequenceConfiguration : IEntityTypeConfiguration<NumberingSequence>
{
    public void Configure(EntityTypeBuilder<NumberingSequence> b)
    {
        b.ToTable("numbering_sequences", "system");
        b.Property(x => x.ScopeKey).HasMaxLength(150);
        b.HasOne<NumberingRule>().WithMany().HasForeignKey(x => x.RuleId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.RuleId, x.ScopeKey }).IsUnique();
    }
}
