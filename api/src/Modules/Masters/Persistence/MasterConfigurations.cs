using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;

namespace Platform.Modules.Masters.Persistence;

internal static class Map
{
    public const string Master = "master";

    public static void Coded<T>(EntityTypeBuilder<T> b, string table, string schema = Master) where T : MasterEntity
    {
        b.ToTable(table, schema);
        b.Property(x => x.Code).HasMaxLength(30);
        b.HasIndex(nameof(MasterEntity.TenantId), nameof(MasterEntity.Code)).IsUnique();
    }

    public static void Address<TOwner>(OwnedNavigationBuilder<TOwner, Address> a, string prefix) where TOwner : class
    {
        a.Property(x => x.Line1).HasColumnName($"{prefix}line1").HasMaxLength(200);
        a.Property(x => x.Line2).HasColumnName($"{prefix}line2").HasMaxLength(200);
        a.Property(x => x.City).HasColumnName($"{prefix}city").HasMaxLength(100);
        a.Property(x => x.State).HasColumnName($"{prefix}state").HasMaxLength(100);
        a.Property(x => x.PostalCode).HasColumnName($"{prefix}postal_code").HasMaxLength(20);
        a.Property(x => x.Country).HasColumnName($"{prefix}country").HasMaxLength(2);
    }
}

internal sealed class UomConfiguration : IEntityTypeConfiguration<Uom>
{
    public void Configure(EntityTypeBuilder<Uom> b)
    {
        Map.Coded(b, "uoms");
        b.Property(x => x.Name).HasMaxLength(100);
    }
}

internal sealed class UomConversionConfiguration : IEntityTypeConfiguration<UomConversion>
{
    public void Configure(EntityTypeBuilder<UomConversion> b)
    {
        b.ToTable("uom_conversions", Map.Master, t =>
        {
            t.HasCheckConstraint("ck_uom_conversions_factor", "factor > 0");
            t.HasCheckConstraint("ck_uom_conversions_distinct", "from_uom_id <> to_uom_id");
        });
        b.Property(x => x.Factor).HasPrecision(18, 6);
        b.HasOne(x => x.FromUom).WithMany().HasForeignKey(x => x.FromUomId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ToUom).WithMany().HasForeignKey(x => x.ToUomId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Material>().WithMany().HasForeignKey(x => x.MaterialId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.TenantId, x.MaterialId, x.FromUomId, x.ToUomId }).IsUnique().AreNullsDistinct(false);
    }
}

internal sealed class TaxAdditionConfiguration : IEntityTypeConfiguration<TaxAddition>
{
    public void Configure(EntityTypeBuilder<TaxAddition> b)
    {
        Map.Coded(b, "tax_additions");
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Rate).HasPrecision(9, 4);
        b.ToTable(t => t.HasCheckConstraint("ck_tax_additions_rate", "rate >= 0 AND rate <= 100"));
    }
}

internal sealed class TaxDeductionConfiguration : IEntityTypeConfiguration<TaxDeduction>
{
    public void Configure(EntityTypeBuilder<TaxDeduction> b)
    {
        Map.Coded(b, "tax_deductions");
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Section).HasMaxLength(30);
        b.Property(x => x.Rate).HasPrecision(9, 4);
        b.ToTable(t => t.HasCheckConstraint("ck_tax_deductions_rate", "rate >= 0 AND rate <= 100"));
    }
}

