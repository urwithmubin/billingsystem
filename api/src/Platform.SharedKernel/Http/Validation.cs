namespace Platform.SharedKernel.Http;

/// <summary>Small accumulator for field errors, returned as an RFC 7807 validation problem.</summary>
public sealed class Validator
{
    private readonly Dictionary<string, List<string>> errors = new(StringComparer.OrdinalIgnoreCase);

    public bool IsValid => errors.Count == 0;

    public IDictionary<string, string[]> Errors => errors.ToDictionary(e => e.Key, e => e.Value.ToArray());

    public Validator Required(string field, string? value, int maxLength = 200)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(field, "Required.");
        }
        else if (value.Length > maxLength)
        {
            Add(field, $"Must be at most {maxLength} characters.");
        }

        return this;
    }

    public Validator MaxLength(string field, string? value, int maxLength)
    {
        if (value is not null && value.Length > maxLength)
        {
            Add(field, $"Must be at most {maxLength} characters.");
        }

        return this;
    }

    public Validator Code(string field, string? value, int maxLength = 30)
    {
        Required(field, value, maxLength);
        if (!string.IsNullOrWhiteSpace(value) && !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '/'))
        {
            Add(field, "Use letters, digits, '-', '_' or '/' only.");
        }

        return this;
    }

    public Validator Must(bool condition, string field, string message)
    {
        if (!condition)
        {
            Add(field, message);
        }

        return this;
    }

    public void Add(string field, string message)
    {
        if (!errors.TryGetValue(field, out var list))
        {
            errors[field] = list = [];
        }

        list.Add(message);
    }
}

public static class Codes
{
    /// <summary>Business codes are stored trimmed and upper-case so uniqueness is case-insensitive.</summary>
    public static string Normalize(string value) => value.Trim().ToUpperInvariant();
}
