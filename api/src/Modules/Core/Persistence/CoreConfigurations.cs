using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Core.Domain;

namespace Platform.Modules.Core.Persistence;

internal static class CoreSchema
{
    public const string Name = "core";
}

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.ToTable("tenants", CoreSchema.Name);
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(200);
        b.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class CurrencyConfiguration : IEntityTypeConfiguration<Currency>
{
    public void Configure(EntityTypeBuilder<Currency> b)
    {
        b.ToTable("currencies", CoreSchema.Name);
        b.Property(x => x.Code).HasMaxLength(3).IsFixedLength();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Symbol).HasMaxLength(8);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(
            Seed("00000000-0000-7000-8000-000000000356", "INR", "Indian Rupee", "₹"),
            Seed("00000000-0000-7000-8000-000000000840", "USD", "US Dollar", "$"),
            Seed("00000000-0000-7000-8000-000000000978", "EUR", "Euro", "€"),
            Seed("00000000-0000-7000-8000-000000000826", "GBP", "Pound Sterling", "£"),
            Seed("00000000-0000-7000-8000-000000000784", "AED", "UAE Dirham", "AED"),
            Seed("00000000-0000-7000-8000-000000000682", "SAR", "Saudi Riyal", "SAR"),
            Seed("00000000-0000-7000-8000-000000000702", "SGD", "Singapore Dollar", "S$"));
    }

    private static Currency Seed(string id, string code, string name, string symbol) =>
        new() { Id = Guid.Parse(id), Code = code, Name = name, Symbol = symbol, DecimalPlaces = 2 };
}

internal sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> b)
    {
        b.ToTable("companies", CoreSchema.Name);
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.LegalName).HasMaxLength(200);
        b.Property(x => x.TradeName).HasMaxLength(200);
        b.Property(x => x.TaxRegistrationNo).HasMaxLength(30);
        b.Property(x => x.Pan).HasMaxLength(20);
        b.Property(x => x.TimeZone).HasMaxLength(64);
        b.Property(x => x.DateFormat).HasMaxLength(20);
        b.Property(x => x.Email).HasMaxLength(254);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.InvoiceFooter).HasMaxLength(2000);
        b.OwnsOne(x => x.Address, AddressMapping.Map);
        b.Navigation(x => x.Address).IsRequired();
        b.HasOne(x => x.BaseCurrency).WithMany().HasForeignKey(x => x.BaseCurrencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }
}

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> b)
    {
        b.ToTable("branches", CoreSchema.Name);
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.TaxRegistrationNo).HasMaxLength(30);
        b.OwnsOne(x => x.Address, AddressMapping.Map);
        b.Navigation(x => x.Address).IsRequired();
        b.HasOne(x => x.Company).WithMany(c => c.Branches).HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.CompanyId, x.Code }).IsUnique();
    }
}

internal sealed class CompanyBankAccountConfiguration : IEntityTypeConfiguration<CompanyBankAccount>
{
    public void Configure(EntityTypeBuilder<CompanyBankAccount> b)
    {
        b.ToTable("company_bank_accounts", CoreSchema.Name);
        b.Property(x => x.BankName).HasMaxLength(100);
        b.Property(x => x.BranchName).HasMaxLength(100);
        b.Property(x => x.AccountName).HasMaxLength(200);
        b.Property(x => x.AccountNo).HasMaxLength(40);
        b.Property(x => x.Ifsc).HasMaxLength(20);
        b.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.CompanyId, x.AccountNo }).IsUnique();
    }
}

internal sealed class FinancialYearConfiguration : IEntityTypeConfiguration<FinancialYear>
{
    public void Configure(EntityTypeBuilder<FinancialYear> b)
    {
        b.ToTable("financial_years", CoreSchema.Name, t =>
            t.HasCheckConstraint("ck_financial_years_dates", "end_date > start_date"));
        b.Property(x => x.Code).HasMaxLength(20);
        b.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.CompanyId, x.Code }).IsUnique();
    }
}

internal static class AddressMapping
{
    public static void Map<TOwner>(OwnedNavigationBuilder<TOwner, Address> a) where TOwner : class
    {
        a.Property(x => x.Line1).HasColumnName("address_line1").HasMaxLength(200);
        a.Property(x => x.Line2).HasColumnName("address_line2").HasMaxLength(200);
        a.Property(x => x.City).HasColumnName("city").HasMaxLength(100);
        a.Property(x => x.State).HasColumnName("state").HasMaxLength(100);
        a.Property(x => x.PostalCode).HasColumnName("postal_code").HasMaxLength(20);
        a.Property(x => x.Country).HasColumnName("country").HasMaxLength(2);
    }
}
