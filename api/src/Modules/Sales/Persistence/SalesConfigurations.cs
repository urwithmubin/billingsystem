using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Sales.Domain;

namespace Platform.Modules.Sales.Persistence;

internal static class Money
{
    public static PropertyBuilder<decimal> Amount(this PropertyBuilder<decimal> p) => p.HasPrecision(18, 2);
}

internal sealed class CustomerOrderConfiguration : IEntityTypeConfiguration<CustomerOrder>
{
    public void Configure(EntityTypeBuilder<CustomerOrder> b)
    {
        b.ToTable("customer_orders", "sales");
        b.Property(x => x.OrderNo).HasMaxLength(50);
        b.Property(x => x.CustomerReference).HasMaxLength(100);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.ApprovedValue).Amount();
        b.Property(x => x.BilledAmount).Amount();
        b.HasIndex(x => new { x.TenantId, x.OrderNo }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.CustomerReference });
        b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.CustomerOrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CustomerOrderLineConfiguration : IEntityTypeConfiguration<CustomerOrderLine>
{
    public void Configure(EntityTypeBuilder<CustomerOrderLine> b)
    {
        b.ToTable("customer_order_lines", "sales");
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Quantity).HasPrecision(18, 6);
        b.Property(x => x.Rate).HasPrecision(18, 4);
        b.Property(x => x.Amount).Amount();
        b.HasOne<Material>().WithMany().HasForeignKey(x => x.MaterialId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Service>().WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Uom>().WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> b)
    {
        b.ToTable("invoices", "sales");
        b.Property(x => x.InvoiceNo).HasMaxLength(50);
        b.Property(x => x.CustomerName).HasMaxLength(200);
        b.Property(x => x.CustomerTaxNo).HasMaxLength(30);
        b.Property(x => x.PlaceOfSupply).HasMaxLength(100);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.Terms).HasMaxLength(2000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        foreach (var name in new[] { nameof(Invoice.Subtotal), nameof(Invoice.DiscountTotal), nameof(Invoice.TaxableTotal), nameof(Invoice.AdditionTotal),
                     nameof(Invoice.GrossTotal), nameof(Invoice.DeductionTotal), nameof(Invoice.NetTotal), nameof(Invoice.ReceivedAmount), nameof(Invoice.CreditedAmount) })
        {
            b.Property<decimal>(name).HasPrecision(18, 2);
        }

        b.Ignore(x => x.Outstanding);
        b.OwnsOne(x => x.BillingAddress, a =>
        {
            a.Property(x => x.Line1).HasColumnName("billing_line1").HasMaxLength(200);
            a.Property(x => x.Line2).HasColumnName("billing_line2").HasMaxLength(200);
            a.Property(x => x.City).HasColumnName("billing_city").HasMaxLength(100);
            a.Property(x => x.State).HasColumnName("billing_state").HasMaxLength(100);
            a.Property(x => x.PostalCode).HasColumnName("billing_postal_code").HasMaxLength(20);
            a.Property(x => x.Country).HasColumnName("billing_country").HasMaxLength(2);
        });
        b.HasIndex(x => new { x.TenantId, x.InvoiceNo }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.Status });
        b.HasIndex(x => new { x.TenantId, x.InvoiceDate });
        // Open (posted, unpaid) invoices: outstanding and overdue tiles, ageing, receivables and reminders. Usually a small
        // share of all invoices, so a partial index stays small.
        b.HasIndex(x => new { x.TenantId, x.DueDate }).HasFilter("status IN (4, 5)").HasDatabaseName("ix_invoices_open_due_date");
        b.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.CustomerOrder).WithMany().HasForeignKey(x => x.CustomerOrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.TaxLines).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class InvoiceLineConfiguration : IEntityTypeConfiguration<InvoiceLine>
{
    public void Configure(EntityTypeBuilder<InvoiceLine> b)
    {
        b.ToTable("invoice_lines", "sales");
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.HsnSac).HasMaxLength(20);
        b.Property(x => x.Quantity).HasPrecision(18, 6);
        b.Property(x => x.Rate).HasPrecision(18, 4);
        b.Property(x => x.DiscountPercent).HasPrecision(5, 2);
        b.Property(x => x.DiscountAmount).Amount();
        b.Property(x => x.TaxableAmount).Amount();
        b.Property(x => x.TaxAmount).Amount();
        b.Property(x => x.LineTotal).Amount();
        b.HasOne<Material>().WithMany().HasForeignKey(x => x.MaterialId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Service>().WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Brand>().WithMany().HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Uom).WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<TaxCategory>().WithMany().HasForeignKey(x => x.TaxCategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class InvoiceTaxLineConfiguration : IEntityTypeConfiguration<InvoiceTaxLine>
{
    public void Configure(EntityTypeBuilder<InvoiceTaxLine> b)
    {
        b.ToTable("invoice_tax_lines", "sales");
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Rate).HasPrecision(7, 4);
        b.Property(x => x.BaseAmount).Amount();
        b.Property(x => x.Amount).Amount();
    }
}

internal sealed class ReceiptConfiguration : IEntityTypeConfiguration<Receipt>
{
    public void Configure(EntityTypeBuilder<Receipt> b)
    {
        b.ToTable("receipts", "sales");
        b.Property(x => x.ReceiptNo).HasMaxLength(50);
        b.Property(x => x.InstrumentNo).HasMaxLength(50);
        b.Property(x => x.BankName).HasMaxLength(100);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Property(x => x.Amount).Amount();
        b.Property(x => x.AllocatedAmount).Amount();
        b.Ignore(x => x.Unallocated);
        b.HasIndex(x => new { x.TenantId, x.ReceiptNo }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.ReceiptDate });
        b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Allocations).WithOne().HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ReceiptAllocationConfiguration : IEntityTypeConfiguration<ReceiptAllocation>
{
    public void Configure(EntityTypeBuilder<ReceiptAllocation> b)
    {
        b.ToTable("receipt_allocations", "sales");
        b.Property(x => x.Amount).Amount();
        b.HasOne(x => x.Invoice).WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.InvoiceId);
    }
}

