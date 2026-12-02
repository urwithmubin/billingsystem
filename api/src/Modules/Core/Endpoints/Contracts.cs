using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Core.Endpoints;

public sealed record AddressDto(string? Line1, string? Line2, string? City, string? State, string? PostalCode, string? Country)
{
    public static AddressDto From(Address a) => new(a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.Country);

    public void ApplyTo(Address a)
    {
        a.Line1 = Line1?.Trim();
        a.Line2 = Line2?.Trim();
        a.City = City?.Trim();
        a.State = State?.Trim();
        a.PostalCode = PostalCode?.Trim();
        a.Country = Country?.Trim().ToUpperInvariant();
    }
}

public sealed record CurrencyDto(Guid Id, string Code, string Name, string? Symbol, short DecimalPlaces);

public sealed record CompanyDto(
    Guid Id,
    string Code,
    string LegalName,
    string? TradeName,
    string? TaxRegistrationNo,
    string? Pan,
    Guid BaseCurrencyId,
    string? BaseCurrencyCode,
    string TimeZone,
    string DateFormat,
    AddressDto Address,
    string? Email,
    string? Phone,
    string? InvoiceFooter,
    RecordStatus Status,
    int BranchCount,
    uint RowVersion);

public sealed record CompanyRequest(
    string Code,
    string LegalName,
    string? TradeName,
    string? TaxRegistrationNo,
    string? Pan,
    Guid BaseCurrencyId,
    string? TimeZone,
    string? DateFormat,
    AddressDto? Address,
    string? Email,
    string? Phone,
    string? InvoiceFooter,
    RecordStatus? Status,
    uint? RowVersion);

public sealed record BranchDto(
    Guid Id,
    Guid CompanyId,
    string Code,
    string Name,
    string? TaxRegistrationNo,
    AddressDto Address,
    RecordStatus Status,
    uint RowVersion);

public sealed record BranchRequest(
    string Code,
    string Name,
    string? TaxRegistrationNo,
    AddressDto? Address,
    RecordStatus? Status,
    uint? RowVersion);

public sealed record FinancialYearDto(Guid Id, Guid CompanyId, string Code, DateOnly StartDate, DateOnly EndDate, bool IsClosed);

public sealed record FinancialYearRequest(string Code, DateOnly StartDate, DateOnly EndDate);
