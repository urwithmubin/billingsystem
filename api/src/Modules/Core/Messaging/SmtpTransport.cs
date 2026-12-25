using System.Net;
using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using Platform.Modules.Core.Email;
using Platform.SharedKernel.Notifications;

namespace Platform.Modules.Core.Messaging;

/// <summary>Where and as whom to send. <see cref="Trusted"/> marks the operator's own server, which may be on a private network.</summary>
public sealed record SmtpAccount(string Host, int Port, string? Username, string? Password, string FromAddress, string FromName, bool RequireTls, bool Trusted);

/// <summary>
/// Sends e-mail over SMTP. Tenants choose their own server and anyone can sign up as a tenant, so a tenant's host must
/// resolve to a public address and use a mail port; the connection is made to the address that was checked, which
/// stops a name from resolving differently the second time.
/// </summary>
public sealed class SmtpTransport(IOptions<EmailOptions> options)
{
    public static readonly int[] MailPorts = [25, 465, 587, 2525];
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(45);

    /// <summary>The operator's account from configuration, or null when none is set.</summary>
    public SmtpAccount? PlatformAccount()
    {
        var o = options.Value;
        return string.IsNullOrWhiteSpace(o.Smtp.Host)
            ? null
            : new SmtpAccount(o.Smtp.Host, o.Smtp.Port, o.Smtp.Username, o.Smtp.Password, o.From, o.FromName, o.Smtp.EnableSsl, Trusted: true);
    }

    /// <summary>Connects and signs in without sending anything.</summary>
    public Task VerifyAsync(SmtpAccount account, CancellationToken ct) => RunAsync(account, null, ct);

    public Task SendAsync(SmtpAccount account, EmailMessage message, CancellationToken ct) => RunAsync(account, Build(account, message), ct);

    private static MimeMessage Build(SmtpAccount account, EmailMessage message)
    {
        if (!MailboxAddress.TryParse(message.To, out var to)) throw new DeliveryException("The recipient's e-mail address is not valid.", permanent: true);
        var mail = new MimeMessage { Subject = message.Subject };
        mail.From.Add(new MailboxAddress(account.FromName, account.FromAddress));
        mail.To.Add(to);
        var body = new BodyBuilder { TextBody = message.Body };
        if (message.AttachmentContent is { } content && message.AttachmentName is { } name)
        {
            body.Attachments.Add(name, content, ContentType.TryParse(message.AttachmentContentType ?? "", out var type) ? type : new ContentType("application", "octet-stream"));
        }

        mail.Body = body.ToMessageBody();
        return mail;
    }

    private async Task RunAsync(SmtpAccount account, MimeMessage? mail, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TotalTimeout);
        // Revocation lists are often blocked from servers; the certificate itself is still checked.
        using var client = new SmtpClient { CheckCertificateRevocation = false };
        try
        {
            var socket = await ConnectAsync(account, timeout.Token);
            var security = account.Port == 465 ? SecureSocketOptions.SslOnConnect
                : !account.Trusted && options.Value.AllowPrivateHosts ? SecureSocketOptions.StartTlsWhenAvailable
                : account.RequireTls ? SecureSocketOptions.StartTls
                : SecureSocketOptions.None;
            await client.ConnectAsync(socket, account.Host, account.Port, security, timeout.Token);
            if (!string.IsNullOrEmpty(account.Username)) await client.AuthenticateAsync(account.Username, account.Password ?? "", timeout.Token);
            if (mail is not null) await client.SendAsync(mail, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DeliveryException($"{account.Host} took too long to answer.", field: "host", accountUnreachable: true);
        }
        catch (AuthenticationException)
        {
            throw new DeliveryException("The mail server did not accept the username and password. Gmail and some others need an app password.", field: "password");
        }
        catch (SslHandshakeException)
        {
            throw new DeliveryException($"A secure connection to {account.Host} could not be made. Check the server name and port.", field: "host");
        }
        catch (SmtpCommandException ex)
        {
            var permanent = (int)ex.StatusCode >= 500 && ex.ErrorCode is (SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.MessageNotAccepted);
            throw new DeliveryException($"The mail server refused the message: {ex.Message}", permanent, ex.ErrorCode == SmtpErrorCode.SenderNotAccepted ? "fromAddress" : null);
        }
        catch (NotSupportedException)
        {
            throw new DeliveryException($"{account.Host} does not offer a secure sign-in on port {account.Port}. Try port 587 or 465.", field: "port");
        }
        catch (Exception ex) when (ex is SocketException or IOException or ProtocolException)
        {
            throw new DeliveryException($"Could not connect to {account.Host} on port {account.Port}.", field: "host", accountUnreachable: true);
        }

        // The message is accepted at this point, so a failure while saying goodbye must not cause a second send.
        try
        {
            await client.DisconnectAsync(true, timeout.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
        }
    }

    private async Task<Socket> ConnectAsync(SmtpAccount account, CancellationToken ct)
    {
        if (!account.Trusted && !options.Value.AllowPrivateHosts && !MailPorts.Contains(account.Port))
            throw new DeliveryException("Use port 587, 465, 25 or 2525.", permanent: true, field: "port");

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(account.Host, ct);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            throw new DeliveryException($"No server called {account.Host} was found.", field: "host", accountUnreachable: true);
        }

        if (!account.Trusted && !options.Value.AllowPrivateHosts)
        {
            addresses = addresses.Where(IsPublic).ToArray();
            if (addresses.Length == 0) throw new DeliveryException($"{account.Host} is not a public mail server.", permanent: true, field: "host");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ConnectTimeout);
        SocketException? last = null;
        foreach (var address in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, account.Port), timeout.Token);
                return socket;
            }
            catch (SocketException ex)
            {
                socket.Dispose();
                last = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }

    /// <summary>False for loopback, private, link-local (cloud metadata), shared and reserved ranges.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] is not (0 or 10 or 127) && b[0] < 224
                && !(b[0] == 100 && b[1] is >= 64 and <= 127) && !(b[0] == 169 && b[1] == 254)
                && !(b[0] == 172 && b[1] is >= 16 and <= 31) && !(b[0] == 192 && b[1] == 168)
                && !(b[0] == 192 && b[1] == 0 && b[2] == 0) && !(b[0] == 198 && b[1] is (18 or 19));
        }

        // Global unicast only (2000::/3), without 6to4 and Teredo, which wrap an IPv4 address.
        return (b[0] & 0xe0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
    }
}
