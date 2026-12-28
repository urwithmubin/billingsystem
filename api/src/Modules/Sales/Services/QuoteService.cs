using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Sales.Services;

public sealed class QuoteService(PlatformDbContext db, SalesPricing pricing, DocumentPeriods periods, INumberGenerator numbers)
{
    public async Task<QuotePreferencesDto> PreferencesAsync(CancellationToken ct) =>
        await db.Set<QuotePreferences>().AsNoTracking().Select(p => new QuotePreferencesDto(p.ValidityDays, p.Terms, p.Remarks)).SingleOrDefaultAsync(ct)
        ?? new QuotePreferencesDto(30, null, null);

    public Task<List<QuoteCustomField>> FieldsAsync(CancellationToken ct) =>
        db.Set<QuoteCustomField>().OrderBy(f => f.Sequence).ThenBy(f => f.CreatedAt).ToListAsync(ct);

    /// <summary>
    /// Writes a valid request to the quote and numbers a new one, unless it came with its own number (an import).
    /// The caller owns the transaction, because a number is only used when it commits.
    /// </summary>
    public async Task<Validator> ApplyAsync(Quote quote, QuoteRequest r, IReadOnlyList<QuoteCustomField> fields, bool number, CancellationToken ct)
    {
        var v = new Validator().MaxLength("referenceNo", r.ReferenceNo, 100).MaxLength("subject", r.Subject, 200)
            .Must(r.ValidUntil is null || r.ValidUntil >= r.QuoteDate, "validUntil", "Must be on or after the quote date.")
            .Must(quote.Status is QuoteStatus.Draft or QuoteStatus.Sent, "status", "Only draft and sent quotes can be edited.");
        var values = Values(quote, r.CustomFields ?? [], fields, v);
        await pricing.ApplyAsync(quote, quote.Lines, quote.TaxLines, r, r.QuoteDate, SalesLineRule.Items, v, ct);
        if (!v.IsValid) return v;

        quote.QuoteDate = r.QuoteDate;
        quote.ValidUntil = r.ValidUntil;
        quote.ReferenceNo = SalesPricing.Clean(r.ReferenceNo);
        quote.Subject = SalesPricing.Clean(r.Subject);
        quote.CustomFields = values;
        if (number && quote.QuoteNo.Length == 0)
        {
            var context = await periods.ContextAsync(quote.CompanyId, quote.BranchId, quote.QuoteDate, ct: ct);
            // An imported quote may already use the next number.
            do quote.QuoteNo = await numbers.NextAsync(DocumentTypes.Quote, context, ct);
            while (await db.Set<Quote>().AnyAsync(q => q.QuoteNo == quote.QuoteNo, ct));
        }

        return v;
    }

    private static Dictionary<string, string> Values(Quote quote, Dictionary<string, string?> given, IReadOnlyList<QuoteCustomField> fields, Validator v)
    {
        // Values of fields that are switched off stay on the quote.
        var result = new Dictionary<string, string>(quote.CustomFields);
        foreach (var f in fields.Where(f => f.IsActive))
        {
            var key = f.Id.ToString();
            var name = $"customFields.{key}";
            var text = SalesPricing.Clean(given.GetValueOrDefault(key));
            if (text is null)
            {
                result.Remove(key);
                if (f.Required) v.Add(name, $"{f.Label} is required.");
                continue;
            }

            var valid = f.Type switch
            {
                CustomFieldType.Number => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
                CustomFieldType.Date => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                CustomFieldType.YesNo => text is "Yes" or "No",
                CustomFieldType.Choice => f.Choices.Contains(text),
                _ => text.Length <= 500,
            };
            v.Must(valid, name, f.Type switch
            {
                CustomFieldType.Number => $"{f.Label} must be a number.",
                CustomFieldType.Date => $"{f.Label} must be a date (yyyy-mm-dd).",
                CustomFieldType.YesNo => $"{f.Label} must be Yes or No.",
                CustomFieldType.Choice => $"{f.Label} must be one of: {string.Join(", ", f.Choices)}.",
                _ => $"{f.Label} must be at most 500 characters.",
            });
            result[key] = text;
        }

        return result;
    }
}
