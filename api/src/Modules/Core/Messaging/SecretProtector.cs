using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace Platform.Modules.Core.Messaging;

/// <summary>
/// Encrypts mail passwords and WhatsApp tokens with AES-GCM under a key derived from <c>Security:DataKey</c>
/// (or, when that is not set, from the JWT signing key), the same root as the two-step sign-in secrets.
/// </summary>
public sealed class SecretProtector(IConfiguration configuration)
{
    private byte[] Key()
    {
        var root = configuration["Security:DataKey"] is { Length: >= 32 } k ? k : configuration["Jwt:SigningKey"];
        if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("Security:DataKey is not configured.");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(root), 32, info: "messaging-secret"u8.ToArray());
    }

    public string Protect(string secret)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(secret);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(Key(), 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Unprotect(string stored)
    {
        try
        {
            var data = Convert.FromBase64String(stored);
            var plain = new byte[data.Length - 28];
            using var aes = new AesGcm(Key(), 16);
            aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException)
        {
            throw new DeliveryException("The saved password or token can no longer be read. Enter it again in E-mail & WhatsApp settings.", permanent: true);
        }
    }
}

/// <summary>A message could not be handed over. The text is shown to the tenant, in the log and beside the form.</summary>
public sealed class DeliveryException(string message, bool permanent = false, string? field = null, bool accountUnreachable = false) : Exception(message)
{
    /// <summary>Trying again will not help: a wrong number, a rejected address.</summary>
    public bool Permanent { get; } = permanent;

    /// <summary>The settings field to blame, when one is.</summary>
    public string? Field { get; } = field;

    /// <summary>The server did not answer at all, so other messages from the same account would wait just as long.</summary>
    public bool AccountUnreachable { get; } = accountUnreachable;
}
