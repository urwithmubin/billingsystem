using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Messaging;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Endpoints;

internal static class QuoteEndpoints
{
    private static readonly string[] CanView = [Permissions.Sales.View, Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage];
    private static readonly string[] CanManage = [Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage];

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/quotes").WithTags("Quotes");
        group.MapGet("/", ListAsync).RequirePermission(CanView);
        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, SalesPricing pricing, TimeProvider clock, CancellationToken ct) =>
            await (await VisibleAsync(db, access, ct)).AnyAsync(q => q.Id == id, ct) ? Results.Ok(await DetailAsync(id, db, pricing, clock, ct)) : Results.NotFound())
            .RequirePermission(CanView);

        group.MapPost("/", (QuoteRequest r, PlatformDbContext db, IAccessControl access, QuoteService service, SalesPricing pricing, TimeProvider clock, CancellationToken ct) =>
            SaveAsync(null, r, db, access, service, pricing, clock, ct)).RequirePermission(CanManage);
        group.MapPut("/{id:guid}", (Guid id, QuoteRequest r, PlatformDbContext db, IAccessControl access, QuoteService service, SalesPricing pricing, TimeProvider clock,
            CancellationToken ct) => SaveAsync(id, r, db, access, service, pricing, clock, ct)).RequirePermission(CanManage);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var quote = await (await VisibleAsync(db, access, ct)).SingleOrDefaultAsync(q => q.Id == id, ct);
            if (quote is null) return Results.NotFound();
            if (quote.Status != QuoteStatus.Draft) throw new BusinessRuleException("Only draft quotes can be deleted. Mark this one as declined instead.");
            db.Remove(quote);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(CanManage);

        group.MapPost("/{id:guid}/{action:regex(^(sent|accept|decline|reopen)$)}", ActAsync).RequirePermission(CanManage);
        group.MapGet("/{id:guid}/send", async (Guid id, PlatformDbContext db, IAccessControl access, MessagingService messaging, CancellationToken ct) =>
            await (await VisibleAsync(db, access, ct)).Where(q => q.Id == id).Select(q => new { q.Customer!.Email }).SingleOrDefaultAsync(ct) is { } customer
                ? Results.Ok(new { Email = await messaging.EmailAsync(ct) is not null, CustomerEmail = customer.Email })
                : Results.NotFound()).RequirePermission(CanManage);
        group.MapPost("/{id:guid}/send", SendAsync).RequirePermission(CanManage);
        MapSettings(group);
    }

    private static async Task<IQueryable<Quote>> VisibleAsync(PlatformDbContext db, IAccessControl access, CancellationToken ct)
    {
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        return allowed is null ? db.Set<Quote>() : db.Set<Quote>().Where(q => allowed.Contains(q.CompanyId));
    }

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private sealed record QuoteExportRow(string QuoteNo, DateOnly QuoteDate, DateOnly? ValidUntil, string? ReferenceNo, string CustomerCode, string CustomerName,
        string? Project, QuoteStatus Status, decimal TaxableValue, decimal Tax, decimal Total, string CustomFields);

    private static async Task<IResult> ListAsync([AsParameters] PageQuery page, Guid? customerId, QuoteStatus? status, DateOnly? from, DateOnly? to, string? sort, bool? desc,
        Guid[]? ids, string? format, PlatformDbContext db, IAccessControl access, QuoteService service, TimeProvider clock, CancellationToken ct)
    {
        var today = Today(clock);
        var q = (await VisibleAsync(db, access, ct)).AsNoTracking();
        if (customerId is not null) q = q.Where(x => x.CustomerId == customerId);
        if (status is QuoteStatus.Expired) q = q.Where(x => x.Status == QuoteStatus.Sent && x.ValidUntil < today);
        else if (status is QuoteStatus.Sent) q = q.Where(x => x.Status == QuoteStatus.Sent && (x.ValidUntil == null || x.ValidUntil >= today));
        else if (status is not null) q = q.Where(x => x.Status == status);
        if (from is not null) q = q.Where(x => x.QuoteDate >= from);
        if (to is not null) q = q.Where(x => x.QuoteDate <= to);
        if (ids is { Length: > 0 }) q = q.Where(x => ids.Contains(x.Id));
        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            var term = $"%{page.Search.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.QuoteNo, term) || EF.Functions.ILike(x.CustomerName, term) || EF.Functions.ILike(x.ReferenceNo ?? "", term)
                || EF.Functions.ILike(x.Subject ?? "", term));
        }

        var rows = (sort switch
        {
            "number" => q.Sorted(x => x.QuoteNo, desc),
            "customer" => q.Sorted(x => x.CustomerName, desc),
            "amount" => q.Sorted(x => x.GrossTotal, desc),
            "validUntil" => q.Sorted(x => x.ValidUntil, desc),
            "created" => q.Sorted(x => x.CreatedAt, desc),
            _ => q.Sorted(x => x.QuoteDate, desc ?? true),
        }).Select(x => new QuoteSummaryDto(x.Id, x.QuoteDate, x.QuoteNo, x.ReferenceNo, x.Customer!.Code, x.CustomerName, x.Project == null ? null : x.Project.Code,
            x.ValidUntil, x.Status == QuoteStatus.Sent && x.ValidUntil < today ? QuoteStatus.Expired : x.Status, x.TaxableTotal, x.GrossTotal, x.EmailedAt != null, x.CustomFields));
        if (format is null) return Results.Ok(await rows.ToPagedAsync(page, ct));

        var fields = (await service.FieldsAsync(ct)).Where(f => f.IsActive).ToList();
        var all = await rows.Take(SalesLists.MaxExport + 1).ToListAsync(ct);
        if (all.Count > SalesLists.MaxExport) throw new BusinessRuleException($"The list has more than {SalesLists.MaxExport:N0} rows. Narrow it with a filter first.");
        return Export.File(all.Select(x => new QuoteExportRow(x.QuoteNo, x.QuoteDate, x.ValidUntil, x.ReferenceNo, x.CustomerCode, x.CustomerName, x.ProjectCode, x.Status,
                x.TaxableTotal, x.GrossTotal - x.TaxableTotal, x.GrossTotal,
                string.Join("; ", fields.Where(f => x.CustomFields.ContainsKey(f.Id.ToString())).Select(f => $"{f.Label}: {x.CustomFields[f.Id.ToString()]}")))), format, "quotes")
            ?? Results.Problem(title: "Use xlsx or csv.", statusCode: 400);
    }

    private static async Task<IResult> SaveAsync(Guid? id, QuoteRequest r, PlatformDbContext db, IAccessControl access, QuoteService service, SalesPricing pricing,
        TimeProvider clock, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var quote = new Quote();
        if (id is not null)
        {
            var existing = await (await VisibleAsync(db, access, ct)).Include(q => q.Lines).Include(q => q.TaxLines).AsSplitQuery().SingleOrDefaultAsync(q => q.Id == id, ct);
            if (existing is null) return Results.NotFound();
            quote = existing;
            Concurrency.Expect(db, quote, r.RowVersion);
        }

        var v = await service.ApplyAsync(quote, r, await service.FieldsAsync(ct), number: true, ct);
        if (!v.IsValid) return Results.ValidationProblem(v.Errors);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var dto = await DetailAsync(quote.Id, db, pricing, clock, ct);
        return id is null ? Results.Created($"/api/v1/quotes/{quote.Id}", dto) : Results.Ok(dto);
    }

    private static async Task<IResult> ActAsync(Guid id, string action, ActionRequest? r, PlatformDbContext db, IAccessControl access, IAuditLog audit, SalesPricing pricing,
        TimeProvider clock, CancellationToken ct)
    {
        var quote = await (await VisibleAsync(db, access, ct)).SingleOrDefaultAsync(q => q.Id == id, ct);
        if (quote is null) return Results.NotFound();
        Concurrency.Expect(db, quote, r?.RowVersion);
        (quote.Status, var allowed) = action switch
        {
            "sent" => (QuoteStatus.Sent, quote.Status is QuoteStatus.Draft),
            "accept" => (QuoteStatus.Accepted, quote.Status is QuoteStatus.Sent),
            "decline" => (QuoteStatus.Declined, quote.Status is QuoteStatus.Sent or QuoteStatus.Accepted),
            _ => (QuoteStatus.Sent, quote.Status is QuoteStatus.Accepted or QuoteStatus.Declined),
        };
        if (!allowed) throw new BusinessRuleException("The quote's status has changed. Refresh the page.");
        quote.DeclineReason = action == "decline" ? SalesPricing.Clean(r?.Remarks) : null;
        if (quote.DeclineReason?.Length > 500) return Results.ValidationProblem(new Dictionary<string, string[]> { ["remarks"] = ["Must be at most 500 characters."] });
        audit.Record("Quote", quote.Id, action.ToUpperInvariant(), quote.DeclineReason);
        await db.SaveChangesAsync(ct);
        return Results.Ok(await DetailAsync(id, db, pricing, clock, ct));
    }

    private static async Task<IResult> SendAsync(Guid id, QuoteSendRequest r, PlatformDbContext db, IAccessControl access, MessagingService messaging, IEmailOutbox outbox,
        IAuditLog audit, TimeProvider clock, CancellationToken ct)
    {
        var quote = await (await VisibleAsync(db, access, ct)).Include(q => q.Lines).Include(q => q.Company!).ThenInclude(c => c.BaseCurrency).SingleOrDefaultAsync(q => q.Id == id, ct);
        if (quote is null) return Results.NotFound();
        if (quote.Status is not (QuoteStatus.Draft or QuoteStatus.Sent)) throw new BusinessRuleException("Only draft and sent quotes can be e-mailed.");
        // Customers hear from the business itself, never from the platform's address.
        if (await messaging.EmailAsync(ct) is null) throw new BusinessRuleException(MessagingService.NoEmailAccount);
        var to = r.To?.Trim() ?? "";
        var v = new Validator().MaxLength("note", r.Note, 1000).Must(MessagingEndpoints.MailAddress(to), "to", "Enter an e-mail address.");
        if (!v.IsValid) return Results.ValidationProblem(v.Errors);

        var company = quote.Company!.TradeName is { Length: > 0 } trade ? trade : quote.Company.LegalName;
        string Money(decimal amount) => InvoiceSendEndpoints.Money(amount, quote.Company.BaseCurrency!.Code);
        static string Day(DateOnly d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        outbox.Enqueue(to, $"Quote {quote.QuoteNo} from {company}",
            $"Hello {quote.CustomerName},\n\n{(string.IsNullOrWhiteSpace(r.Note) ? "" : $"{r.Note.Trim()}\n\n")}Here is our quote:\n\n" +
            $"Quote number: {quote.QuoteNo}\nQuote date: {Day(quote.QuoteDate)}\n" + (quote.ValidUntil is { } until ? $"Valid until: {Day(until)}\n" : "") + "\n" +
            string.Concat(quote.Lines.OrderBy(l => l.LineNo).Select(l => $"  {l.Description}, {l.Quantity:0.######} x {Money(l.Rate)}: {Money(l.TaxableAmount)}\n")) +
            $"\nBefore tax: {Money(quote.TaxableTotal)}\nTax: {Money(quote.AdditionTotal)}\nTotal: {Money(quote.GrossTotal)}\n\n" +
            (quote.Terms is null ? "" : $"Terms:\n{quote.Terms}\n\n") + $"{company}\n", "quote.sent");
        if (quote.Status == QuoteStatus.Draft) quote.Status = QuoteStatus.Sent;
        quote.EmailedAt = clock.GetUtcNow();
        audit.Record("Quote", quote.Id, "SEND", $"E-mail to {to}");
        await db.SaveChangesAsync(ct);
        return Results.Accepted();
    }

    private static async Task<QuoteDto> DetailAsync(Guid id, PlatformDbContext db, SalesPricing pricing, TimeProvider clock, CancellationToken ct)
    {
        var q = await db.Set<Quote>().AsNoTracking().Include(x => x.Lines).ThenInclude(l => l.Uom).Include(x => x.TaxLines).Include(x => x.Customer).Include(x => x.Project)
            .AsSplitQuery().SingleAsync(x => x.Id == id, ct);
        return await pricing.ToDtoAsync(new QuoteDto
        {
            QuoteNo = q.QuoteNo, QuoteDate = q.QuoteDate, ValidUntil = q.ValidUntil, ReferenceNo = q.ReferenceNo, Subject = q.Subject,
            Status = q.Status == QuoteStatus.Sent && q.ValidUntil < Today(clock) ? QuoteStatus.Expired : q.Status, EmailedAt = q.EmailedAt, DeclineReason = q.DeclineReason,
            CustomFields = q.CustomFields,
            Orders = await db.Set<CustomerOrder>().AsNoTracking().Where(o => o.QuoteId == id).OrderBy(o => o.CreatedAt)
                .Select(o => new LinkedDocumentDto(o.Id, o.OrderNo, o.OrderDate, (int)o.Status)).ToListAsync(ct),
            Invoices = await db.Set<Invoice>().AsNoTracking().Where(i => i.QuoteId == id).OrderBy(i => i.CreatedAt)
                .Select(i => new LinkedDocumentDto(i.Id, i.InvoiceNo, i.InvoiceDate, (int)i.Status)).ToListAsync(ct),
        }, q, q.Lines, q.TaxLines, ct);
    }

    // ---------- Preferences, custom fields and import ----------

    private static void MapSettings(RouteGroupBuilder group)
    {
        static async Task<QuoteSettingsDto> Read(QuoteService service, CancellationToken ct) => new(await service.PreferencesAsync(ct),
            (await service.FieldsAsync(ct)).Select(f => new CustomFieldModel(f.Id, f.Label, f.Type, f.Choices, f.Required, f.ShowInList, f.ShowInPrint, f.IsActive)).ToList());

        group.MapGet("/settings", Read).RequirePermission(CanView);

        group.MapPut("/settings/preferences", async (QuotePreferencesDto r, PlatformDbContext db, QuoteService service, CancellationToken ct) =>
        {
            var v = new Validator().Must(r.ValidityDays is >= 1 and <= 365, "validityDays", "Must be 1 to 365.").MaxLength("terms", r.Terms, 2000).MaxLength("remarks", r.Remarks, 1000);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            var p = await db.Set<QuotePreferences>().SingleOrDefaultAsync(ct);
            if (p is null) db.Add(p = new QuotePreferences());
            p.ValidityDays = r.ValidityDays;
            p.Terms = SalesPricing.Clean(r.Terms);
            p.Remarks = SalesPricing.Clean(r.Remarks);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await Read(service, ct));
        }).RequirePermission(CanManage);

        // The whole list, in order. A field left out is removed, which is refused once a quote has a value for it.
        group.MapPut("/settings/custom-fields", async (List<CustomFieldModel> r, PlatformDbContext db, QuoteService service, CancellationToken ct) =>
        {
            var existing = await service.FieldsAsync(ct);
            var v = new Validator().Must(r.Count <= 30, "fields", "Up to 30 custom fields.");
            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < r.Count; i++)
            {
                var (f, label) = (r[i], r[i].Label?.Trim() ?? "");
                v.Required($"fields[{i}].label", label, 60).Must(Enum.IsDefined(f.Type), $"fields[{i}].type", "Pick a type.")
                    .Must(label.Length == 0 || labels.Add(label), $"fields[{i}].label", "Another field has this name.")
                    .Must(!QuoteImport.IsBuiltIn(label), $"fields[{i}].label", "This is the name of a standard quote column. Pick another.")
                    .Must(f.Type != CustomFieldType.Choice || Choices(f).Count > 0, $"fields[{i}].choices", "Add at least one choice.")
                    .Must(f.Id is null || existing.Any(e => e.Id == f.Id), $"fields[{i}].label", "This field no longer exists. Refresh the page.")
                    .Must(f.Id is null || existing.All(e => e.Id != f.Id || e.Type == f.Type), $"fields[{i}].type", "The type of a saved field cannot change.");
            }

            foreach (var gone in existing.Where(e => r.All(f => f.Id != e.Id)))
            {
                var key = gone.Id.ToString();
                var used = await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM sales.quotes WHERE jsonb_exists(custom_fields, {key})").SingleAsync(ct);
                if (used > 0) v.Add("fields", $"{gone.Label} is filled in on {used} {(used == 1 ? "quote" : "quotes")}. Switch it off instead of removing it.");
                else db.Remove(gone);
            }

            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            for (var i = 0; i < r.Count; i++)
            {
                var field = existing.SingleOrDefault(e => e.Id == r[i].Id);
                if (field is null) db.Add(field = new QuoteCustomField());
                field.Label = r[i].Label!.Trim();
                field.Type = r[i].Type;
                var choices = Choices(r[i]);
                if (!field.Choices.SequenceEqual(choices)) field.Choices = choices;
                field.Required = r[i].Required;
                field.ShowInList = r[i].ShowInList;
                field.ShowInPrint = r[i].ShowInPrint;
                field.IsActive = r[i].IsActive;
                field.Sequence = i;
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(await Read(service, ct));
        }).RequirePermission(CanManage);

        QuoteImport.Map(group, CanManage);
    }

    private static List<string> Choices(CustomFieldModel f) => f.Type != CustomFieldType.Choice ? []
        : (f.Choices ?? []).Select(c => c.Trim()).Where(c => c.Length is > 0 and <= 100).Distinct().Take(100).ToList();
}
