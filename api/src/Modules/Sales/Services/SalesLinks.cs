using Microsoft.EntityFrameworkCore;
using Platform.Modules.Masters.Services;
using Platform.Modules.Sales.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Sales.Services;

/// <summary>
/// Follows a sale from one document to the next: a quote becomes one order or invoice, a challan is billed once, and an
/// order's deliveries never pass what was ordered. Callers hold a transaction, because these take row locks.
/// </summary>
public sealed class SalesLinks(PlatformDbContext db, UomConverter units)
{
    /// <summary>Marks the quote as used by an order or invoice for the same customer and company.</summary>
    public async Task ClaimQuoteAsync(Guid quoteId, Guid companyId, Guid customerId, QuoteStatus use, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.quotes WHERE id = {quoteId} FOR UPDATE", ct);
        var quote = await db.Set<Quote>().SingleOrDefaultAsync(q => q.Id == quoteId, ct);
        if (quote is null || quote.CompanyId != companyId || quote.CustomerId != customerId)
            throw new BusinessRuleException("The quote is for another customer or company.", "quoteId");
        if (quote.Status is QuoteStatus.Ordered or QuoteStatus.Invoiced)
            throw new BusinessRuleException($"{quote.QuoteNo} has already been used for {(quote.Status == QuoteStatus.Ordered ? "a sales order" : "an invoice")}.", "quoteId");
        if (quote.Status is not (QuoteStatus.Sent or QuoteStatus.Accepted))
            throw new BusinessRuleException($"Mark {quote.QuoteNo} as sent or accepted first.", "quoteId");
        quote.Status = use;
    }

    /// <summary>The order or invoice made from the quote was cancelled or deleted, so the quote can be used again.</summary>
    public async Task ReleaseQuoteAsync(Guid? quoteId, QuoteStatus use, CancellationToken ct)
    {
        if (quoteId is null) return;
        var quote = await db.Set<Quote>().SingleOrDefaultAsync(q => q.Id == quoteId && q.Status == use, ct);
        if (quote is not null) quote.Status = QuoteStatus.Accepted;
    }

    public async Task ClaimChallansAsync(IReadOnlyCollection<Guid> ids, Invoice invoice, CancellationToken ct)
    {
        var challans = await db.Set<DeliveryChallan>().FromSql($"SELECT *, xmin FROM sales.delivery_challans WHERE id = ANY({ids.ToArray()}) ORDER BY id FOR UPDATE")
            .ToListAsync(ct);
        if (challans.Count != ids.Distinct().Count() || challans.Any(c => c.CompanyId != invoice.CompanyId || c.CustomerId != invoice.CustomerId))
            throw new BusinessRuleException("The delivery challans are for another customer or company.", "challanIds");
        foreach (var c in challans)
        {
            if (c.InvoiceId is not null) throw new BusinessRuleException($"{c.ChallanNo} has already been invoiced.", "challanIds");
            if (c.Status is not (ChallanStatus.Issued or ChallanStatus.Delivered))
                throw new BusinessRuleException($"{c.ChallanNo ?? "A draft challan"} cannot be invoiced. Only issued and delivered challans can.", "challanIds");
            c.InvoiceId = invoice.Id;
        }
    }

    public async Task ReleaseChallansAsync(Guid invoiceId, CancellationToken ct)
    {
        foreach (var c in await db.Set<DeliveryChallan>().Where(c => c.InvoiceId == invoiceId).ToListAsync(ct)) c.InvoiceId = null;
    }

    /// <summary>Quantity on issued, delivered and invoiced challans of an order, by material, in base units.</summary>
    public async Task<Dictionary<Guid, decimal>> DeliveredAsync(Guid orderId, CancellationToken ct)
    {
        var lines = await (from c in db.Set<DeliveryChallan>().AsNoTracking()
                           join l in db.Set<ChallanLine>() on c.Id equals l.DocumentId
                           where c.CustomerOrderId == orderId && (c.Status == ChallanStatus.Issued || c.Status == ChallanStatus.Delivered)
                           group l by new { l.MaterialId, l.UomId } into g
                           select new { g.Key.MaterialId, g.Key.UomId, Quantity = g.Sum(x => x.Quantity) }).ToListAsync(ct);
        return await ToBaseAsync(lines.Select(l => (l.MaterialId, l.UomId, l.Quantity)), ct);
    }

    public async Task<Dictionary<Guid, decimal>> ToBaseAsync(IEnumerable<(Guid? MaterialId, Guid? UomId, decimal Quantity)> lines, CancellationToken ct)
    {
        var totals = new Dictionary<Guid, decimal>();
        foreach (var (materialId, uomId, quantity) in lines)
        {
            if (materialId is not { } id) continue;
            totals[id] = totals.GetValueOrDefault(id) + (uomId is { } uom ? await units.ToBaseAsync(id, uom, quantity, ct) : quantity);
        }

        return totals;
    }

    /// <summary>
    /// Locks the order and refuses a challan for more than is left to deliver. A PO without material lines (a scope in
    /// words, or a value only) has no quantities to check against.
    /// </summary>
    public async Task CheckDeliveryAsync(Guid orderId, IReadOnlyCollection<ChallanLine> challan, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.customer_orders WHERE id = {orderId} FOR UPDATE", ct);
        var order = await db.Set<CustomerOrder>().AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == orderId, ct);
        if (order.Status != CustomerOrderStatus.Active) throw new BusinessRuleException($"{order.OrderNo ?? "The order"} is not active.", "customerOrderId");
        var ordered = await ToBaseAsync(order.Lines.Select(l => (l.MaterialId, l.UomId, l.Quantity)), ct);
        if (ordered.Count == 0) return;
        var delivered = await DeliveredAsync(orderId, ct);
        foreach (var (materialId, quantity) in await ToBaseAsync(challan.Select(l => (l.MaterialId, l.UomId, l.Quantity)), ct))
        {
            var name = challan.First(l => l.MaterialId == materialId).Description;
            if (!ordered.TryGetValue(materialId, out var wanted)) throw new BusinessRuleException($"{name} is not on {order.OrderNo}.", "lines");
            var left = wanted - delivered.GetValueOrDefault(materialId);
            if (quantity > left) throw new BusinessRuleException($"{name}: only {Math.Max(0, left):0.######} left to deliver on {order.OrderNo}, in the material's base unit.", "lines");
        }
    }
}
