using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Platform.Modules.Core.Messaging;

public sealed record WhatsAppNumber(string Id, string DisplayPhoneNumber, string? VerifiedName, string? Status)
{
    public bool IsConnected => string.Equals(Status, "CONNECTED", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Everything the platform needs from a WhatsApp provider. Another provider means another implementation.</summary>
public interface IWhatsAppClient
{
    Task<List<WhatsAppNumber>> NumbersAsync(string accountId, string token, CancellationToken ct);

    /// <summary>Registers a number for sending. The PIN is the number's two-step PIN, or becomes it when it has none.</summary>
    Task RegisterAsync(string phoneNumberId, string pin, string token, CancellationToken ct);

    /// <summary>The template's review state; creates it, which submits it for review, when the account does not have it.</summary>
    Task<string> EnsureTemplateAsync(string accountId, WhatsAppTemplate template, string token, CancellationToken ct);

    /// <summary>Sends an approved template and returns the provider's message id.</summary>
    Task<string?> SendAsync(string phoneNumberId, string to, string templateName, IReadOnlyDictionary<string, string> values, string token, CancellationToken ct);
}

/// <summary>A message layout that WhatsApp approves once; <c>{{name}}</c> marks the values.</summary>
public sealed record WhatsAppTemplate(string Name, string Text, IReadOnlyDictionary<string, string> Samples)
{
    public const string Language = "en";
    public const string Approved = "APPROVED";

    /// <summary>Businesses may only start a WhatsApp conversation with an approved template, so invoices use this one.</summary>
    public static readonly WhatsAppTemplate Invoice = new("billing_invoice_notice",
        "Hello {{customer}}, invoice {{invoice_number}} from {{company}} is ready. The amount due is {{amount}}, payable by {{due_date}}. Please contact us if you have any questions.",
        new Dictionary<string, string>
        {
            ["customer"] = "Asha Traders", ["invoice_number"] = "INV/2026-27/0042", ["company"] = "Acme Services", ["amount"] = "INR 11,800.00", ["due_date"] = "31 Jan 2027",
        });

    public string Render(IReadOnlyDictionary<string, string> values) =>
        values.Aggregate(Text, (text, v) => text.Replace($"{{{{{v.Key}}}}}", v.Value));
}

/// <summary>Meta's WhatsApp Business Platform (Cloud API), called with the tenant's own token.</summary>
internal sealed class MetaWhatsAppClient(HttpClient http, IConfiguration configuration) : IWhatsAppClient
{
    // Meta says to branch on these codes, not on the HTTP status: limits, maintenance and outages that pass by themselves.
    private static readonly HashSet<int> Transient = [1, 2, 4, 80007, 130429, 131000, 131016, 131056, 131057, 133004, 134101, 2494100];

    private string Url(string path) => $"{(configuration["WhatsApp:ApiUrl"] is { Length: > 0 } u ? u : "https://graph.facebook.com/v26.0").TrimEnd('/')}/{path}";

    public async Task<List<WhatsAppNumber>> NumbersAsync(string accountId, string token, CancellationToken ct)
    {
        var body = await CallAsync(HttpMethod.Get, $"{accountId}/phone_numbers?fields=id,display_phone_number,verified_name,status&limit=100", null, token, ct);
        return body.GetProperty("data").EnumerateArray()
            .Select(n => new WhatsAppNumber(Text(n, "id")!, Text(n, "display_phone_number") ?? "", Text(n, "verified_name"), Text(n, "status"))).ToList();
    }

    public Task RegisterAsync(string phoneNumberId, string pin, string token, CancellationToken ct) =>
        CallAsync(HttpMethod.Post, $"{phoneNumberId}/register", new { messaging_product = "whatsapp", pin }, token, ct);

    public async Task<string> EnsureTemplateAsync(string accountId, WhatsAppTemplate template, string token, CancellationToken ct)
    {
        var found = await CallAsync(HttpMethod.Get, $"{accountId}/message_templates?name={template.Name}&fields=name,language,status&limit=100", null, token, ct);
        foreach (var t in found.GetProperty("data").EnumerateArray())
        {
            if (Text(t, "name") == template.Name && Text(t, "language") == WhatsAppTemplate.Language) return Text(t, "status")?.ToUpperInvariant() ?? "PENDING";
        }

        var created = await CallAsync(HttpMethod.Post, $"{accountId}/message_templates", new
        {
            name = template.Name,
            language = WhatsAppTemplate.Language,
            category = "utility",
            parameter_format = "named",
            components = new[]
            {
                new
                {
                    type = "body", text = template.Text,
                    example = new { body_text_named_params = template.Samples.Select(s => new { param_name = s.Key, example = s.Value }) },
                },
            },
        }, token, ct);
        return Text(created, "status")?.ToUpperInvariant() ?? "PENDING";
    }

    public async Task<string?> SendAsync(string phoneNumberId, string to, string templateName, IReadOnlyDictionary<string, string> values, string token, CancellationToken ct)
    {
        var sent = await CallAsync(HttpMethod.Post, $"{phoneNumberId}/messages", new
        {
            messaging_product = "whatsapp",
            recipient_type = "individual",
            to,
            type = "template",
            template = new
            {
                name = templateName,
                language = new { code = WhatsAppTemplate.Language },
                components = new[] { new { type = "body", parameters = values.Select(v => new { type = "text", parameter_name = v.Key, text = v.Value }) } },
            },
        }, token, ct);
        return sent.TryGetProperty("messages", out var m) && m.GetArrayLength() > 0 ? Text(m[0], "id") : null;
    }

    private async Task<JsonElement> CallAsync(HttpMethod method, string path, object? body, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, Url(path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        try
        {
            using var response = await http.SendAsync(request, ct);
            JsonElement json;
            try
            {
                json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            }
            catch (JsonException)
            {
                throw new DeliveryException($"WhatsApp gave an unexpected answer ({(int)response.StatusCode}).");
            }

            if (!response.IsSuccessStatusCode) throw Explain(json, (int)response.StatusCode);
            return json;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new DeliveryException("WhatsApp could not be reached.", accountUnreachable: true);
        }
    }

    private static DeliveryException Explain(JsonElement json, int status)
    {
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
            return new DeliveryException($"WhatsApp gave an unexpected answer ({status}).");
        var code = error.TryGetProperty("code", out var c) && c.TryGetInt32(out var n) ? n : 0;
        var detail = (error.TryGetProperty("error_data", out var data) && data.ValueKind == JsonValueKind.Object ? Text(data, "details") : null) ?? Text(error, "message");
        return code switch
        {
            0 or 190 => new DeliveryException("WhatsApp did not accept the access token. It may have expired: create a permanent token in Meta Business settings.", true, "accessToken"),
            3 or 10 or (>= 200 and <= 299) or 131005 => new DeliveryException("The access token may not use this WhatsApp account. Give it the whatsapp_business_messaging and whatsapp_business_management permissions.", true, "accessToken"),
            133005 or 133008 or 133009 => new DeliveryException($"WhatsApp did not accept the PIN: {detail}", true, "pin"),
            _ => new DeliveryException($"WhatsApp refused the request: {detail} (code {code})", permanent: !Transient.Contains(code) && status < 500),
        };
    }

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
