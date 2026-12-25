using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Platform.Modules.Core.Endpoints;
using Platform.Modules.Core.Messaging;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Notifications;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

/// <summary>A mail server that accepts one username and password and keeps what it receives.</summary>
internal sealed class FakeSmtp : IDisposable
{
    public const string Password = "app-password-1";
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    public ConcurrentQueue<string> Received { get; } = new();
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public FakeSmtp()
    {
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (true) _ = Serve(await listener.AcceptTcpClientAsync());
        });
    }

    private async Task Serve(TcpClient client)
    {
        using var _ = client;
        using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
        await using var writer = new StreamWriter(client.GetStream()) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 fake");
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("EHLO")) await writer.WriteLineAsync("250-fake\r\n250 AUTH PLAIN");
            else if (line.StartsWith("AUTH PLAIN "))
                await writer.WriteLineAsync(Encoding.UTF8.GetString(Convert.FromBase64String(line[11..])).EndsWith($"\0{Password}") ? "235 ok" : "535 bad credentials");
            else if (line == "DATA")
            {
                await writer.WriteLineAsync("354 go");
                var text = new StringBuilder();
                while (await reader.ReadLineAsync() is { } data && data != ".") text.AppendLine(data);
                Received.Enqueue(text.ToString());
                await writer.WriteLineAsync("250 queued");
            }
            else if (line.StartsWith("RCPT") && line.Contains("nobody@")) await writer.WriteLineAsync("550 no such mailbox");
            else if (line == "QUIT")
            {
                await writer.WriteLineAsync("221 bye");
                return;
            }
            else await writer.WriteLineAsync("250 ok");
        }
    }

    public void Dispose() => listener.Dispose();
}

/// <summary>Stands in for Meta's Graph API. The account id picks the scenario.</summary>
internal static class FakeWhatsApp
{
    public const string Token = "EAA-good-token";
    private static readonly HttpListener Listener = new();
    public static readonly string Url;
    public static readonly ConcurrentQueue<JsonElement> Messages = new();
    public static readonly ConcurrentDictionary<string, string> Templates = new();
    public static readonly ConcurrentDictionary<string, string> Pins = new();

    static FakeWhatsApp()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Url = $"http://localhost:{port}/v26.0";
        Listener.Prefixes.Add($"http://localhost:{port}/");
        Listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var context = await Listener.GetContextAsync();
                var (status, body) = Answer(context.Request);
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(body));
                context.Response.Close();
            }
        });
    }

    private static (int, object) Answer(HttpListenerRequest request)
    {
        if (request.Headers["Authorization"] != $"Bearer {Token}") return Error(401, 190, "Invalid OAuth access token.");
        var parts = request.Url!.AbsolutePath.Trim('/').Split('/');
        var (id, action) = (parts[1], parts[2]);
        var body = request.HasEntityBody ? JsonSerializer.Deserialize<JsonElement>(new StreamReader(request.InputStream).ReadToEnd()) : default;
        switch (action)
        {
            case "phone_numbers":
                object Number(string n, bool connected = true) =>
                    new { id = $"{id}{n}", display_phone_number = $"+91 80 0000 000{n}", verified_name = "Acme", status = connected || Pins.ContainsKey($"{id}{n}") ? "CONNECTED" : "PENDING" };
                return (200, new { data = id.StartsWith('2') ? new[] { Number("1"), Number("2") } : [Number("1", !id.StartsWith('3'))] });
            case "register":
                Pins[id] = body.GetProperty("pin").GetString()!;
                return (200, new { success = true });
            case "message_templates" when request.HttpMethod == "GET":
                return (200, new { data = Templates.TryGetValue(id, out var state) ? new[] { new { name = "billing_invoice_notice", language = "en", status = state } } : [] });
            case "message_templates":
                Templates[id] = "PENDING";
                return (200, new { id = "1", status = "PENDING", category = "UTILITY" });
            case "messages":
                if (body.GetProperty("to").GetString() == "919999999999") return Error(400, 131030, "Recipient phone number not in allowed list");
                Messages.Enqueue(body);
                return (200, new { messages = new[] { new { id = "wamid.TEST" } } });
            default:
                return Error(404, 100, "Unknown path");
        }
    }

    private static (int, object) Error(int status, int code, string details) => (status, new { error = new { message = details, code, error_data = new { details } } });
}

