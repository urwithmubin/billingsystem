using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Core.Domain;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Masters.Domain;

namespace Platform.Modules.Finance.Persistence;

internal static class FinanceSchema
{
    public const string Name = "finance";
}

internal sealed class AccountGroupConfiguration : IEntityTypeConfiguration<AccountGroup>
{
    public void Configure(EntityTypeBuilder<AccountGroup> b)
    {
        b.ToTable("account_groups", FinanceSchema.Name);
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.SystemKey).HasMaxLength(40);
        b.HasOne<AccountGroup>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.SystemKey }).IsUnique();
    }
}

internal sealed class LedgerAccountConfiguration : IEntityTypeConfiguration<LedgerAccount>
{
    public void Configure(EntityTypeBuilder<LedgerAccount> b)
    {
        b.ToTable("accounts", FinanceSchema.Name);
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.SystemKey).HasMaxLength(40);
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.BankAccount).WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.SystemKey }).IsUnique();
        b.HasIndex(x => x.BankAccountId).IsUnique();
    }
}

internal sealed class PostingRuleConfiguration : IEntityTypeConfiguration<PostingRule>
{
    public void Configure(EntityTypeBuilder<PostingRule> b)
    {
        b.ToTable("posting_rules", FinanceSchema.Name);
        b.Property(x => x.Kind).HasMaxLength(30);
        b.Property(x => x.Key).HasMaxLength(60);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.Kind, x.Key, x.CompanyId }).IsUnique().AreNullsDistinct(false);
    }
}

internal sealed class JournalVoucherConfiguration : IEntityTypeConfiguration<JournalVoucher>
{
    public void Configure(EntityTypeBuilder<JournalVoucher> b)
    {
        b.ToTable("vouchers", FinanceSchema.Name);
        b.Property(x => x.VoucherNo).HasMaxLength(50);
        b.Property(x => x.Reference).HasMaxLength(100);
        b.Property(x => x.Narration).HasMaxLength(1000);
        b.Property(x => x.Total).HasPrecision(18, 2);
        b.Property(x => x.CreatedByName).HasMaxLength(200);
        b.Property(x => x.PostedByName).HasMaxLength(200);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.TenantId, x.VoucherNo }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.VoucherDate });
    }
}

internal sealed class JournalVoucherLineConfiguration : IEntityTypeConfiguration<JournalVoucherLine>
{
    public void Configure(EntityTypeBuilder<JournalVoucherLine> b)
    {
        b.ToTable("voucher_lines", FinanceSchema.Name, t =>
            t.HasCheckConstraint("ck_voucher_lines_one_side", "debit >= 0 AND credit >= 0 AND (debit = 0 OR credit = 0)"));
        b.Property(x => x.Debit).HasPrecision(18, 2);
        b.Property(x => x.Credit).HasPrecision(18, 2);
        b.Property(x => x.Narration).HasMaxLength(500);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.PartyId);
    }
}

internal sealed class BankClearanceConfiguration : IEntityTypeConfiguration<BankClearance>
{
    public void Configure(EntityTypeBuilder<BankClearance> b)
    {
        b.ToTable("bank_clearances", FinanceSchema.Name);
        b.Property(x => x.SourceType).HasMaxLength(30);
        b.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.TenantId, x.AccountId, x.SourceType, x.SourceId }).IsUnique();
    }
}
