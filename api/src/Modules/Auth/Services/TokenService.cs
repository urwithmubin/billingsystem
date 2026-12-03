using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Platform.Modules.Auth.Domain;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Services;

public sealed record IssuedAccessToken(string Token, DateTimeOffset ExpiresAt);

public sealed class TokenService(IOptions<JwtOptions> options, TimeProvider clock)
{
    private readonly JwtOptions jwt = options.Value;

    public static SymmetricSecurityKey CreateKey(string signingKey) => new(Encoding.UTF8.GetBytes(signingKey));

    public IssuedAccessToken CreateAccessToken(User user, string tenantCode)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(jwt.AccessTokenMinutes);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(PlatformClaims.UserId, user.Id.ToString()),
                new Claim(PlatformClaims.TenantId, user.TenantId.ToString()),
                new Claim("tenant_code", tenantCode),
                new Claim("email", user.Email),
                new Claim("name", user.DisplayName),
                new Claim("tenant_admin", user.IsTenantAdmin ? "true" : "false"),
                new Claim(PlatformAdmin.Claim, user.IsPlatformAdmin ? "true" : "false"),
            ]),
            SigningCredentials = new SigningCredentials(CreateKey(jwt.SigningKey), SecurityAlgorithms.HmacSha256),
        };

        return new IssuedAccessToken(new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }

    /// <summary>
    /// A refresh token is "{tenantId:N}.{random}". The tenant prefix lets the refresh call scope its lookup
    /// before any access token exists; only the hash of the whole string is stored.
    /// </summary>
    public static string NewRefreshToken(Guid tenantId) =>
        $"{tenantId:N}.{Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32))}";

    public static bool TryReadTenant(string refreshToken, out Guid tenantId)
    {
        tenantId = Guid.Empty;
        var dot = refreshToken.IndexOf('.');
        return dot > 0 && Guid.TryParseExact(refreshToken[..dot], "N", out tenantId);
    }

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
