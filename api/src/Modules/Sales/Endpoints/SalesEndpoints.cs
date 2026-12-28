using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Services;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Masters.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Endpoints;

internal static class SalesEndpoints
{
    private const string View = Permissions.Sales.View;

    public static void Map(IEndpointRouteBuilder api)
    {
        MapOrders(api);
        MapInvoices(api);
        MapCreditNotes(api);
        MapReceipts(api);
        MapReceivables(api);
    }

    private static async Task<IQueryable<T>> Visible<T>(PlatformDbContext db, IAccessControl access, Func<IQueryable<T>, IReadOnlySet<Guid>, IQueryable<T>> filter, CancellationToken ct)
        where T : class
    {
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        var q = db.Set<T>().AsQueryable();
        return allowed is null ? q : filter(q, allowed);
    }

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    // ---------- Customer POs and work orders ----------

    private static IQueryable<CustomerOrderDto> ProjectOrders(IQueryable<CustomerOrder> q) => q.Select(o => new CustomerOrderDto(
        o.Id, o.OrderType, o.OrderNo, o.CustomerReference, o.OrderDate, o.CompanyId, o.CustomerId, o.Customer!.Code, o.Customer.LegalName,
        o.ProjectId, o.Project == null ? null : o.Project.Code, o.ValidFrom, o.ValidTo, o.ApprovedValue, o.EnforceValue, o.BilledAmount,
        o.ApprovedValue - o.BilledAmount, o.Remarks, o.Status,
        o.Lines.OrderBy(l => l.LineNo).Select(l => new OrderLineDto(l.LineNo, l.MaterialId, l.ServiceId, l.Description, l.UomId, l.Quantity, l.Rate, l.Amount)).ToList(),
        o.RowVersion));