internal sealed class CreditNoteConfiguration : IEntityTypeConfiguration<CreditNote>
{
    public void Configure(EntityTypeBuilder<CreditNote> b)
    {
        b.ToTable("credit_notes", "sales");
        b.Property(x => x.CreditNoteNo).HasMaxLength(50);
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        foreach (var name in new[] { nameof(CreditNote.TaxableTotal), nameof(CreditNote.AdditionTotal), nameof(CreditNote.GrossTotal), nameof(CreditNote.DeductionTotal), nameof(CreditNote.NetTotal) })
        {
            b.Property<decimal>(name).HasPrecision(18, 2);
        }

        b.HasIndex(x => new { x.TenantId, x.CreditNoteNo }).IsUnique();
        b.HasIndex(x => x.InvoiceId);
        b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Invoice).WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.CreditNoteId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.TaxLines).WithOne().HasForeignKey(x => x.CreditNoteId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CreditNoteLineConfiguration : IEntityTypeConfiguration<CreditNoteLine>
{
    public void Configure(EntityTypeBuilder<CreditNoteLine> b)
    {
        b.ToTable("credit_note_lines", "sales");
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.HsnSac).HasMaxLength(20);
        b.Property(x => x.Quantity).HasPrecision(18, 6);
        b.Property(x => x.TaxableAmount).Amount();
        b.Property(x => x.TaxAmount).Amount();
        b.Property(x => x.LineTotal).Amount();
    }
}

internal sealed class CreditNoteTaxLineConfiguration : IEntityTypeConfiguration<CreditNoteTaxLine>
{
    public void Configure(EntityTypeBuilder<CreditNoteTaxLine> b)
    {
        b.ToTable("credit_note_tax_lines", "sales");
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.Rate).HasPrecision(7, 4);
        b.Property(x => x.BaseAmount).Amount();
        b.Property(x => x.Amount).Amount();
    }
}

internal sealed class RecurringInvoiceConfiguration : IEntityTypeConfiguration<RecurringInvoice>
{
    public void Configure(EntityTypeBuilder<RecurringInvoice> b)
    {
        b.ToTable("recurring_invoices", "sales");
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.CustomerName).HasMaxLength(300);
        b.Property(x => x.OwnerName).HasMaxLength(200);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.LastError).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.IsActive, x.NextRunOn });
    }
}
