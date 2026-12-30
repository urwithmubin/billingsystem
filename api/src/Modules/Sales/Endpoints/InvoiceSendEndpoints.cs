using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Messaging;
using Platform.Modules.Sales.Domain;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales.Endpoints;

/// <summary>Where an invoice can be sent now, and the contact details saved on the customer.</summary>
public sealed record InvoiceSendOptions(bool Email, bool WhatsApp, bool WhatsAppInReview, string? CustomerEmail, string? CustomerPhone);

public sealed record SendInvoiceRequest(MessageChannel Channel, string? To, string? Note);

/// <summary>Sends a posted invoice's details to the customer from the tenant's own e-mail or WhatsApp account.</summary>
internal static partial class InvoiceSendEndpoints
{
    // 1,18,000.00 for rupees; other currencies use 118,000.00.
    private static readonly NumberFormatInfo Lakhs = new() { NumberGroupSizes = [3, 2] };

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/invoices/{id:guid}/send").WithTags("Invoices").RequirePermission(Permissions.Sales.InvoicesManage);

        group.MapGet("/", async (Guid id, PlatformDbContext db, IAccessControl access, MessagingService messaging, CancellationToken ct) =>
        {
            if (await LoadAsync(db, access, id, ct) is not { } invoice) return Results.NotFound();
            var whatsApp = await messaging.WhatsAppAsync(ct);
            return Results.Ok(new InvoiceSendOptions(await messaging.EmailAsync(ct) is not null, whatsApp is not null,
                whatsApp is not null && whatsApp.TemplateStatus != WhatsAppTemplate.Approved, invoice.Customer!.Email, invoice.Customer.Phone));
        });

        group.MapPost("/", SendAsync);
    }

    private static async Task<IResult> SendAsync(Guid id, SendInvoiceRequest r, PlatformDbContext db, IAccessControl access, MessagingService messaging,
        IEmailOutbox outbox, IAuditLog audit, CancellationToken ct)
    {
        if (await LoadAsync(db, access, id, ct) is not { } invoice) return Results.NotFound();
        if (invoice.Status is not (InvoiceStatus.Posted or InvoiceStatus.PartiallyPaid))
            throw new BusinessRuleException("Only a posted invoice with an amount due can be sent.");
        var v = new Validator().Must(Enum.IsDefined(r.Channel), "channel", "Pick e-mail or WhatsApp.").MaxLength("note", r.Note, 1000);
        if (!v.IsValid) return Results.ValidationProblem(v.Errors);

        var company = invoice.Company!.TradeName is { Length: > 0 } trade ? trade : invoice.Company.LegalName;
        var amount = Money(invoice.Outstanding, invoice.Company.BaseCurrency!.Code);
        var due = invoice.DueDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        var subject = $"Invoice {invoice.InvoiceNo} from {company}";
        string to;
        if (r.Channel == MessageChannel.Email)
        {
            // Customers hear from the business itself, never from the platform's address.
            if (await messaging.EmailAsync(ct) is null) throw new BusinessRuleException(MessagingService.NoEmailAccount);
            to = r.To?.Trim() ?? "";
            if (!MessagingEndpoints.MailAddress(to)) return Invalid("Enter an e-mail address.");
            var note = string.IsNullOrWhiteSpace(r.Note) ? "" : $"{r.Note.Trim()}\n\n";
            var received = invoice.NetTotal - invoice.Outstanding;
            outbox.Enqueue(to, subject,
                $"Hello {invoice.CustomerName},\n\n{note}Here are the details of your invoice:\n\n" +
                $"Invoice number: {invoice.InvoiceNo}\nInvoice date: {invoice.InvoiceDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}\n" +
                string.Concat(invoice.Lines.OrderBy(l => l.LineNo).Select(l => $"  {l.Description}: {Money(l.LineTotal, invoice.Company.BaseCurrency.Code)}\n")) +
                $"Invoice total: {Money(invoice.GrossTotal, invoice.Company.BaseCurrency.Code)}\n" +
                (invoice.DeductionTotal > 0 ? $"Less tax deducted: {Money(invoice.DeductionTotal, invoice.Company.BaseCurrency.Code)}\n" : "") +
                (received > 0 ? $"Already received or credited: {Money(received, invoice.Company.BaseCurrency.Code)}\n" : "") +
                $"Amount due: {amount}\nDue date: {due}\n\n" +
                (string.IsNullOrWhiteSpace(invoice.Company.InvoiceFooter) ? "" : $"{invoice.Company.InvoiceFooter.Trim()}\n\n") + $"{company}\n",
                "invoice.sent");
        }
        else
        {
            if (await messaging.WhatsAppAsync(ct) is not { } account) throw new BusinessRuleException(MessagingService.NoWhatsAppAccount);
            if (MessagingService.NormalizeNumber(r.To, account.DefaultCountryCode) is not { } number) return Invalid("Enter a WhatsApp number.");
            to = number;
            if (account.TemplateStatus != WhatsAppTemplate.Approved)
            {
                try
                {
                    await messaging.RefreshTemplateAsync(account, ct);
                }
                catch (DeliveryException ex)
                {
                    throw new BusinessRuleException(ex.Message);
                }

                if (account.TemplateStatus != WhatsAppTemplate.Approved)
                    throw new BusinessRuleException("WhatsApp has not approved the invoice message yet. Its state is shown in E-mail & WhatsApp settings.");
            }

            var values = new Dictionary<string, string>
            {
                ["customer"] = Clean(invoice.CustomerName), ["invoice_number"] = invoice.InvoiceNo!, ["company"] = Clean(company), ["amount"] = amount, ["due_date"] = due,
            };
            outbox.EnqueueWhatsApp(to, subject, WhatsAppTemplate.Invoice.Render(values), WhatsAppTemplate.Invoice.Name, values, "invoice.sent");
        }

        audit.Record("Invoice", invoice.Id, "SEND", $"{(r.Channel == MessageChannel.Email ? "E-mail" : "WhatsApp")} to {to}");
        await db.SaveChangesAsync(ct);
        return Results.Accepted();
    }

    private static async Task<Invoice?> LoadAsync(PlatformDbContext db, IAccessControl access, Guid id, CancellationToken ct)
    {
        var invoice = await db.Set<Invoice>().AsNoTracking().Include(i => i.Customer).Include(i => i.Lines).Include(i => i.Company!).ThenInclude(c => c.BaseCurrency)
            .SingleOrDefaultAsync(i => i.Id == id, ct);
        return invoice is not null && await access.CanAccessCompanyAsync(invoice.CompanyId, ct) ? invoice : null;
    }

    private static IResult Invalid(string message) => Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = [message] });

    internal static string Money(decimal amount, string currency) =>
        $"{currency} {amount.ToString("N2", currency == "INR" ? Lakhs : NumberFormatInfo.InvariantInfo)}";

    /// <summary>WhatsApp refuses values with line breaks, tabs or runs of spaces.</summary>
    private static string Clean(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
