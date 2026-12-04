using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Core.Domain;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Masters.Domain;

namespace Platform.Modules.Expenses.Persistence;

internal static class ClaimMapping
{
    public const string Schema = "expense";

    public static PropertyBuilder<decimal> Amount(this PropertyBuilder<decimal> p) => p.HasPrecision(18, 2);

    public static void MapClaim<T>(this EntityTypeBuilder<T> b, string table) where T : ClaimDocument
    {
        b.ToTable(table, Schema);
        b.Property(x => x.DocumentNo).HasMaxLength(50);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.RejectReason).HasMaxLength(500);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Property(x => x.PaymentReference).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.DocumentNo }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.Status });
        b.HasIndex(x => new { x.TenantId, x.ProjectId });
        b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ExpenseCategoryConfiguration : IEntityTypeConfiguration<ExpenseCategory>
{
    public void Configure(EntityTypeBuilder<ExpenseCategory> b)
    {
        b.ToTable("expense_categories", ClaimMapping.Schema);
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(150);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasOne<TaxCategory>().WithMany().HasForeignKey(x => x.TaxCategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> b)
    {
        b.MapClaim("expenses");
        b.Property(x => x.BillNo).HasMaxLength(100);
        foreach (var name in new[] { nameof(Expense.TaxableTotal), nameof(Expense.TaxTotal), nameof(Expense.GrossTotal), nameof(Expense.DeductionTotal), nameof(Expense.NetTotal), nameof(Expense.PaidAmount) })
        {
            b.Property<decimal>(name).HasPrecision(18, 2);
        }

        b.HasOne(x => x.Vendor).WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Advance>().WithMany().HasForeignKey(x => x.AdvanceId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.TaxLines).WithOne().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.VendorId });
        b.HasIndex(x => x.AdvanceId);
    }
}

internal sealed class ExpenseLineConfiguration : IEntityTypeConfiguration<ExpenseLine>
{
    public void Configure(EntityTypeBuilder<ExpenseLine> b)
    {
        b.ToTable("expense_lines", ClaimMapping.Schema);
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Amount).Amount();
        b.Property(x => x.TaxAmount).Amount();
        b.Property(x => x.LineTotal).Amount();
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<TaxCategory>().WithMany().HasForeignKey(x => x.TaxCategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ExpenseTaxLineConfiguration : IEntityTypeConfiguration<ExpenseTaxLine>
{
    public void Configure(EntityTypeBuilder<ExpenseTaxLine> b)
    {
        b.ToTable("expense_tax_lines", ClaimMapping.Schema);
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.Rate).HasPrecision(9, 4);
        b.Property(x => x.BaseAmount).Amount();
        b.Property(x => x.Amount).Amount();
    }
}

internal sealed class TravelRequestConfiguration : IEntityTypeConfiguration<TravelRequest>
{
    public void Configure(EntityTypeBuilder<TravelRequest> b)
    {
        b.MapClaim("travel_requests");
        b.Property(x => x.Purpose).HasMaxLength(500);
        b.Property(x => x.FromLocation).HasMaxLength(150);
        b.Property(x => x.ToLocation).HasMaxLength(150);
        b.Property(x => x.EstimatedCost).Amount();
    }
}

internal sealed class AdvanceConfiguration : IEntityTypeConfiguration<Advance>
{
    public void Configure(EntityTypeBuilder<Advance> b)
    {
        b.MapClaim("advances");
        b.Property(x => x.Purpose).HasMaxLength(500);
        b.Property(x => x.RefundReference).HasMaxLength(100);
        b.Property(x => x.Amount).Amount();
        b.Property(x => x.SettledExpenses).Amount();
        b.Property(x => x.RefundAmount).Amount();
        b.Property(x => x.AdditionalAmount).Amount();
        b.HasOne(x => x.TravelRequest).WithMany().HasForeignKey(x => x.TravelRequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Settlements).WithOne().HasForeignKey(x => x.AdvanceId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AdvanceSettlementConfiguration : IEntityTypeConfiguration<AdvanceSettlement>
{
    public void Configure(EntityTypeBuilder<AdvanceSettlement> b)
    {
        b.ToTable("advance_settlements", ClaimMapping.Schema);
        b.Property(x => x.AdjustedAmount).Amount();
        b.HasOne(x => x.Expense).WithMany().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ExpenseId).IsUnique();
    }
}

internal sealed class ReimbursementConfiguration : IEntityTypeConfiguration<Reimbursement>
{
    public void Configure(EntityTypeBuilder<Reimbursement> b)
    {
        b.MapClaim("reimbursements");
        b.Property(x => x.Amount).Amount();
        b.HasOne(x => x.Expense).WithMany().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Advance).WithMany().HasForeignKey(x => x.AdvanceId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VendorPaymentConfiguration : IEntityTypeConfiguration<VendorPayment>
{
    public void Configure(EntityTypeBuilder<VendorPayment> b)
    {
        b.ToTable("vendor_payments", ClaimMapping.Schema);
        b.Property(x => x.PaymentNo).HasMaxLength(50);
        b.Property(x => x.Reference).HasMaxLength(100);
        b.Property(x => x.Amount).Amount();
        b.HasIndex(x => new { x.TenantId, x.PaymentNo }).IsUnique();
        b.HasIndex(x => x.ExpenseId);
    }
}