    private static void MapOrders(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/customer-orders").WithTags("Customer orders");
        Task<IQueryable<CustomerOrder>> Orders(PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            Visible<CustomerOrder>(db, access, (q, allowed) => q.Where(o => allowed.Contains(o.CompanyId)), ct);

        group.MapGet("/", async ([AsParameters] PageQuery page, Guid? customerId, CustomerOrderStatus? status, CustomerOrderType? type,
            PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = (await Orders(db, access, ct)).AsNoTracking();
            if (customerId is not null) q = q.Where(o => o.CustomerId == customerId);
            if (status is not null) q = q.Where(o => o.Status == status);
            if (type is not null) q = q.Where(o => o.OrderType == type);
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(o => EF.Functions.ILike(o.OrderNo ?? "", term) || EF.Functions.ILike(o.CustomerReference, term) || EF.Functions.ILike(o.Customer!.LegalName, term));
            }

            return await ProjectOrders(q.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id)).ToPagedAsync(page, ct);
        }).RequirePermission(View, Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            await ProjectOrders((await Orders(db, access, ct)).AsNoTracking().Where(o => o.Id == id)).SingleOrDefaultAsync(ct) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequirePermission(View, Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage);

        async Task<IResult> Save(Guid? id, CustomerOrderRequest r, PlatformDbContext db, IAccessControl access, CancellationToken ct)
        {
            CustomerOrder? order = null;
            if (id is not null)
            {
                order = await (await Orders(db, access, ct)).Include(o => o.Lines).SingleOrDefaultAsync(o => o.Id == id, ct);
                if (order is null) return Results.NotFound();
                Concurrency.Expect(db, order, r.RowVersion);
            }

            var lines = r.Lines ?? [];
            var v = new Validator().Required("customerReference", r.CustomerReference, 100).MaxLength("remarks", r.Remarks, 1000)
                .Must(Enum.IsDefined(r.OrderType), "orderType", "Pick PO or work order.")
                .Must(r.ValidTo is null || r.ValidFrom is null || r.ValidTo >= r.ValidFrom, "validTo", "Must be on or after the start date.");
            if (!await db.Set<Company>().AnyAsync(c => c.Id == r.CompanyId, ct) || !await access.CanAccessCompanyAsync(r.CompanyId, ct)) v.Add("companyId", "Unknown company.");
            if (!await db.Set<Customer>().AnyAsync(c => c.Id == r.CustomerId, ct)) v.Add("customerId", "Unknown customer.");
            if (r.ProjectId is { } projectId && !await db.Set<Project>().AnyAsync(p => p.Id == projectId && p.CompanyId == r.CompanyId, ct)) v.Add("projectId", "Unknown project for this company.");
            for (var i = 0; i < lines.Count; i++)
            {
                v.Required($"lines[{i}].description", lines[i].Description, 500)
                    .Must(lines[i].Quantity > 0, $"lines[{i}].quantity", "Must be greater than zero.")
                    .Must(lines[i].Rate >= 0, $"lines[{i}].rate", "Cannot be negative.");
            }

            var approvedValue = r.ApprovedValue > 0 ? r.ApprovedValue : lines.Sum(l => Math.Round(l.Quantity * l.Rate, 2));
            v.Must(approvedValue > 0, "approvedValue", "Enter the approved value or add lines.");
            if (order is not null)
            {
                v.Must(order.Status is CustomerOrderStatus.Draft or CustomerOrderStatus.Active, "status", "Closed or cancelled orders cannot be edited.");
                if (order.Status == CustomerOrderStatus.Active)
                {
                    v.Must(order.CustomerId == r.CustomerId && order.CompanyId == r.CompanyId && order.OrderType == r.OrderType, "customerId",
                        "An active order's customer, company and type cannot change.");
                    v.Must(approvedValue >= order.BilledAmount, "approvedValue", $"Already billed {order.BilledAmount:0.00}; the value cannot be lower.");
                }
            }

            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            if (order is null)
            {
                order = new CustomerOrder { CustomerReference = "" };
                db.Add(order);
            }

            order.OrderType = r.OrderType;
            order.CustomerReference = r.CustomerReference.Trim();
            order.OrderDate = r.OrderDate;
            order.CompanyId = r.CompanyId;
            order.CustomerId = r.CustomerId;
            order.ProjectId = r.ProjectId;
            order.ValidFrom = r.ValidFrom;
            order.ValidTo = r.ValidTo;
            order.ApprovedValue = approvedValue;
            order.EnforceValue = r.EnforceValue ?? order.EnforceValue;
            order.Remarks = r.Remarks?.Trim();
            db.RemoveRange(order.Lines);
            order.Lines.Clear();
            for (var i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                var line = new CustomerOrderLine
                {
                    CustomerOrderId = order.Id, LineNo = i + 1, MaterialId = l.MaterialId, ServiceId = l.ServiceId, Description = l.Description.Trim(),
                    UomId = l.UomId, Quantity = l.Quantity, Rate = l.Rate, Amount = Math.Round(l.Quantity * l.Rate, 2, MidpointRounding.AwayFromZero),
                };
                order.Lines.Add(line);
                db.Add(line);
            }

            await db.SaveChangesAsync(ct);
            var dto = await ProjectOrders(db.Set<CustomerOrder>().AsNoTracking().Where(o => o.Id == order.Id)).SingleAsync(ct);
            return id is null ? Results.Created($"/api/v1/customer-orders/{order.Id}", dto) : Results.Ok(dto);
        }

        group.MapPost("/", (CustomerOrderRequest r, PlatformDbContext db, IAccessControl access, CancellationToken ct) => Save(null, r, db, access, ct))
            .RequirePermission(Permissions.Sales.OrdersManage);
        group.MapPut("/{id:guid}", (Guid id, CustomerOrderRequest r, PlatformDbContext db, IAccessControl access, CancellationToken ct) => Save(id, r, db, access, ct))
            .RequirePermission(Permissions.Sales.OrdersManage);

        group.MapPost("/{id:guid}/{action:regex(^(activate|close|cancel)$)}", async (Guid id, string action, ActionRequest? r, PlatformDbContext db,
            IAccessControl access, DocumentPeriods periods, INumberGenerator numbers, IAuditLog audit, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var order = await (await Orders(db, access, ct)).SingleOrDefaultAsync(o => o.Id == id, ct);
            if (order is null) return Results.NotFound();
            Concurrency.Expect(db, order, r?.RowVersion);
            switch (action)
            {
                case "activate":
                    Require(order.Status == CustomerOrderStatus.Draft, "Only draft orders can be activated.");
                    var customerCode = await db.Set<Customer>().Where(c => c.Id == order.CustomerId).Select(c => c.Code).SingleAsync(ct);
                    var context = await periods.ContextAsync(order.CompanyId, null, order.OrderDate, customerCode: customerCode, ct: ct);
                    order.OrderNo ??= await numbers.NextAsync(order.OrderType == CustomerOrderType.PurchaseOrder ? DocumentTypes.CustomerPo : DocumentTypes.WorkOrder, context, ct);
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
                    order.Status = CustomerOrderStatus.Cancelled;
                    break;
            }

            audit.Record("CustomerOrder", order.Id, action.ToUpperInvariant(), r?.Remarks);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(await ProjectOrders(db.Set<CustomerOrder>().AsNoTracking().Where(o => o.Id == id)).SingleAsync(ct));
        }).RequirePermission(Permissions.Sales.OrdersManage);
    }

