using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Store.Domain;

namespace Platform.Modules.Store.Persistence;

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> b)
    {
        b.ToTable("stores", "store");
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Address).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Locations).WithOne().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StoreLocationConfiguration : IEntityTypeConfiguration<StoreLocation>
{
    public void Configure(EntityTypeBuilder<StoreLocation> b)
    {
        b.ToTable("store_locations", "store");
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasIndex(x => new { x.WarehouseId, x.Code }).IsUnique();
    }
}

internal sealed class StockDocumentConfiguration : IEntityTypeConfiguration<StockDocument>
{
    public void Configure(EntityTypeBuilder<StockDocument> b)
    {
        b.ToTable("stock_documents", "store");
        b.Property(x => x.DocumentNo).HasMaxLength(50);
        b.Property(x => x.ReferenceNo).HasMaxLength(50);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.DocumentNo }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.DocumentType, x.Status, x.DocumentDate });
        b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ToWarehouse).WithMany().HasForeignKey(x => x.ToWarehouseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Vendor).WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StockDocumentLineConfiguration : IEntityTypeConfiguration<StockDocumentLine>
{
    public void Configure(EntityTypeBuilder<StockDocumentLine> b)
    {
        b.ToTable("stock_document_lines", "store");
        b.Property(x => x.Quantity).HasPrecision(18, 6);
        b.Property(x => x.BaseQuantity).HasPrecision(18, 6);
        b.Property(x => x.UnitCost).HasPrecision(18, 4);
        b.Property(x => x.BatchNo).HasMaxLength(50);
        b.Property(x => x.Remarks).HasMaxLength(500);
        b.HasOne(x => x.Material).WithMany().HasForeignKey(x => x.MaterialId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Uom).WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Brand>().WithMany().HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StoreLocation>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StoreLocation>().WithMany().HasForeignKey(x => x.ToLocationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> b)
    {
        b.ToTable("stock_movements", "store");
        b.Property(x => x.Quantity).HasPrecision(18, 6);
        b.Property(x => x.UnitCost).HasPrecision(18, 4);
        b.Property(x => x.Value).HasPrecision(18, 2);
        b.Property(x => x.BalanceAfter).HasPrecision(18, 6);
        b.Property(x => x.BatchNo).HasMaxLength(50);
        b.Property(x => x.SourceDocumentType).HasMaxLength(20);
        b.Property(x => x.SourceDocumentNo).HasMaxLength(50);
        b.HasOne<Material>().WithMany().HasForeignKey(x => x.MaterialId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.MaterialId, x.WarehouseId, x.MovementDate });
        b.HasIndex(x => new { x.TenantId, x.ProjectId, x.MovementDate });
        b.HasIndex(x => new { x.SourceDocumentType, x.SourceDocumentId });
    }
}

internal sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> b)
    {
        b.ToTable("stock_balances", "store");
        b.Property(x => x.Quantity).HasPrecision(18, 6);
        b.Property(x => x.AverageCost).HasPrecision(18, 4);
        b.Property(x => x.Value).HasPrecision(18, 2);
        b.Property(x => x.BatchNo).HasMaxLength(50);
        b.HasOne(x => x.Material).WithMany().HasForeignKey(x => x.MaterialId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StoreLocation>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.MaterialId, x.WarehouseId, x.LocationId, x.BatchNo }).IsUnique().AreNullsDistinct(false);
    }
}

public static class StockSql
{
    /// <summary>The ledger is append-only: posting reverses with new rows, never edits old ones.</summary>
    public const string MakeLedgerImmutable = """
        CREATE OR REPLACE FUNCTION store.reject_movement_change() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'stock movements are immutable';
        END $$;
        CREATE TRIGGER stock_movements_immutable BEFORE UPDATE OR DELETE ON store.stock_movements
            FOR EACH ROW EXECUTE FUNCTION store.reject_movement_change();
        """;
}
