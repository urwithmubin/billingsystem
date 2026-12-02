using Microsoft.AspNetCore.Identity;
using Platform.Modules.Auth.Domain;

namespace Platform.Modules.Auth.Services;

/// <summary>PBKDF2 (HMAC-SHA512, 100,000 iterations) via ASP.NET Core Identity's hasher.</summary>
public sealed class PasswordService
{
    private readonly PasswordHasher<User> hasher = new();

    public const int MinLength = 10;

    public string Hash(User user, string password) => hasher.HashPassword(user, password);

    public bool Verify(User user, string password, out bool needsRehash)
    {
        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        needsRehash = result == PasswordVerificationResult.SuccessRehashNeeded;
        return result != PasswordVerificationResult.Failed;
    }

    public static IEnumerable<string> Validate(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
        {
            yield return $"Must be at least {MinLength} characters.";
            yield break;
        }

        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            yield return "Must contain letters and digits.";
        }
    }
}
