using Microsoft.EntityFrameworkCore;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Masters.Services;

/// <summary>
/// The customer or vendor as printed on a document. It travels with the document, so whoever may open the document can
/// print it without access to the masters.
/// </summary>
public sealed record PartyDto(string Code, string Name, AddressModel Address, AddressModel? ShippingAddress, string? TaxRegistrationNo, string? Pan,
    string? ContactName, string? Phone, string? Email);

public static class PartyDetails
{
    public static Task<PartyDto?> CustomerAsync(PlatformDbContext db, Guid? id, CancellationToken ct) => id is null
        ? Task.FromResult<PartyDto?>(null)
        : db.Set<Customer>().AsNoTracking().Where(c => c.Id == id).Select(c => new PartyDto(c.Code, c.LegalName,
            new AddressModel(c.BillingAddress.Line1, c.BillingAddress.Line2, c.BillingAddress.City, c.BillingAddress.State, c.BillingAddress.PostalCode, c.BillingAddress.Country),
            new AddressModel(c.ShippingAddress.Line1, c.ShippingAddress.Line2, c.ShippingAddress.City, c.ShippingAddress.State, c.ShippingAddress.PostalCode, c.ShippingAddress.Country),
            c.TaxRegistrationNo, c.Pan, c.ContactName, c.Phone, c.Email)).SingleOrDefaultAsync(ct);

    public static Task<PartyDto?> VendorAsync(PlatformDbContext db, Guid? id, CancellationToken ct) => id is null
        ? Task.FromResult<PartyDto?>(null)
        : db.Set<Vendor>().AsNoTracking().Where(v => v.Id == id).Select(v => new PartyDto(v.Code, v.LegalName,
            new AddressModel(v.Address.Line1, v.Address.Line2, v.Address.City, v.Address.State, v.Address.PostalCode, v.Address.Country), null,
            v.TaxRegistrationNo, v.Pan, v.ContactName, v.Phone, v.Email)).SingleOrDefaultAsync(ct);
}