[Collection(ApiCollection.Name)]
public sealed class MessagingTests(PlatformFactory factory)
{
    private static EmailSettingsRequest Mail(FakeSmtp smtp, string? password = FakeSmtp.Password, string host = "localhost") =>
        new(host, smtp.Port, null, password, "billing@acme.example", "Acme Billing", null);

    private async Task<(HttpClient Admin, string Code)> TenantAsync()
    {
        var code = $"MSG{Unique()}";
        await factory.CreateTenantAsync(code, "admin@acme.example");
        return (await factory.CreateSignedInClientAsync(code, "admin@acme.example"), code);
    }

    private static async Task<List<EmailMessageDto>> LogAsync(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<PagedResult<EmailMessageDto>>($"/api/v1/email-outbox?pageSize=50{query}"))!.Items.ToList();

    private static async Task<EmailMessageDto> WaitAsync(HttpClient client, Func<EmailMessageDto, bool> match)
    {
        for (var i = 0; i < 100; i++)
        {
            if ((await LogAsync(client)).FirstOrDefault(match) is { } found) return found;
            await Task.Delay(100);
        }

        throw new TimeoutException("The message did not reach that state.");
    }

    [Fact]
    public async Task Email_account_is_checked_before_saving_and_its_password_is_never_returned_or_audited()
    {
        using var smtp = new FakeSmtp();
        var (admin, code) = await TenantAsync();
        Assert.Contains("password", await Problem(await admin.PutAsJsonAsync("/api/v1/messaging/email", Mail(smtp, "wrong")), HttpStatusCode.BadRequest));
        Assert.Null((await admin.GetFromJsonAsync<MessagingSettingsDto>("/api/v1/messaging/settings"))!.Email);

        await Read<EmailSettingsDto>(await admin.PutAsJsonAsync("/api/v1/messaging/email", Mail(smtp)));
        // The password may be left out while the server stays the same, but is not handed to another server.
        await Read<EmailSettingsDto>(await admin.PutAsJsonAsync("/api/v1/messaging/email", Mail(smtp, null) with { FromName = "Acme Accounts" }));
        Assert.Contains("again", await Problem(await admin.PutAsJsonAsync("/api/v1/messaging/email", Mail(smtp, null, "127.0.0.1")), HttpStatusCode.BadRequest));

        var settings = await admin.GetStringAsync("/api/v1/messaging/settings");
        Assert.Contains("Acme Accounts", settings);
        Assert.DoesNotContain(FakeSmtp.Password, settings);
        var audit = await admin.GetStringAsync("/api/v1/audit-events?entityType=EmailSettings");
        Assert.Contains("***", audit);
        await using var db = factory.OpenRawConnection();
        await using var command = new Npgsql.NpgsqlCommand($"SELECT set_config('app.tenant_id', (SELECT id::text FROM core.tenants WHERE code = '{code}'), false); SELECT password_encrypted FROM core.email_settings", db);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.NextResultAsync();
        Assert.True(await reader.ReadAsync());
        var stored = reader.GetString(0);
        Assert.DoesNotContain(FakeSmtp.Password, stored);
        Assert.DoesNotContain(stored, audit);
    }

    [Fact]
    public async Task Test_messages_go_through_the_tenants_server_and_land_in_the_log()
    {
        using var smtp = new FakeSmtp();
        var (admin, _) = await TenantAsync();
        await Read<EmailSettingsDto>(await admin.PutAsJsonAsync("/api/v1/messaging/email", Mail(smtp)));

        Assert.True((await Read<TestMessageResult>(await admin.PostAsJsonAsync("/api/v1/messaging/email/test", new TestMessageRequest("owner@acme.example")))).Sent);
        Assert.Contains("From: Acme Billing <billing@acme.example>", Assert.Single(smtp.Received));
        var failed = await Read<TestMessageResult>(await admin.PostAsJsonAsync("/api/v1/messaging/email/test", new TestMessageRequest("nobody@acme.example")));
        Assert.False(failed.Sent);
        Assert.Contains("no such mailbox", failed.Error);

        var log = await LogAsync(admin, "&channel=1");
        Assert.Contains(log, m => m is { Status: EmailStatus.Sent, SentFrom: "billing@acme.example", TriggeredBy: "Admin" });
        Assert.Contains(log, m => m.Status == EmailStatus.Failed && m.LastError!.Contains("no such mailbox") && m.CanResend);
        Assert.Empty(await LogAsync(admin, "&channel=2"));
    }