    // ---------- Invoices ----------

    private static Task<IQueryable<Invoice>> Invoices(PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        Visible<Invoice>(db, access, (q, allowed) => q.Where(i => allowed.Contains(i.CompanyId)), ct);

    private static async Task<InvoiceDto?> InvoiceDetail(PlatformDbContext db, Guid id, CancellationToken ct)
    {
        var dto = await db.Set<Invoice>().AsNoTracking().Where(i => i.Id == id).Select(i => new InvoiceDto(
            i.Id, i.InvoiceNo, i.InvoiceDate, i.DueDate, i.CompanyId, i.Company!.LegalName, i.Company.TaxRegistrationNo, i.BranchId,
            i.CustomerId, i.Customer!.Code, i.CustomerName, i.CustomerTaxNo,
            new AddressSnapshot(i.BillingAddress.Line1, i.BillingAddress.Line2, i.BillingAddress.City, i.BillingAddress.State, i.BillingAddress.PostalCode, i.BillingAddress.Country),
            i.PlaceOfSupply, i.SupplyType, i.CustomerOrderId, i.CustomerOrder == null ? null : i.CustomerOrder.OrderNo,
            i.CustomerOrder == null ? null : i.CustomerOrder.CustomerReference, i.ProjectId, i.Project == null ? null : i.Project.Code,
            i.Subtotal, i.DiscountTotal, i.TaxableTotal, i.AdditionTotal, i.GrossTotal, i.DeductionTotal, i.NetTotal, i.ReceivedAmount,
            i.NetTotal - i.ReceivedAmount - i.CreditedAmount, i.Remarks, i.Terms, i.Status, i.PendingApprovalLevel, i.ApprovedAt, i.PostedAt, i.CancelReason,
            i.Lines.OrderBy(l => l.LineNo).Select(l => new InvoiceLineDto(l.LineNo, l.ItemKind, l.MaterialId, l.ServiceId, l.BrandId, l.Description, l.HsnSac,
                l.UomId, l.Uom == null ? null : l.Uom.Code, l.Quantity, l.Rate, l.DiscountPercent, l.DiscountAmount, l.TaxableAmount, l.TaxCategoryId,
                l.TaxAmount, l.LineTotal)).ToList(),
            i.TaxLines.OrderBy(t => t.Kind).ThenBy(t => t.LineNo).ThenBy(t => t.Code)
                .Select(t => new InvoiceTaxLineDto(t.LineNo, t.Kind, t.TaxId, t.Code, t.Name, t.Rate, t.BaseAmount, t.Amount)).ToList(),
            new List<InvoiceAllocationDto>(), i.RowVersion, i.CreditedAmount, null, null, null)).SingleOrDefaultAsync(ct);
        if (dto is null) return null;

        var allocations = await (from a in db.Set<ReceiptAllocation>().AsNoTracking()
                                 join r in db.Set<Receipt>() on a.ReceiptId equals r.Id
                                 where a.InvoiceId == id
                                 orderby a.CreatedAt
                                 select new InvoiceAllocationDto(r.Id, r.ReceiptNo, a.AllocatedOn, a.Amount, a.IsReversed)).ToListAsync(ct);
        var creditNotes = await db.Set<CreditNote>().AsNoTracking().Where(n => n.InvoiceId == id).OrderBy(n => n.CreatedAt)
            .Select(n => new InvoiceCreditNoteDto(n.Id, n.CreditNoteNo, n.CreditNoteDate, n.NetTotal, n.Status)).ToListAsync(ct);
        var bankAccounts = await db.Set<CompanyBankAccount>().AsNoTracking()
            .Where(b => b.CompanyId == dto.CompanyId && b.UseForReceipts && b.Status == RecordStatus.Active).OrderBy(b => b.CreatedAt)
            .Select(b => new InvoiceBankAccountDto(b.Id, b.BankName, b.BranchName, b.AccountName, b.AccountNo, b.Ifsc)).ToListAsync(ct);
        return dto with { Allocations = allocations, CreditNotes = creditNotes, BankAccounts = bankAccounts, Customer = await BilledCustomer(db, id, ct) };
    }

    /// <summary>The customer as billed on the invoice; only the contact details, PAN and delivery address come from the master.</summary>
    private static async Task<PartyDto?> BilledCustomer(PlatformDbContext db, Guid invoiceId, CancellationToken ct)
    {
        var billed = await db.Set<Invoice>().AsNoTracking().Where(i => i.Id == invoiceId).Select(i => new
        {
            i.CustomerId, i.CustomerName, i.CustomerTaxNo,
            Address = new AddressModel(i.BillingAddress.Line1, i.BillingAddress.Line2, i.BillingAddress.City, i.BillingAddress.State, i.BillingAddress.PostalCode, i.BillingAddress.Country),
        }).SingleAsync(ct);
        return await PartyDetails.CustomerAsync(db, billed.CustomerId, ct) is { } customer
            ? customer with { Name = billed.CustomerName, TaxRegistrationNo = billed.CustomerTaxNo, Address = billed.Address }
            : null;
    }

    private static void MapInvoices(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/invoices").WithTags("Invoices");

        group.MapGet("/", async ([AsParameters] PageQuery page, Guid? customerId, Guid? projectId, Guid? customerOrderId, InvoiceStatus? status,
            DateOnly? from, DateOnly? to, bool? overdue, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var q = (await Invoices(db, access, ct)).AsNoTracking();
            if (customerId is not null) q = q.Where(i => i.CustomerId == customerId);
            if (projectId is not null) q = q.Where(i => i.ProjectId == projectId);
            if (customerOrderId is not null) q = q.Where(i => i.CustomerOrderId == customerOrderId);
            if (status is not null) q = q.Where(i => i.Status == status);
            if (from is not null) q = q.Where(i => i.InvoiceDate >= from);
            if (to is not null) q = q.Where(i => i.InvoiceDate <= to);
            if (overdue == true)
            {
                var today = Today(clock);
                q = q.Where(i => (i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.PartiallyPaid) && i.DueDate < today);
            }

            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(i => EF.Functions.ILike(i.InvoiceNo ?? "", term) || EF.Functions.ILike(i.CustomerName, term));
            }

            return await q.OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id)
                .Select(i => new InvoiceSummaryDto(i.Id, i.InvoiceNo, i.InvoiceDate, i.DueDate, i.Customer!.Code, i.CustomerName,
                    i.Project == null ? null : i.Project.Code, i.CustomerOrder == null ? null : i.CustomerOrder.OrderNo,
                    i.TaxableTotal, i.GrossTotal, i.NetTotal, i.NetTotal - i.ReceivedAmount - i.CreditedAmount, i.Status, i.RowVersion))
                .ToPagedAsync(page, ct);
        }).RequirePermission(View, Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesApprove);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            await (await Invoices(db, access, ct)).AnyAsync(i => i.Id == id, ct) ? Results.Ok(await InvoiceDetail(db, id, ct)) : Results.NotFound())
            .RequirePermission(View, Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesApprove);

        group.MapPost("/", async (InvoiceRequest r, PlatformDbContext db, InvoiceService service, CancellationToken ct) =>
        {
            var invoice = new Invoice();
            var v = await service.ApplyAsync(invoice, r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            db.Add(invoice);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/invoices/{invoice.Id}", await InvoiceDetail(db, invoice.Id, ct));
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        group.MapPut("/{id:guid}", async (Guid id, InvoiceRequest r, PlatformDbContext db, IAccessControl access, InvoiceService service, CancellationToken ct) =>
        {
            var invoice = await LoadInvoice(db, access, id, ct);
            if (invoice is null) return Results.NotFound();
            Concurrency.Expect(db, invoice, r.RowVersion);
            var v = await service.ApplyAsync(invoice, r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await InvoiceDetail(db, id, ct));
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var invoice = await LoadInvoice(db, access, id, ct);
            if (invoice is null) return Results.NotFound();
            Require(invoice.Status == InvoiceStatus.Draft && invoice.InvoiceNo is null, "Only unnumbered drafts can be deleted. Cancel the invoice instead.");
            db.Remove(invoice);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        void Action(string name, string[] permissions, Func<InvoiceService, Invoice, ActionRequest, CancellationToken, Task> run) =>
            group.MapPost($"/{{id:guid}}/{name}", async (Guid id, ActionRequest? r, PlatformDbContext db, IAccessControl access, InvoiceService service, CancellationToken ct) =>
            {
                r ??= new ActionRequest(null, null);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var invoice = await LoadInvoice(db, access, id, ct);
                if (invoice is null) return Results.NotFound();
                Concurrency.Expect(db, invoice, r.RowVersion);
                await run(service, invoice, r, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await InvoiceDetail(db, id, ct));
            }).RequirePermission(permissions);

        Action("submit", [Permissions.Sales.InvoicesManage], (s, i, _, ct) => s.SubmitAsync(i, ct));
        Action("approve", [Permissions.Sales.InvoicesApprove, Permissions.Sales.InvoicesManage], (s, i, r, ct) => s.ApproveAsync(i, r.Remarks, ct));
        Action("return", [Permissions.Sales.InvoicesApprove, Permissions.Sales.InvoicesManage], (s, i, r, ct) => s.ReturnAsync(i, r.Remarks, ct));
        Action("post", [Permissions.Sales.InvoicesApprove], (s, i, _, ct) => s.PostAsync(i, ct));
        Action("cancel", [Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesCancel], (s, i, r, ct) => s.CancelAsync(i, r.Remarks, ct));
    }

    private static async Task<Invoice?> LoadInvoice(PlatformDbContext db, IAccessControl access, Guid id, CancellationToken ct) =>
        await (await Invoices(db, access, ct)).Include(i => i.Lines).Include(i => i.TaxLines).SingleOrDefaultAsync(i => i.Id == id, ct);

    // ---------- Credit notes ----------

    private static async Task<CreditNoteDto?> CreditNoteDetail(PlatformDbContext db, Guid id, CancellationToken ct)
    {
        var dto = await db.Set<CreditNote>().AsNoTracking().Where(n => n.Id == id).Select(n => new CreditNoteDto(
            n.Id, n.CreditNoteNo, n.CreditNoteDate, n.CompanyId, n.CustomerId, n.Customer!.Code, n.Customer.LegalName, n.InvoiceId, n.Invoice!.InvoiceNo,
            n.Invoice.InvoiceDate, n.ProjectId, n.Invoice.Project == null ? null : n.Invoice.Project.Code, n.Reason, n.SupplyType, n.TaxableTotal,
            n.AdditionTotal, n.GrossTotal, n.DeductionTotal, n.NetTotal, n.Status, n.PostedAt, n.CancelReason,
            n.Lines.OrderBy(l => l.LineNo).Select(l => new CreditNoteLineDto(l.LineNo, l.InvoiceLineNo, l.Description, l.HsnSac, l.Quantity, l.TaxableAmount,
                l.TaxAmount, l.LineTotal, n.Invoice.Lines.Where(x => x.LineNo == l.InvoiceLineNo).Select(x => x.Uom == null ? null : x.Uom.Code).FirstOrDefault())).ToList(),
            n.TaxLines.OrderBy(t => t.Kind).ThenBy(t => t.LineNo).ThenBy(t => t.Code)
                .Select(t => new InvoiceTaxLineDto(t.LineNo, t.Kind, t.TaxId, t.Code, t.Name, t.Rate, t.BaseAmount, t.Amount)).ToList(),
            n.RowVersion, n.Invoice.PlaceOfSupply, null)).SingleOrDefaultAsync(ct);
        return dto is null ? null : dto with { Customer = await BilledCustomer(db, dto.InvoiceId, ct) };
    }

    private static void MapCreditNotes(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/credit-notes").WithTags("Credit notes");
        Task<IQueryable<CreditNote>> Notes(PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            Visible<CreditNote>(db, access, (q, allowed) => q.Where(n => allowed.Contains(n.CompanyId)), ct);
        async Task<CreditNote?> Load(PlatformDbContext db, IAccessControl access, Guid id, CancellationToken ct) =>
            await (await Notes(db, access, ct)).Include(n => n.Lines).Include(n => n.TaxLines).SingleOrDefaultAsync(n => n.Id == id, ct);
        string[] view = [View, Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesApprove];

        group.MapGet("/", async ([AsParameters] PageQuery page, Guid? customerId, Guid? invoiceId, CreditNoteStatus? status, DateOnly? from, DateOnly? to,
            PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = (await Notes(db, access, ct)).AsNoTracking();
            if (customerId is not null) q = q.Where(n => n.CustomerId == customerId);
            if (invoiceId is not null) q = q.Where(n => n.InvoiceId == invoiceId);
            if (status is not null) q = q.Where(n => n.Status == status);
            if (from is not null) q = q.Where(n => n.CreditNoteDate >= from);
            if (to is not null) q = q.Where(n => n.CreditNoteDate <= to);
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(n => EF.Functions.ILike(n.CreditNoteNo ?? "", term) || EF.Functions.ILike(n.Invoice!.InvoiceNo ?? "", term)
                    || EF.Functions.ILike(n.Customer!.LegalName, term) || EF.Functions.ILike(n.Reason, term));
            }

            return await q.OrderByDescending(n => n.CreditNoteDate).ThenByDescending(n => n.Id)
                .Select(n => new CreditNoteSummaryDto(n.Id, n.CreditNoteNo, n.CreditNoteDate, n.Customer!.Code, n.Customer.LegalName, n.Invoice!.InvoiceNo,
                    n.Reason, n.TaxableTotal, n.NetTotal, n.Status))
                .ToPagedAsync(page, ct);
        }).RequirePermission(view);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            await (await Notes(db, access, ct)).AnyAsync(n => n.Id == id, ct) ? Results.Ok(await CreditNoteDetail(db, id, ct)) : Results.NotFound())
            .RequirePermission(view);

        group.MapPost("/", async (CreditNoteRequest r, PlatformDbContext db, CreditNoteService service, CancellationToken ct) =>
        {
            var note = new CreditNote { Reason = "" };
            var v = await service.ApplyAsync(note, r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            db.Add(note);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/credit-notes/{note.Id}", await CreditNoteDetail(db, note.Id, ct));
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        group.MapPut("/{id:guid}", async (Guid id, CreditNoteRequest r, PlatformDbContext db, IAccessControl access, CreditNoteService service, CancellationToken ct) =>
        {
            var note = await Load(db, access, id, ct);
            if (note is null) return Results.NotFound();
            Concurrency.Expect(db, note, r.RowVersion);
            var v = await service.ApplyAsync(note, r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await CreditNoteDetail(db, id, ct));
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var note = await Load(db, access, id, ct);
            if (note is null) return Results.NotFound();
            Require(note.Status == CreditNoteStatus.Draft && note.CreditNoteNo is null, "Only unnumbered drafts can be deleted. Cancel the credit note instead.");
            db.Remove(note);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        void Action(string name, string[] permissions, Func<CreditNoteService, CreditNote, ActionRequest, CancellationToken, Task> run) =>
            group.MapPost($"/{{id:guid}}/{name}", async (Guid id, ActionRequest? r, PlatformDbContext db, IAccessControl access, CreditNoteService service, CancellationToken ct) =>
            {
                r ??= new ActionRequest(null, null);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var note = await Load(db, access, id, ct);
                if (note is null) return Results.NotFound();
                Concurrency.Expect(db, note, r.RowVersion);
                await run(service, note, r, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await CreditNoteDetail(db, id, ct));
            }).RequirePermission(permissions);

        Action("post", [Permissions.Sales.InvoicesApprove], (s, n, _, ct) => s.PostAsync(n, ct));
        Action("cancel", [Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesCancel], (s, n, r, ct) => s.CancelAsync(n, r.Remarks, ct));
    }

    // ---------- Receipts ----------

    private static async Task<ReceiptDto?> ReceiptDetail(PlatformDbContext db, Guid id, CancellationToken ct)
    {
        var dto = await db.Set<Receipt>().AsNoTracking().Where(r => r.Id == id).Select(r => new ReceiptDto(
            r.Id, r.ReceiptNo, r.ReceiptDate, r.CompanyId, r.CustomerId, r.Customer!.Code, r.Customer.LegalName, r.ProjectId, r.Mode, r.InstrumentNo,
            r.InstrumentDate, r.BankName, r.Amount, r.AllocatedAmount, r.Amount - r.AllocatedAmount, r.Remarks, r.Status, r.CancelReason,
            r.Allocations.OrderBy(a => a.CreatedAt).Select(a => new ReceiptAllocationDto(a.Id, a.InvoiceId, a.Invoice!.InvoiceNo, a.AllocatedOn, a.Amount, a.IsReversed)).ToList(),
            r.RowVersion, null)).SingleOrDefaultAsync(ct);
        return dto is null ? null : dto with { Customer = await PartyDetails.CustomerAsync(db, dto.CustomerId, ct) };
    }

    private static void MapReceipts(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/receipts").WithTags("Receipts");
        Task<IQueryable<Receipt>> Receipts(PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            Visible<Receipt>(db, access, (q, allowed) => q.Where(r => allowed.Contains(r.CompanyId)), ct);

        group.MapGet("/", async ([AsParameters] PageQuery page, Guid? customerId, ReceiptStatus? status, bool? unallocated, DateOnly? from, DateOnly? to,
            PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = (await Receipts(db, access, ct)).AsNoTracking();
            if (customerId is not null) q = q.Where(r => r.CustomerId == customerId);
            if (status is not null) q = q.Where(r => r.Status == status);
            if (unallocated == true) q = q.Where(r => r.Status == ReceiptStatus.Posted && r.Amount > r.AllocatedAmount);
            if (from is not null) q = q.Where(r => r.ReceiptDate >= from);
            if (to is not null) q = q.Where(r => r.ReceiptDate <= to);
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(r => EF.Functions.ILike(r.ReceiptNo, term) || EF.Functions.ILike(r.InstrumentNo ?? "", term) || EF.Functions.ILike(r.Customer!.LegalName, term));
            }

            return await q.OrderByDescending(r => r.ReceiptDate).ThenByDescending(r => r.Id)
                .Select(r => new ReceiptSummaryDto(r.Id, r.ReceiptNo, r.ReceiptDate, r.Customer!.Code, r.Customer.LegalName, r.Mode, r.InstrumentNo,
                    r.Amount, r.Amount - r.AllocatedAmount, r.Status))
                .ToPagedAsync(page, ct);
        }).RequirePermission(View, Permissions.Sales.ReceiptsManage);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            await (await Receipts(db, access, ct)).AnyAsync(r => r.Id == id, ct) ? Results.Ok(await ReceiptDetail(db, id, ct)) : Results.NotFound())
            .RequirePermission(View, Permissions.Sales.ReceiptsManage);

        group.MapPost("/", async (ReceiptRequest request, PlatformDbContext db, ReceiptService service, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var (receipt, v) = await service.CreateAsync(request, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Created($"/api/v1/receipts/{receipt!.Id}", await ReceiptDetail(db, receipt.Id, ct));
        }).RequirePermission(Permissions.Sales.ReceiptsManage);

        async Task<IResult> Run(Guid id, uint? rowVersion, PlatformDbContext db, IAccessControl access, Func<Receipt, Task> run, CancellationToken ct)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var receipt = await (await Receipts(db, access, ct)).Include(r => r.Allocations).SingleOrDefaultAsync(r => r.Id == id, ct);
            if (receipt is null) return Results.NotFound();
            Concurrency.Expect(db, receipt, rowVersion);
            await run(receipt);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(await ReceiptDetail(db, id, ct));
        }

        group.MapPost("/{id:guid}/allocate", (Guid id, AllocateRequest r, PlatformDbContext db, IAccessControl access, ReceiptService service, CancellationToken ct) =>
            Run(id, r.RowVersion, db, access, receipt => service.AllocateAsync(receipt, r.Allocations, ct), ct))
            .RequirePermission(Permissions.Sales.ReceiptsManage);

        group.MapPost("/{id:guid}/allocations/{allocationId:guid}/reverse", (Guid id, Guid allocationId, ActionRequest r, PlatformDbContext db,
            IAccessControl access, ReceiptService service, CancellationToken ct) =>
            Run(id, r.RowVersion, db, access, receipt => service.ReverseAllocationAsync(receipt, allocationId, r.Remarks, ct), ct))
            .RequirePermission(Permissions.Sales.ReceiptsManage);

        group.MapPost("/{id:guid}/cancel", (Guid id, ActionRequest r, PlatformDbContext db, IAccessControl access, ReceiptService service, CancellationToken ct) =>
            Run(id, r.RowVersion, db, access, receipt => service.CancelAsync(receipt, r.Remarks, ct), ct))
            .RequirePermission(Permissions.Sales.ReceiptsManage);
    }

    // ---------- Receivables ----------

    private static void MapReceivables(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/receivables").WithTags("Receivables");

        group.MapGet("/", async (Guid? customerId, Guid? companyId, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var today = Today(clock);
            var q = (await Invoices(db, access, ct)).AsNoTracking()
                .Where(i => (i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.PartiallyPaid) && i.NetTotal > i.ReceivedAmount + i.CreditedAmount);
            if (customerId is not null) q = q.Where(i => i.CustomerId == customerId);
            if (companyId is not null) q = q.Where(i => i.CompanyId == companyId);
            var rows = await q.OrderBy(i => i.DueDate)
                .Select(i => new { i.Id, i.InvoiceNo, i.InvoiceDate, i.DueDate, i.CustomerId, CustomerCode = i.Customer!.Code, i.CustomerName,
                    ProjectCode = i.Project == null ? null : i.Project.Code, i.NetTotal, i.ReceivedAmount, i.CreditedAmount })
                .ToListAsync(ct);
            return rows.Select(i => new ReceivableDto(i.Id, i.InvoiceNo, i.InvoiceDate, i.DueDate, i.CustomerId, i.CustomerCode, i.CustomerName, i.ProjectCode,
                i.NetTotal, i.NetTotal - i.ReceivedAmount - i.CreditedAmount, Math.Max(0, today.DayNumber - i.DueDate.DayNumber))).ToList();
        }).RequirePermission(View, Permissions.Sales.ReceiptsManage, Permissions.Reports.View);

        group.MapGet("/ageing", async (Guid? companyId, PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var today = Today(clock);
            var q = (await Invoices(db, access, ct)).AsNoTracking()
                .Where(i => (i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.PartiallyPaid) && i.NetTotal > i.ReceivedAmount + i.CreditedAmount);
            if (companyId is not null) q = q.Where(i => i.CompanyId == companyId);
            // Bucketed in the database: one row per customer instead of every open invoice.
            var (d30, d60, d90) = (today.AddDays(-30), today.AddDays(-60), today.AddDays(-90));
            var open = await q.GroupBy(i => new { i.CustomerId, i.Customer!.Code, i.Customer.LegalName })
                .Select(g => new
                {
                    g.Key.CustomerId, g.Key.Code, Name = g.Key.LegalName,
                    Current = g.Sum(i => i.DueDate >= today ? i.NetTotal - i.ReceivedAmount - i.CreditedAmount : 0),
                    Days30 = g.Sum(i => i.DueDate < today && i.DueDate >= d30 ? i.NetTotal - i.ReceivedAmount - i.CreditedAmount : 0),
                    Days60 = g.Sum(i => i.DueDate < d30 && i.DueDate >= d60 ? i.NetTotal - i.ReceivedAmount - i.CreditedAmount : 0),
                    Days90 = g.Sum(i => i.DueDate < d60 && i.DueDate >= d90 ? i.NetTotal - i.ReceivedAmount - i.CreditedAmount : 0),
                    Over90 = g.Sum(i => i.DueDate < d90 ? i.NetTotal - i.ReceivedAmount - i.CreditedAmount : 0),
                    Total = g.Sum(i => i.NetTotal - i.ReceivedAmount - i.CreditedAmount),
                })
                .ToDictionaryAsync(x => x.CustomerId, ct);

            var receipts = (await Visible<Receipt>(db, access, (r, allowed) => r.Where(x => allowed.Contains(x.CompanyId)), ct)).AsNoTracking()
                .Where(r => r.Status == ReceiptStatus.Posted && r.Amount > r.AllocatedAmount);
            if (companyId is not null) receipts = receipts.Where(r => r.CompanyId == companyId);
            var advances = await receipts.GroupBy(r => new { r.CustomerId, r.Customer!.Code, r.Customer.LegalName })
                .Select(g => new { g.Key.CustomerId, g.Key.Code, Name = g.Key.LegalName, Amount = g.Sum(r => r.Amount - r.AllocatedAmount) }).ToListAsync(ct);

            var advance = advances.ToDictionary(a => a.CustomerId);
            var customers = open.Values.Select(o => (o.CustomerId, o.Code, o.Name)).Concat(advances.Select(a => (a.CustomerId, a.Code, a.Name))).Distinct();
            return customers.Select(c =>
            {
                var o = open.GetValueOrDefault(c.CustomerId);
                return new AgeingDto(c.CustomerId, c.Code, c.Name, o?.Current ?? 0, o?.Days30 ?? 0, o?.Days60 ?? 0, o?.Days90 ?? 0, o?.Over90 ?? 0, o?.Total ?? 0,
                    advance.GetValueOrDefault(c.CustomerId)?.Amount ?? 0);
            }).OrderByDescending(a => a.Total).ToList();
        }).RequirePermission(View, Permissions.Sales.ReceiptsManage, Permissions.Reports.View);
    }

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
