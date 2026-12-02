using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Services;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Services;

/// <summary>
/// Receipts (PRD section 19): full, partial and advance (unallocated) receipts. Allocations update invoice
/// outstanding; reversing one marks it reversed rather than deleting it, so the history stays intact.
/// All methods expect the caller to hold a transaction.
/// </summary>
public sealed class ReceiptService(
    PlatformDbContext db, IAccessControl access, DocumentPeriods periods, INumberGenerator numbers, IAuditLog audit, TimeProvider clock)
{
    public const string AuditEntity = "Receipt";

    public async Task<(Receipt? Receipt, Validator Validation)> CreateAsync(ReceiptRequest r, CancellationToken ct)
    {
        var v = new Validator()
            .Must(r.Amount > 0, "amount", "Must be greater than zero.")
            .Must(Enum.IsDefined(r.Mode), "mode", "Pick a payment mode.")
            .MaxLength("instrumentNo", r.InstrumentNo, 50).MaxLength("bankName", r.BankName, 100).MaxLength("remarks", r.Remarks, 1000);
        if (r.Mode is PaymentMode.Cheque && string.IsNullOrWhiteSpace(r.InstrumentNo)) v.Add("instrumentNo", "Enter the cheque number.");
        if (!await db.Set<Company>().AnyAsync(c => c.Id == r.CompanyId, ct) || !await access.CanAccessCompanyAsync(r.CompanyId, ct)) v.Add("companyId", "Unknown company.");
        if (r.BranchId is { } branchId && !await db.Set<Branch>().AnyAsync(b => b.Id == branchId && b.CompanyId == r.CompanyId, ct)) v.Add("branchId", "Unknown branch for this company.");
        if (!await db.Set<Customer>().AnyAsync(c => c.Id == r.CustomerId, ct)) v.Add("customerId", "Unknown customer.");
        if (r.ProjectId is { } projectId && !await db.Set<Project>().AnyAsync(p => p.Id == projectId && p.CompanyId == r.CompanyId, ct)) v.Add("projectId", "Unknown project for this company.");
        if (!v.IsValid) return (null, v);

        var customerCode = await db.Set<Customer>().Where(c => c.Id == r.CustomerId).Select(c => c.Code).SingleAsync(ct);
        var context = await periods.ContextAsync(r.CompanyId, r.BranchId, r.ReceiptDate, customerCode: customerCode, ct: ct);
        var receipt = new Receipt
        {
            ReceiptNo = await numbers.NextAsync(DocumentTypes.Receipt, context, ct),
            ReceiptDate = r.ReceiptDate,
            CompanyId = r.CompanyId,
            BranchId = r.BranchId,
            CustomerId = r.CustomerId,
            ProjectId = r.ProjectId,
            Mode = r.Mode,
            InstrumentNo = r.InstrumentNo?.Trim(),
            InstrumentDate = r.InstrumentDate,
            BankName = r.BankName?.Trim(),
            Amount = r.Amount,
            Remarks = r.Remarks?.Trim(),
        };
        db.Add(receipt);
        await AllocateAsync(receipt, r.Allocations ?? [], ct);
        return (receipt, v);
    }

    public async Task AllocateAsync(Receipt receipt, IReadOnlyList<AllocationRequest> allocations, CancellationToken ct)
    {
        if (allocations.Count == 0) return;
        Require(receipt.Status == ReceiptStatus.Posted, "This receipt is cancelled.");
        Require(allocations.All(a => a.Amount > 0), "Allocated amounts must be greater than zero.", "allocations");
        Require(allocations.Select(a => a.InvoiceId).Distinct().Count() == allocations.Count, "Allocate to each invoice once.", "allocations");
        Require(allocations.Sum(a => a.Amount) <= receipt.Unallocated,
            $"Only {receipt.Unallocated:0.00} of this receipt is unallocated.", "allocations");

        var invoices = await LockInvoicesAsync(allocations.Select(a => a.InvoiceId), ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        foreach (var a in allocations)
        {
            var invoice = invoices.GetValueOrDefault(a.InvoiceId);
            Require(invoice is not null && invoice.CustomerId == receipt.CustomerId && invoice.CompanyId == receipt.CompanyId,
                "Allocate only to this customer's invoices in the same company.", "allocations");
            Require(InvoiceService.IsPosted(invoice!.Status), $"Invoice {invoice.InvoiceNo} is not posted.", "allocations");
            Require(a.Amount <= invoice.Outstanding, $"Invoice {invoice.InvoiceNo} has only {invoice.Outstanding:0.00} outstanding.", "allocations");

            invoice.ReceivedAmount += a.Amount;
            InvoiceService.ApplyPaymentStatus(invoice);
            var allocation = new ReceiptAllocation { ReceiptId = receipt.Id, InvoiceId = invoice.Id, Amount = a.Amount, AllocatedOn = today };
            receipt.Allocations.Add(allocation);
            db.Add(allocation);
            receipt.AllocatedAmount += a.Amount;
        }

        audit.Record(AuditEntity, receipt.Id, "ALLOCATE", string.Join(", ", allocations.Select(a => $"{invoices[a.InvoiceId].InvoiceNo}: {a.Amount:0.00}")));
    }

    public async Task ReverseAllocationAsync(Receipt receipt, Guid allocationId, string? reason, CancellationToken ct)
    {
        Require(!string.IsNullOrWhiteSpace(reason), "Give a reason for reversing the allocation.", "remarks");
        var allocation = receipt.Allocations.SingleOrDefault(a => a.Id == allocationId && !a.IsReversed)
            ?? throw new BusinessRuleException("Allocation not found or already reversed.");
        await ReverseAsync(receipt, [allocation], ct);
        audit.Record(AuditEntity, receipt.Id, "UNALLOCATE", reason!.Trim());
    }

    public async Task CancelAsync(Receipt receipt, string? reason, CancellationToken ct)
    {
        Require(receipt.Status == ReceiptStatus.Posted, "This receipt is already cancelled.");
        Require(!string.IsNullOrWhiteSpace(reason), "Give a reason for cancelling.", "remarks");
        await periods.EnsureOpenAsync(receipt.CompanyId, receipt.ReceiptDate, ct);
        await ReverseAsync(receipt, receipt.Allocations.Where(a => !a.IsReversed).ToList(), ct);
        receipt.Status = ReceiptStatus.Cancelled;
        receipt.CancelReason = reason!.Trim();
        audit.Record(AuditEntity, receipt.Id, AuditActions.Cancel, receipt.CancelReason);
    }

    private async Task ReverseAsync(Receipt receipt, IReadOnlyList<ReceiptAllocation> allocations, CancellationToken ct)
    {
        if (allocations.Count == 0) return;
        var invoices = await LockInvoicesAsync(allocations.Select(a => a.InvoiceId), ct);
        foreach (var allocation in allocations)
        {
            var invoice = invoices[allocation.InvoiceId];
            invoice.ReceivedAmount -= allocation.Amount;
            InvoiceService.ApplyPaymentStatus(invoice);
            allocation.IsReversed = true;
            allocation.ReversedAt = clock.GetUtcNow();
            receipt.AllocatedAmount -= allocation.Amount;
        }
    }

    /// <summary>Row-locks the invoices in id order so concurrent receipts never over-allocate or deadlock.</summary>
    private async Task<Dictionary<Guid, Invoice>> LockInvoicesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var sorted = ids.Distinct().Order().ToArray();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.invoices WHERE id = ANY({sorted}) ORDER BY id FOR UPDATE", ct);
        var invoices = await db.Set<Invoice>().Where(i => sorted.Contains(i.Id)).ToListAsync(ct);
        foreach (var invoice in invoices) await db.Entry(invoice).ReloadAsync(ct);
        return invoices.ToDictionary(i => i.Id);
    }

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