internal sealed class TaxCategoryConfiguration : IEntityTypeConfiguration<TaxCategory>
{
    public void Configure(EntityTypeBuilder<TaxCategory> b)
    {
        Map.Coded(b, "tax_categories");
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasMany(x => x.Components).WithOne().HasForeignKey(x => x.TaxCategoryId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TaxCategoryComponentConfiguration : IEntityTypeConfiguration<TaxCategoryComponent>
{
    public void Configure(EntityTypeBuilder<TaxCategoryComponent> b)
    {
        b.ToTable("tax_category_components", Map.Master);
        b.HasOne(x => x.TaxAddition).WithMany().HasForeignKey(x => x.TaxAdditionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TaxCategoryId, x.TaxAdditionId, x.SupplyType }).IsUnique();
    }
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        Map.Coded(b, "customers");
        b.Property(x => x.LegalName).HasMaxLength(200);
        b.Property(x => x.TradeName).HasMaxLength(200);
        b.Property(x => x.Category).HasMaxLength(50);
        b.Property(x => x.TaxRegistrationNo).HasMaxLength(30);
        b.Property(x => x.Pan).HasMaxLength(20);
        b.Property(x => x.ContactName).HasMaxLength(100);
        b.Property(x => x.Email).HasMaxLength(254);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.CreditLimit).HasPrecision(18, 2);
        b.OwnsOne(x => x.BillingAddress, a => Map.Address(a, "billing_"));
        b.OwnsOne(x => x.ShippingAddress, a => Map.Address(a, "shipping_"));
        b.Navigation(x => x.BillingAddress).IsRequired();
        b.Navigation(x => x.ShippingAddress).IsRequired();
        b.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<TaxDeduction>().WithMany().HasForeignKey(x => x.DefaultTaxDeductionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VendorConfiguration : IEntityTypeConfiguration<Vendor>
{
    public void Configure(EntityTypeBuilder<Vendor> b)
    {
        Map.Coded(b, "vendors");
        b.Property(x => x.LegalName).HasMaxLength(200);
        b.Property(x => x.TradeName).HasMaxLength(200);
        b.Property(x => x.TaxRegistrationNo).HasMaxLength(30);
        b.Property(x => x.Pan).HasMaxLength(20);
        b.Property(x => x.ContactName).HasMaxLength(100);
        b.Property(x => x.Email).HasMaxLength(254);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.BankAccountName).HasMaxLength(200);
        b.Property(x => x.BankAccountNo).HasMaxLength(40);
        b.Property(x => x.BankIfsc).HasMaxLength(20);
        b.Property(x => x.BankName).HasMaxLength(100);
        b.OwnsOne(x => x.Address, a => Map.Address(a, "address_"));
        b.Navigation(x => x.Address).IsRequired();
        b.HasMany(x => x.Documents).WithOne().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<TaxDeduction>().WithMany().HasForeignKey(x => x.DefaultTaxDeductionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VendorDocumentConfiguration : IEntityTypeConfiguration<VendorDocument>
{
    public void Configure(EntityTypeBuilder<VendorDocument> b)
    {
        b.ToTable("vendor_documents", Map.Master);
        b.Property(x => x.DocumentType).HasMaxLength(50);
        b.Property(x => x.DocumentNo).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.ExpiryDate });
    }
}

internal sealed class MaterialTypeConfiguration : IEntityTypeConfiguration<MaterialType>
{
    public void Configure(EntityTypeBuilder<MaterialType> b)
    {
        Map.Coded(b, "material_types");
        b.Property(x => x.Name).HasMaxLength(100);
    }
}

internal sealed class MaterialSubtypeConfiguration : IEntityTypeConfiguration<MaterialSubtype>
{
    public void Configure(EntityTypeBuilder<MaterialSubtype> b)
    {
        Map.Coded(b, "material_subtypes");
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasOne(x => x.MaterialType).WithMany().HasForeignKey(x => x.MaterialTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MaterialConfiguration : IEntityTypeConfiguration<Material>
{
    public void Configure(EntityTypeBuilder<Material> b)
    {
        Map.Coded(b, "materials");
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(1000);
        b.Property(x => x.HsnCode).HasMaxLength(10);
        b.Property(x => x.ReorderLevel).HasPrecision(18, 4);
        b.Property(x => x.StandardRate).HasPrecision(18, 4);
        b.HasOne(x => x.MaterialSubtype).WithMany().HasForeignKey(x => x.MaterialSubtypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.BaseUom).WithMany().HasForeignKey(x => x.BaseUomId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TaxCategory).WithMany().HasForeignKey(x => x.TaxCategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Brands).WithOne().HasForeignKey(x => x.MaterialId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class BrandConfiguration : IEntityTypeConfiguration<Brand>
{
    public void Configure(EntityTypeBuilder<Brand> b)
    {
        Map.Coded(b, "brands");
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Manufacturer).HasMaxLength(200);
        b.Property(x => x.Country).HasMaxLength(2);
    }
}

internal sealed class MaterialBrandConfiguration : IEntityTypeConfiguration<MaterialBrand>
{
    public void Configure(EntityTypeBuilder<MaterialBrand> b)
    {
        b.ToTable("material_brands", Map.Master);
        b.HasOne(x => x.Brand).WithMany().HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.MaterialId, x.BrandId }).IsUnique();
    }
}

internal sealed class ServiceCategoryConfiguration : IEntityTypeConfiguration<ServiceCategory>
{
    public void Configure(EntityTypeBuilder<ServiceCategory> b)
    {
        Map.Coded(b, "service_categories");
        b.Property(x => x.Name).HasMaxLength(100);
    }
}

internal sealed class ServiceSubcategoryConfiguration : IEntityTypeConfiguration<ServiceSubcategory>
{
    public void Configure(EntityTypeBuilder<ServiceSubcategory> b)
    {
        Map.Coded(b, "service_subcategories");
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasOne(x => x.ServiceCategory).WithMany().HasForeignKey(x => x.ServiceCategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ServiceConfiguration : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> b)
    {
        Map.Coded(b, "services");
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(1000);
        b.Property(x => x.SacCode).HasMaxLength(10);
        b.Property(x => x.StandardRate).HasPrecision(18, 4);
        b.HasOne(x => x.ServiceSubcategory).WithMany().HasForeignKey(x => x.ServiceSubcategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.DefaultUom).WithMany().HasForeignKey(x => x.DefaultUomId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TaxCategory).WithMany().HasForeignKey(x => x.TaxCategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CostCenterConfiguration : IEntityTypeConfiguration<CostCenter>
{
    public void Configure(EntityTypeBuilder<CostCenter> b)
    {
        Map.Coded(b, "cost_centers", "project");
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Department).HasMaxLength(100);
    }
}

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> b)
    {
        Map.Coded(b, "projects", "project");
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Department).HasMaxLength(100);
        b.Property(x => x.BudgetAmount).HasPrecision(18, 2);
        b.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.CostCenter).WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.CompanyId, x.ProjectStatus });
        b.ToTable(t => t.HasCheckConstraint("ck_projects_dates", "end_date IS NULL OR start_date IS NULL OR end_date >= start_date"));
    }
}