    [Fact]
    public async Task Without_an_account_mail_is_marked_not_sent_and_can_be_sent_later_but_reset_links_stay_hidden()
    {
        using var smtp = new FakeSmtp();
        var (admin, code) = await TenantAsync();
        await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/forgot-password", new { tenantCode = code, email = "admin@acme.example" });
        var reset = await WaitAsync(admin, m => m.Category == MessageCategories.PasswordReset && m.Status == EmailStatus.NotSent);
        Assert.Null(reset.Body);
        Assert.False(reset.CanResend);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync($"/api/v1/email-outbox/{reset.Id}/resend", null)).StatusCode);

        // With the account in place the next reset link does go out, through the tenant's server.
        await Read<EmailSettingsDto>(await admin.PutAsJsonAsync("/api/v1/messaging/email", Mail(smtp)));
        await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/forgot-password", new { tenantCode = code, email = "admin@acme.example" });
        await WaitAsync(admin, m => m.Category == MessageCategories.PasswordReset && m.Status == EmailStatus.Sent);
        Assert.Contains("Reset your password", Assert.Single(smtp.Received));

        // A failed message can be queued again by an admin of the same tenant only.
        await admin.PostAsJsonAsync("/api/v1/messaging/email/test", new TestMessageRequest("nobody@acme.example"));
        var failed = (await LogAsync(admin)).Single(m => m.Status == EmailStatus.Failed);
        var (other, _) = await TenantAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/v1/email-outbox/{failed.Id}/resend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/v1/email-outbox/{failed.Id}/resend", null)).StatusCode);
        await WaitAsync(admin, m => m.Id == failed.Id && m.Status == EmailStatus.Failed);
    }

    [Fact]
    public async Task Connecting_whatsapp_needs_only_the_account_and_token()
    {
        var (admin, _) = await TenantAsync();
        Task<HttpResponseMessage> Connect(string account, string? token = FakeWhatsApp.Token, string? number = null, string? pin = null) =>
            admin.PutAsJsonAsync("/api/v1/messaging/whatsapp", new WhatsAppSettingsRequest(account, token, "91", number, pin, null));
        var id = Random.Shared.Next(100000, 999999).ToString();

        Assert.Contains("accessToken", await Problem(await Connect($"1{id}", "expired"), HttpStatusCode.BadRequest));
        var one = await Read<WhatsAppConnectResult>(await Connect($"1{id}"));
        Assert.Equal("PENDING", one.Settings!.TemplateStatus);
        Assert.Equal("+91 80 0000 0001", one.Settings.DisplayPhoneNumber);

        // Several numbers: ask which one. Not registered yet: ask for a PIN.
        var several = await Read<WhatsAppConnectResult>(await Connect($"2{id}"));
        Assert.Equal(2, several.ChooseNumber!.Count);
        Assert.Equal("+91 80 0000 0002", (await Read<WhatsAppConnectResult>(await Connect($"2{id}", number: several.ChooseNumber[1].Id))).Settings!.DisplayPhoneNumber);
        Assert.True((await Read<WhatsAppConnectResult>(await Connect($"3{id}"))).NeedsPin);
        Assert.NotNull((await Read<WhatsAppConnectResult>(await Connect($"3{id}", pin: "482913"))).Settings);
        Assert.Equal("482913", FakeWhatsApp.Pins[$"3{id}1"]);

        FakeWhatsApp.Templates[$"3{id}"] = "APPROVED";
        Assert.Equal("APPROVED", (await Read<WhatsAppSettingsDto>(await admin.PostAsync("/api/v1/messaging/whatsapp/refresh", null))).TemplateStatus);
        Assert.DoesNotContain(FakeWhatsApp.Token, await admin.GetStringAsync("/api/v1/messaging/settings"));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/v1/messaging/whatsapp")).StatusCode);
        Assert.Null((await admin.GetFromJsonAsync<MessagingSettingsDto>("/api/v1/messaging/settings"))!.WhatsApp);
    }

    [Fact]
    public async Task Posted_invoice_is_sent_by_email_and_whatsapp()
    {
        using var smtp = new FakeSmtp();
        var (admin, _) = await TenantAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"C{s}");
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest(
            $"CU{s}", "Asha Traders", null, null, null, null, new AddressModel(null, null, null, "Karnataka", null, null), null, null, "asha@example.com", "98450 12345", 30, null, null, null, null, null)));
        var (material, _, _) = await CreateMaterialAsync(admin, s);
        var invoice = await Read<InvoiceDto>(await admin.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(new DateOnly(2026, 6, 1), null, company.Id, null, customer.Id, null,
            null, null, null, null, null, [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1, 118000, 0, null)], null)));
        var url = $"/api/v1/invoices/{invoice.Id}/send";
        var email = new SendInvoiceRequest(MessageChannel.Email, "asha@example.com", "Thank you for your order.");
        await Problem(await admin.PostAsJsonAsync(url, email), HttpStatusCode.UnprocessableEntity); // still a draft
        foreach (var step in new[] { "submit", "approve", "post" }) invoice = await Read<InvoiceDto>(await admin.PostAsJsonAsync($"/api/v1/invoices/{invoice.Id}/{step}", new ActionRequest(null, null)));
        Assert.Contains("no e-mail account", await Problem(await admin.PostAsJsonAsync(url, email), HttpStatusCode.UnprocessableEntity));

        await Read<EmailSettingsDto>(await admin.PutAsJsonAsync("/api/v1/messaging/email", Mail(smtp)));
        var account = $"1{Random.Shared.Next(100000, 999999)}";
        await Read<WhatsAppConnectResult>(await admin.PutAsJsonAsync("/api/v1/messaging/whatsapp", new WhatsAppSettingsRequest(account, FakeWhatsApp.Token, "91", null, null, null)));
        var options = (await admin.GetFromJsonAsync<InvoiceSendOptions>(url))!;
        Assert.Equal(new InvoiceSendOptions(true, true, true, "asha@example.com", "98450 12345"), options);

        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsJsonAsync(url, email)).StatusCode);
        await WaitAsync(admin, m => m is { Category: "invoice.sent", Channel: MessageChannel.Email, Status: EmailStatus.Sent });
        var mail = Assert.Single(smtp.Received);
        Assert.Contains("Amount due: INR 1,18,000.00", mail);
        Assert.Contains("Thank you for your order.", mail);

        // WhatsApp waits for Meta's approval; the state is checked again when sending.
        var whatsApp = new SendInvoiceRequest(MessageChannel.WhatsApp, options.CustomerPhone, null);
        Assert.Contains("not approved", await Problem(await admin.PostAsJsonAsync(url, whatsApp), HttpStatusCode.UnprocessableEntity));
        FakeWhatsApp.Templates[account] = "APPROVED";
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsJsonAsync(url, whatsApp)).StatusCode);
        var logged = await WaitAsync(admin, m => m is { Channel: MessageChannel.WhatsApp, Status: EmailStatus.Sent });
        Assert.Equal(("919845012345", "wamid.TEST", "+91 80 0000 0001"), (logged.To, logged.ProviderMessageId, logged.SentFrom));
        Assert.Contains($"invoice {invoice.InvoiceNo}", logged.Body);
        var sent = FakeWhatsApp.Messages.Single(m => m.GetProperty("to").GetString() == "919845012345");
        var values = sent.GetProperty("template").GetProperty("components")[0].GetProperty("parameters").EnumerateArray()
            .ToDictionary(p => p.GetProperty("parameter_name").GetString()!, p => p.GetProperty("text").GetString());
        Assert.Equal("INR 1,18,000.00", values["amount"]);
        Assert.Equal("Asha Traders", values["customer"]);

        // A refusal by WhatsApp is final and says why.
        await admin.PostAsJsonAsync(url, whatsApp with { To = "+91 99999 99999" });
        var refused = await WaitAsync(admin, m => m is { Channel: MessageChannel.WhatsApp, Status: EmailStatus.Failed });
        Assert.Contains("131030", refused.LastError);
        Assert.Equal(1, refused.Attempts);
    }

    [Fact]
    public async Task Only_tenant_admins_reach_the_accounts()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var user = await factory.CreateUserClientAsync(admin, ["setup.users.manage", "audit.view", "sales.invoices.manage"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/messaging/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync($"/api/v1/email-outbox/{Guid.NewGuid()}/resend", null)).StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.5", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("198.51.100.7", true)]
    [InlineData("2607:f8b0::1", true)]
    public void Tenant_mail_servers_must_be_public(string address, bool allowed) => Assert.Equal(allowed, SmtpTransport.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("98450 12345", "919845012345")]
    [InlineData("098450-12345", "919845012345")]
    [InlineData("+971 50 123 4567", "971501234567")]
    [InlineData("0044 20 7946 0958", "442079460958")]
    [InlineData("919845012345", "919845012345")]
    [InlineData("call me", null)]
    [InlineData("123", null)]
    public void Phone_numbers_get_the_country_code(string input, string? expected) => Assert.Equal(expected, MessagingService.NormalizeNumber(input, "91"));
}
