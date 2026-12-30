using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Services;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Endpoints;

/// <summary>Sales orders, and customers' own POs and work orders.</summary>
internal static class OrderEndpoints
{
    private static readonly string[] CanView = [Permissions.Sales.View, Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage];

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/customer-orders").WithTags("Sales orders");

        group.MapGet("/", async ([AsParameters] PageQuery page, Guid? customerId, CustomerOrderStatus? status, CustomerOrderType? type, DateOnly? from, DateOnly? to,
            string? sort, bool? desc, Guid[]? ids, string? format, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = (await VisibleAsync(db, access, ct)).AsNoTracking();
            if (customerId is not null) q = q.Where(o => o.CustomerId == customerId);
            if (status is not null) q = q.Where(o => o.Status == status);
            if (type is not null) q = q.Where(o => o.OrderType == type);
            if (from is not null) q = q.Where(o => o.OrderDate >= from);
            if (to is not null) q = q.Where(o => o.OrderDate <= to);
            if (ids is { Length: > 0 }) q = q.Where(o => ids.Contains(o.Id));
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(o => EF.Functions.ILike(o.OrderNo ?? "", term) || EF.Functions.ILike(o.CustomerReference, term) || EF.Functions.ILike(o.CustomerName, term));
            }

            var rows = (sort switch
            {
                "number" => q.Sorted(o => o.OrderNo, desc),
                "customer" => q.Sorted(o => o.CustomerName, desc),
                "amount" => q.Sorted(o => o.ApprovedValue, desc),
                "created" => q.Sorted(o => o.CreatedAt, desc),
                _ => q.Sorted(o => o.OrderDate, desc ?? true),
            }).Select(o => new CustomerOrderSummaryDto(o.Id, o.OrderType, o.OrderNo, o.CustomerReference, o.OrderDate, o.ExpectedDelivery, o.ValidTo, o.CompanyId,
                o.CustomerId, o.Customer!.Code, o.CustomerName, o.ProjectId, o.Project == null ? null : o.Project.Code, o.ApprovedValue, o.GrossTotal, o.BilledAmount,
                o.ApprovedValue - o.BilledAmount, o.Status));
            return format is null ? Results.Ok(await rows.ToPagedAsync(page, ct)) : await rows.ExportAsync(format, "sales-orders", ct);
        }).RequirePermission(CanView);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, SalesPricing pricing, SalesLinks links, CancellationToken ct) =>
            await (await VisibleAsync(db, access, ct)).AnyAsync(o => o.Id == id, ct) ? Results.Ok(await DetailAsync(id, db, pricing, links, ct)) : Results.NotFound())
            .RequirePermission(CanView);

        group.MapPost("/", (CustomerOrderRequest r, PlatformDbContext db, IAccessControl access, SalesPricing pricing, SalesLinks links, CancellationToken ct) =>
            SaveAsync(null, r, db, access, pricing, links, ct)).RequirePermission(Permissions.Sales.OrdersManage);
        group.MapPut("/{id:guid}", (Guid id, CustomerOrderRequest r, PlatformDbContext db, IAccessControl access, SalesPricing pricing, SalesLinks links, CancellationToken ct) =>
            SaveAsync(id, r, db, access, pricing, links, ct)).RequirePermission(Permissions.Sales.OrdersManage);

        group.MapPost("/{id:guid}/{action:regex(^(activate|close|cancel)$)}", ActAsync).RequirePermission(Permissions.Sales.OrdersManage);
    }

    private static async Task<IQueryable<CustomerOrder>> VisibleAsync(PlatformDbContext db, IAccessControl access, CancellationToken ct)
    {
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        return allowed is null ? db.Set<CustomerOrder>() : db.Set<CustomerOrder>().Where(o => allowed.Contains(o.CompanyId));
    }

    private static async Task<IResult> SaveAsync(Guid? id, CustomerOrderRequest r, PlatformDbContext db, IAccessControl access, SalesPricing pricing, SalesLinks links,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var order = new CustomerOrder();
        if (id is not null)
        {
            // Locked, so that a challan or invoice cannot use up the order while its lines or value change.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.customer_orders WHERE id = {id} FOR UPDATE", ct);
            var existing = await (await VisibleAsync(db, access, ct)).Include(o => o.Lines).Include(o => o.TaxLines).AsSplitQuery().SingleOrDefaultAsync(o => o.Id == id, ct);
            if (existing is null) return Results.NotFound();
            order = existing;
            Concurrency.Expect(db, order, r.RowVersion);
        }

        var own = r.OrderType == CustomerOrderType.SalesOrder;
        var v = new Validator().MaxLength("customerReference", r.CustomerReference, 100)
            .Must(Enum.IsDefined(r.OrderType), "orderType", "Pick sales order, purchase order or work order.")
            .Must(r.ValidTo is null || r.ValidFrom is null || r.ValidTo >= r.ValidFrom, "validTo", "Must be on or after the start date.")
            .Must(r.ExpectedDelivery is null || r.ExpectedDelivery >= r.OrderDate, "expectedDelivery", "Must be on or after the order date.");
        if (!own) v.Required("customerReference", r.CustomerReference, 100);
        if (id is not null)
        {
            v.Must(order.Status is CustomerOrderStatus.Draft or CustomerOrderStatus.Active, "status", "Closed or cancelled orders cannot be edited.");
            if (order.Status == CustomerOrderStatus.Active)
                v.Must(order.CustomerId == r.CustomerId && order.CompanyId == r.CompanyId && order.OrderType == r.OrderType, "customerId",
                    "An active order's customer, company and type cannot change.");
            if (order.QuoteId is not null)
                v.Must(order.CustomerId == r.CustomerId && order.CompanyId == r.CompanyId, "customerId", "This order was made from a quote, so its customer and company cannot change.");
        }

        await pricing.ApplyAsync(order, order.Lines, order.TaxLines, r, r.OrderDate, own ? SalesLineRule.Items : SalesLineRule.FreeText, v, ct);
        if (!v.IsValid) return Results.ValidationProblem(v.Errors);

        var value = own || r.ApprovedValue <= 0 ? order.TaxableTotal : r.ApprovedValue;
        v.Must(value > 0, "approvedValue", own ? "The order total must be greater than zero." : "Enter the approved value or add lines.")
            .Must(value >= order.BilledAmount, "approvedValue", $"Already billed {order.BilledAmount:0.00}; the value cannot be lower.");
        if (order.Status == CustomerOrderStatus.Active)
        {
            var ordered = await links.ToBaseAsync(order.Lines.Select(l => (l.MaterialId, l.UomId, l.Quantity)), ct);
            var delivered = await links.DeliveredAsync(order.Id, ct);
            v.Must(ordered.Count == 0 || delivered.All(d => ordered.GetValueOrDefault(d.Key) >= d.Value), "lines", "Delivery challans already cover more than these quantities.");
        }

        if (!v.IsValid) return Results.ValidationProblem(v.Errors);
        order.OrderType = r.OrderType;
        order.CustomerReference = r.CustomerReference?.Trim() ?? "";
        order.OrderDate = r.OrderDate;
        order.ExpectedDelivery = r.ExpectedDelivery;
        order.ValidFrom = r.ValidFrom;
        order.ValidTo = r.ValidTo;
        order.ApprovedValue = value;
        order.EnforceValue = r.EnforceValue ?? order.EnforceValue;
        if (id is null && r.QuoteId is { } quoteId)
        {
            await links.ClaimQuoteAsync(quoteId, order.CompanyId, order.CustomerId, QuoteStatus.Ordered, ct);
            order.QuoteId = quoteId;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var dto = await DetailAsync(order.Id, db, pricing, links, ct);
        return id is null ? Results.Created($"/api/v1/customer-orders/{order.Id}", dto) : Results.Ok(dto);
    }

    private static async Task<IResult> ActAsync(Guid id, string action, ActionRequest? r, PlatformDbContext db, IAccessControl access, DocumentPeriods periods,
        INumberGenerator numbers, IAuditLog audit, SalesPricing pricing, SalesLinks links, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.customer_orders WHERE id = {id} FOR UPDATE", ct);
        var order = await (await VisibleAsync(db, access, ct)).SingleOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return Results.NotFound();
        Concurrency.Expect(db, order, r?.RowVersion);
        switch (action)
        {
            case "activate":
                Require(order.Status == CustomerOrderStatus.Draft, "Only draft orders can be activated.");
                var customerCode = await db.Set<Customer>().Where(c => c.Id == order.CustomerId).Select(c => c.Code).SingleAsync(ct);
                var context = await periods.ContextAsync(order.CompanyId, order.BranchId, order.OrderDate, customerCode: customerCode, ct: ct);
                order.OrderNo ??= await numbers.NextAsync(order.OrderType switch
                {
                    CustomerOrderType.PurchaseOrder => DocumentTypes.CustomerPo,
                    CustomerOrderType.WorkOrder => DocumentTypes.WorkOrder,
                    _ => DocumentTypes.SalesOrder,
                }, context, ct);
                order.Status = CustomerOrderStatus.Active;
                break;
            case "close":
                Require(order.Status == CustomerOrderStatus.Active, "Only active orders can be closed.");
                order.Status = CustomerOrderStatus.Closed;
                break;
            default:
                Require(order.Status is CustomerOrderStatus.Draft or CustomerOrderStatus.Active, "This order is already closed or cancelled.");
                Require(!string.IsNullOrWhiteSpace(r?.Remarks), "Give a reason for cancelling.", "remarks");
                Require(!await db.Set<Invoice>().AnyAsync(i => i.CustomerOrderId == id && i.Status != InvoiceStatus.Cancelled, ct),
                    "Invoices exist against this order. Close it instead.");
                Require(!await db.Set<DeliveryChallan>().AnyAsync(c => c.CustomerOrderId == id && c.Status != ChallanStatus.Cancelled && c.Status != ChallanStatus.Returned, ct),
                    "Delivery challans exist against this order. Close it instead.");
                order.Status = CustomerOrderStatus.Cancelled;
                await links.ReleaseQuoteAsync(order.QuoteId, QuoteStatus.Ordered, ct);
                break;
        }

        audit.Record("CustomerOrder", order.Id, action.ToUpperInvariant(), r?.Remarks);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await DetailAsync(id, db, pricing, links, ct));
    }

    private static async Task<CustomerOrderDto> DetailAsync(Guid id, PlatformDbContext db, SalesPricing pricing, SalesLinks links, CancellationToken ct)
    {
        var o = await db.Set<CustomerOrder>().AsNoTracking().Include(x => x.Lines).ThenInclude(l => l.Uom).Include(x => x.TaxLines).Include(x => x.Customer)
            .Include(x => x.Project).Include(x => x.Quote).AsSplitQuery().SingleAsync(x => x.Id == id, ct);
        var dto = await pricing.ToDtoAsync(new CustomerOrderDto
        {
            OrderType = o.OrderType, OrderNo = o.OrderNo, CustomerReference = o.CustomerReference, OrderDate = o.OrderDate, ExpectedDelivery = o.ExpectedDelivery,
            ValidFrom = o.ValidFrom, ValidTo = o.ValidTo, ApprovedValue = o.ApprovedValue, EnforceValue = o.EnforceValue, BilledAmount = o.BilledAmount,
            RemainingValue = o.ApprovedValue - o.BilledAmount, Status = o.Status,
            Quote = o.Quote is null ? null : new LinkedDocumentDto(o.Quote.Id, o.Quote.QuoteNo, o.Quote.QuoteDate, (int)o.Quote.Status),
            Challans = await db.Set<DeliveryChallan>().AsNoTracking().Where(c => c.CustomerOrderId == id).OrderBy(c => c.CreatedAt)
                .Select(c => new LinkedDocumentDto(c.Id, c.ChallanNo, c.ChallanDate, c.InvoiceId != null ? (int)ChallanStatus.Invoiced : (int)c.Status)).ToListAsync(ct),
            Invoices = await db.Set<Invoice>().AsNoTracking().Where(i => i.CustomerOrderId == id).OrderBy(i => i.CreatedAt)
                .Select(i => new LinkedDocumentDto(i.Id, i.InvoiceNo, i.InvoiceDate, (int)i.Status)).ToListAsync(ct),
        }, o, o.Lines, o.TaxLines, ct);

        // Deliveries are counted per material; two lines of one material fill up in order.
        var delivered = await links.DeliveredAsync(id, ct);
        var lines = new List<SalesLineDto>();
        foreach (var l in dto.Lines)
        {
            if (l.MaterialId is not { } material)
            {
                lines.Add(l);
                continue;
            }

            var ordered = (await links.ToBaseAsync([(material, l.UomId, l.Quantity)], ct))[material];
            var part = Math.Min(ordered, delivered.GetValueOrDefault(material));
            delivered[material] = delivered.GetValueOrDefault(material) - part;
            lines.Add(l with { DeliveredQuantity = Math.Round(part * l.Quantity / ordered, 6) });
        }

        return dto with { Lines = lines };
    }

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
