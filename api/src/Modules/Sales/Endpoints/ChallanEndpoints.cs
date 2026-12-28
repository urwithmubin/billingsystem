using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Endpoints;

/// <summary>Delivery challans: draft, issued (numbered), delivered, then invoiced, returned or cancelled.</summary>
internal static class ChallanEndpoints
{
    private static readonly string[] CanView = [Permissions.Sales.View, Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage];
    private static readonly string[] CanManage = [Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage];

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/delivery-challans").WithTags("Delivery challans");

        group.MapGet("/", async ([AsParameters] PageQuery page, Guid? customerId, Guid? companyId, ChallanStatus? status, bool? toInvoice, DateOnly? from, DateOnly? to,
            string? sort, bool? desc, Guid[]? ids, string? format, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = (await VisibleAsync(db, access, ct)).AsNoTracking();
            if (customerId is not null) q = q.Where(c => c.CustomerId == customerId);
            if (companyId is not null) q = q.Where(c => c.CompanyId == companyId);
            if (status is ChallanStatus.Invoiced) q = q.Where(c => c.InvoiceId != null);
            else if (status is not null) q = q.Where(c => c.Status == status && c.InvoiceId == null);
            if (toInvoice == true) q = q.Where(c => c.InvoiceId == null && (c.Status == ChallanStatus.Issued || c.Status == ChallanStatus.Delivered));
            if (from is not null) q = q.Where(c => c.ChallanDate >= from);
            if (to is not null) q = q.Where(c => c.ChallanDate <= to);
            if (ids is { Length: > 0 }) q = q.Where(c => ids.Contains(c.Id));
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(c => EF.Functions.ILike(c.ChallanNo ?? "", term) || EF.Functions.ILike(c.CustomerName, term) || EF.Functions.ILike(c.ReferenceNo ?? "", term)
                    || EF.Functions.ILike(c.VehicleNo ?? "", term));
            }

            var rows = (sort switch
            {
                "number" => q.Sorted(c => c.ChallanNo, desc),
                "customer" => q.Sorted(c => c.CustomerName, desc),
                "amount" => q.Sorted(c => c.GrossTotal, desc),
                "created" => q.Sorted(c => c.CreatedAt, desc),
                _ => q.Sorted(c => c.ChallanDate, desc ?? true),
            }).Select(c => new ChallanSummaryDto(c.Id, c.ChallanDate, c.ChallanNo, c.ReferenceNo, c.Customer!.Code, c.CustomerName,
                c.CustomerOrder == null ? null : c.CustomerOrder.OrderNo, c.Invoice == null ? null : c.Invoice.InvoiceNo, c.ChallanType,
                c.InvoiceId != null ? ChallanStatus.Invoiced : c.Status, c.GrossTotal));
            return format is null ? Results.Ok(await rows.ToPagedAsync(page, ct)) : await rows.ExportAsync(format, "delivery-challans", ct);
        }).RequirePermission(CanView);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, SalesPricing pricing, CancellationToken ct) =>
            await (await VisibleAsync(db, access, ct)).AnyAsync(c => c.Id == id, ct) ? Results.Ok(await DetailAsync(id, db, pricing, ct)) : Results.NotFound())
            .RequirePermission(CanView);
        group.MapPost("/", (ChallanRequest r, PlatformDbContext db, IAccessControl access, SalesPricing pricing, CancellationToken ct) =>
            SaveAsync(null, r, db, access, pricing, ct)).RequirePermission(CanManage);
        group.MapPut("/{id:guid}", (Guid id, ChallanRequest r, PlatformDbContext db, IAccessControl access, SalesPricing pricing, CancellationToken ct) =>
            SaveAsync(id, r, db, access, pricing, ct)).RequirePermission(CanManage);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var challan = await (await VisibleAsync(db, access, ct)).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (challan is null) return Results.NotFound();
            if (challan.ChallanNo is not null) throw new BusinessRuleException("Only drafts can be deleted. Cancel the challan instead.");
            db.Remove(challan);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(CanManage);

        group.MapPost("/{id:guid}/{action:regex(^(issue|deliver|return|cancel)$)}", ActAsync).RequirePermission(CanManage);
    }

    private static async Task<IQueryable<DeliveryChallan>> VisibleAsync(PlatformDbContext db, IAccessControl access, CancellationToken ct)
    {
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        return allowed is null ? db.Set<DeliveryChallan>() : db.Set<DeliveryChallan>().Where(c => allowed.Contains(c.CompanyId));
    }

    private static async Task<IResult> SaveAsync(Guid? id, ChallanRequest r, PlatformDbContext db, IAccessControl access, SalesPricing pricing, CancellationToken ct)
    {
        var challan = new DeliveryChallan();
        if (id is not null)
        {
            var existing = await (await VisibleAsync(db, access, ct)).Include(c => c.Lines).Include(c => c.TaxLines).AsSplitQuery().SingleOrDefaultAsync(c => c.Id == id, ct);
            if (existing is null) return Results.NotFound();
            challan = existing;
            Concurrency.Expect(db, challan, r.RowVersion);
        }

        var v = new Validator().MaxLength("referenceNo", r.ReferenceNo, 100).MaxLength("transporterName", r.TransporterName, 100).MaxLength("vehicleNo", r.VehicleNo, 20)
            .MaxLength("transportDocNo", r.TransportDocNo, 50).Must(Enum.IsDefined(r.ChallanType), "challanType", "Pick a purpose.")
            .Must(r.TransportMode is null || Enum.IsDefined(r.TransportMode.Value), "transportMode", "Pick a transport mode.")
            .Must(challan.Status == ChallanStatus.Draft, "status", "Only draft challans can be edited.");
        if (r.CustomerOrderId is { } orderId)
        {
            var order = await db.Set<CustomerOrder>().AsNoTracking().SingleOrDefaultAsync(o => o.Id == orderId, ct);
            if (order is null || order.CustomerId != r.CustomerId || order.CompanyId != r.CompanyId) v.Add("customerOrderId", "Pick an order of this customer.");
            else if (order.Status != CustomerOrderStatus.Active) v.Add("customerOrderId", "This order is not active.");
        }

        await pricing.ApplyAsync(challan, challan.Lines, challan.TaxLines, r, r.ChallanDate, SalesLineRule.Goods, v, ct);
        if (!v.IsValid) return Results.ValidationProblem(v.Errors);
        challan.ChallanDate = r.ChallanDate;
        challan.ChallanType = r.ChallanType;
        challan.ReferenceNo = SalesPricing.Clean(r.ReferenceNo);
        challan.CustomerOrderId = r.CustomerOrderId;
        challan.TransportMode = r.TransportMode;
        challan.TransporterName = SalesPricing.Clean(r.TransporterName);
        challan.VehicleNo = SalesPricing.Clean(r.VehicleNo)?.ToUpperInvariant();
        challan.TransportDocNo = SalesPricing.Clean(r.TransportDocNo);
        await db.SaveChangesAsync(ct);
        var dto = await DetailAsync(challan.Id, db, pricing, ct);
        return id is null ? Results.Created($"/api/v1/delivery-challans/{challan.Id}", dto) : Results.Ok(dto);
    }

    private static async Task<IResult> ActAsync(Guid id, string action, ChallanActionRequest? r, PlatformDbContext db, IAccessControl access, DocumentPeriods periods,
        INumberGenerator numbers, IAuditLog audit, SalesPricing pricing, SalesLinks links, TimeProvider clock, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.delivery_challans WHERE id = {id} FOR UPDATE", ct);
        var challan = await (await VisibleAsync(db, access, ct)).Include(c => c.Lines).SingleOrDefaultAsync(c => c.Id == id, ct);
        if (challan is null) return Results.NotFound();
        Concurrency.Expect(db, challan, r?.RowVersion);
        var reason = SalesPricing.Clean(r?.Remarks);
        var goodsAreOut = challan.Status is ChallanStatus.Issued or ChallanStatus.Delivered;
        if (action is "return" or "cancel")
        {
            Require(challan.InvoiceId is null, "This challan has been invoiced. Cancel the invoice first.");
            Require(reason is { Length: <= 500 }, "Give a reason, up to 500 characters.", "remarks");
            Require(!await db.Set<EwayBill>().AnyAsync(e => e.ChallanId == id && e.Status == EwayBillStatus.Generated && action == "cancel", ct),
                "This challan has an e-way bill. Cancel that first.");
        }

        switch (action)
        {
            case "issue":
                Require(challan.Status == ChallanStatus.Draft, "Only draft challans can be issued.");
                if (challan.CustomerOrderId is { } orderId) await links.CheckDeliveryAsync(orderId, challan.Lines, ct);
                var context = await periods.ContextAsync(challan.CompanyId, challan.BranchId, challan.ChallanDate, ct: ct);
                challan.ChallanNo = await numbers.NextAsync(DocumentTypes.DeliveryChallan, context, ct);
                challan.Status = ChallanStatus.Issued;
                break;
            case "deliver":
                Require(challan.Status == ChallanStatus.Issued, "Only issued challans can be marked as delivered.");
                var on = r?.Date ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                Require(on >= challan.ChallanDate, "The delivery date is before the challan date.", "date");
                challan.DeliveredOn = on;
                challan.Status = ChallanStatus.Delivered;
                break;
            case "return":
                Require(goodsAreOut, "Only issued or delivered challans can be returned.");
                challan.Status = ChallanStatus.Returned;
                challan.CloseReason = reason;
                break;
            default:
                Require(goodsAreOut, "Only issued or delivered challans can be cancelled.");
                challan.Status = ChallanStatus.Cancelled;
                challan.CloseReason = reason;
                break;
        }

        audit.Record("DeliveryChallan", challan.Id, action.ToUpperInvariant(), reason);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await DetailAsync(id, db, pricing, ct));
    }

    private static async Task<ChallanDto> DetailAsync(Guid id, PlatformDbContext db, SalesPricing pricing, CancellationToken ct)
    {
        var c = await db.Set<DeliveryChallan>().AsNoTracking().Include(x => x.Lines).ThenInclude(l => l.Uom).Include(x => x.TaxLines).Include(x => x.Customer)
            .Include(x => x.Project).Include(x => x.CustomerOrder).Include(x => x.Invoice).AsSplitQuery().SingleAsync(x => x.Id == id, ct);
        return await pricing.ToDtoAsync(new ChallanDto
        {
            ChallanNo = c.ChallanNo, ChallanDate = c.ChallanDate, ChallanType = c.ChallanType, ReferenceNo = c.ReferenceNo, CustomerOrderId = c.CustomerOrderId,
            CustomerOrderNo = c.CustomerOrder?.OrderNo, InvoiceId = c.InvoiceId, InvoiceNo = c.Invoice?.InvoiceNo, TransportMode = c.TransportMode,
            TransporterName = c.TransporterName, VehicleNo = c.VehicleNo, TransportDocNo = c.TransportDocNo,
            Status = c.InvoiceId is not null ? ChallanStatus.Invoiced : c.Status, DeliveredOn = c.DeliveredOn, CloseReason = c.CloseReason,
            EwayBill = await EwayBillEndpoints.LinkAsync(db, e => e.ChallanId == id, ct),
        }, c, c.Lines, c.TaxLines, ct);
    }

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
