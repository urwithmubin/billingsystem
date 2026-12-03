using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Platform.Modules.Auth.Domain;

namespace Platform.Modules.Auth.Services;

/// <summary>
/// Time-based one-time passwords (RFC 6238: HMAC-SHA1, 30-second steps, 6 digits) for authenticator apps,
/// plus the secret encryption, sign-in challenge tokens and recovery codes around them.
/// The TOTP secret is stored encrypted with AES-GCM under a key derived from <c>Security:DataKey</c>
/// (or, when that is not set, from the JWT signing key).
/// </summary>
public sealed class MfaService(IOptions<JwtOptions> jwt, Microsoft.Extensions.Configuration.IConfiguration configuration, TimeProvider clock)
{
    public const string Issuer = "Billing Platform";
    private const int StepSeconds = 30;
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private readonly PasswordHasher<User> recoveryHasher = new();

    private byte[] MasterKey => Encoding.UTF8.GetBytes(configuration["Security:DataKey"] is { Length: >= 32 } k ? k : jwt.Value.SigningKey);

    private byte[] Key(string purpose) => HKDF.DeriveKey(HashAlgorithmName.SHA256, MasterKey, 32, info: Encoding.UTF8.GetBytes(purpose));

    // ---------- Secrets ----------

    public static string NewSecret() => Base32.Encode(RandomNumberGenerator.GetBytes(20));

    public static string OtpAuthUri(string secret, string tenantCode, string email) =>
        $"otpauth://totp/{Uri.EscapeDataString($"{Issuer} ({tenantCode})")}:{Uri.EscapeDataString(email)}" +
        $"?secret={secret}&issuer={Uri.EscapeDataString(Issuer)}&algorithm=SHA1&digits=6&period={StepSeconds}";

    public string Protect(string secret)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(secret);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(Key("mfa-secret"), 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Unprotect(string stored)
    {
        var data = Convert.FromBase64String(stored);
        var plain = new byte[data.Length - 28];
        using var aes = new AesGcm(Key("mfa-secret"), 16);
        aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
        return Encoding.UTF8.GetString(plain);
    }

    // ---------- Codes ----------

    public static string Code(string secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(Base32.Decode(secret), counter);
        var offset = hash[^1] & 0x0f;
        var value = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6");
    }

    public long CurrentStep => clock.GetUtcNow().ToUnixTimeSeconds() / StepSeconds;

    /// <summary>
    /// Checks a code against the previous, current and next step. Returns the matching step, which must be later
    /// than <paramref name="lastUsedStep"/> so a code cannot be replayed.
    /// </summary>
    public long? Verify(string secret, string? code, long? lastUsedStep)
    {
        var digits = new string((code ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length != 6) return null;
        var now = CurrentStep;
        for (var step = now - 1; step <= now + 1; step++)
        {
            if (step <= (lastUsedStep ?? long.MinValue)) continue;
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, step)), Encoding.ASCII.GetBytes(digits))) return step;
        }

        return null;
    }

    // ---------- Recovery codes ----------

    /// <summary>Ten single-use codes like "k7m2-9qxp". Only hashes are stored.</summary>
    public (List<string> Plain, List<string> Hashes) NewRecoveryCodes(User user)
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
        var plain = Enumerable.Range(0, 10).Select(_ =>
        {
            var chars = Enumerable.Range(0, 8).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray();
            return $"{new string(chars, 0, 4)}-{new string(chars, 4, 4)}";
        }).ToList();
        return (plain, plain.Select(p => recoveryHasher.HashPassword(user, p)).ToList());
    }

    /// <summary>Removes and returns true for a matching unused recovery code.</summary>
    public bool UseRecoveryCode(User user, string? code)
    {
        var normalized = (code ?? "").Trim().ToLowerInvariant().Replace(" ", "");
        if (normalized.Length == 8) normalized = $"{normalized[..4]}-{normalized[4..]}";
        if (normalized.Length != 9) return false;
        foreach (var hash in user.MfaRecoveryCodes)
        {
            if (recoveryHasher.VerifyHashedPassword(user, hash, normalized) != PasswordVerificationResult.Failed)
            {
                user.MfaRecoveryCodes = user.MfaRecoveryCodes.Where(h => h != hash).ToList();
                return true;
            }
        }

        return false;
    }

    // ---------- Sign-in challenge ----------

    /// <summary>Short-lived token proving the password step passed: "{tenant:N}.{user:N}.{expires}.{signature}".</summary>
    public string CreateChallenge(Guid tenantId, Guid userId)
    {
        var payload = $"{tenantId:N}.{userId:N}.{clock.GetUtcNow().Add(ChallengeLifetime).ToUnixTimeSeconds()}";
        return $"{payload}.{Sign(payload)}";
    }

    public bool TryReadChallenge(string? token, out Guid tenantId, out Guid userId)
    {
        tenantId = userId = Guid.Empty;
        var parts = (token ?? "").Split('.');
        if (parts.Length != 4) return false;
        var payload = string.Join('.', parts[..3]);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(payload)), Encoding.ASCII.GetBytes(parts[3]))) return false;
        return Guid.TryParseExact(parts[0], "N", out tenantId) && Guid.TryParseExact(parts[1], "N", out userId)
            && long.TryParse(parts[2], out var expires) && expires > clock.GetUtcNow().ToUnixTimeSeconds();
    }

    private string Sign(string payload) =>
        Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(HMACSHA256.HashData(Key("mfa-challenge"), Encoding.UTF8.GetBytes(payload)));
}

/// <summary>RFC 4648 base32 without padding, as authenticator apps expect.</summary>
public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Decode(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text.TrimEnd('=').ToUpperInvariant())
        {
            var value = Alphabet.IndexOf(c);
            if (value < 0) continue;
            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 0xff));
                bits -= 8;
            }
        }

        return [.. bytes];
    }
}
