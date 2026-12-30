using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Attachments;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Core.Endpoints;

/// <summary>What is printed about the company at the top of its documents.</summary>
public sealed record LetterheadDto(Guid CompanyId, string LegalName, bool HasLogo, bool Active, AddressDto Address, string? TaxRegistrationNo, string? Pan,
    string? Phone, string? Email);

/// <summary>
/// The logo printed at the top of a company's documents. It is kept as an attachment of a type that has no
/// <see cref="AttachmentRule"/>, so only these endpoints can reach it. Reading needs access to the company but no
/// setup permission, because everyone who prints a document needs the logo.
/// </summary>
internal static class CompanyLogoEndpoints
{
    public const string EntityType = "CompanyLogo";
    public const long MaxBytes = 2 * 1024 * 1024;

    public static void Map(IEndpointRouteBuilder api)
    {
        var companies = api.MapGroup("/companies").WithTags("Company logo");

        // Heads every printed document. Inactive companies are included because their old documents can still be printed.
        companies.MapGet("/letterheads", async (PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            await (await CoreEndpoints.VisibleCompanies(db, access, ct)).AsNoTracking().OrderBy(c => c.Code)
                .Select(c => new LetterheadDto(c.Id, c.LegalName, db.Set<Attachment>().Any(a => a.EntityType == EntityType && a.EntityId == c.Id),
                    c.Status == RecordStatus.Active,
                    new AddressDto(c.Address.Line1, c.Address.Line2, c.Address.City, c.Address.State, c.Address.PostalCode, c.Address.Country),
                    c.TaxRegistrationNo, c.Pan, c.Phone, c.Email))
                .ToListAsync(ct));

        companies.MapGet("/{companyId:guid}/logo", async (Guid companyId, PlatformDbContext db, IFileStore store, IAccessControl access, CancellationToken ct) =>
        {
            if (!await VisibleAsync(db, access, companyId, ct)) return Results.NotFound();
            var logo = await Logos(db, companyId).AsNoTracking().OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync(ct);
            return logo is null ? Results.NoContent() : Results.File(store.Open(logo.StorageKey), logo.ContentType);
        });

        companies.MapPut("/{companyId:guid}/logo", async (Guid companyId, HttpRequest http, PlatformDbContext db, IFileStore store, IAccessControl access,
            ITenantContext tenant, CancellationToken ct) =>
        {
            if (!await VisibleAsync(db, access, companyId, ct)) return Results.NotFound();
            var file = http.HasFormContentType ? (await http.ReadFormAsync(ct)).Files.GetFile("file") : null;
            if (file is null) return Invalid("Choose an image.");
            if (file.Length is 0 or > MaxBytes) return Invalid("The logo must be 2 MB or smaller.");

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            if (Detect(bytes) is not { } type) return Invalid("Use a PNG or JPG image.");

            var name = Path.GetFileName(file.FileName);
            var logo = new Attachment
            {
                EntityType = EntityType,
                EntityId = companyId,
                FileName = name[..Math.Min(255, name.Length)],
                ContentType = type.ContentType,
                SizeBytes = bytes.Length,
                StorageKey = "",
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            };
            logo.StorageKey = $"{tenant.TenantId:N}/logos/{logo.Id:N}{type.Extension}";
            buffer.Position = 0;
            await store.SaveAsync(logo.StorageKey, buffer, ct);

            var replaced = await Logos(db, companyId).ToListAsync(ct);
            db.RemoveRange(replaced);
            db.Add(logo);
            await db.SaveChangesAsync(ct);
            foreach (var old in replaced) store.Delete(old.StorageKey);
            return Results.NoContent();
        }).RequirePermission(Permissions.Setup.CompaniesManage).DisableAntiforgery();

        companies.MapDelete("/{companyId:guid}/logo", async (Guid companyId, PlatformDbContext db, IFileStore store, IAccessControl access, CancellationToken ct) =>
        {
            if (!await VisibleAsync(db, access, companyId, ct)) return Results.NotFound();
            var logos = await Logos(db, companyId).ToListAsync(ct);
            db.RemoveRange(logos);
            await db.SaveChangesAsync(ct);
            foreach (var logo in logos) store.Delete(logo.StorageKey);
            return Results.NoContent();
        }).RequirePermission(Permissions.Setup.CompaniesManage);
    }

    private static async Task<bool> VisibleAsync(PlatformDbContext db, IAccessControl access, Guid companyId, CancellationToken ct) =>
        await (await CoreEndpoints.VisibleCompanies(db, access, ct)).AnyAsync(c => c.Id == companyId, ct);

    private static IQueryable<Attachment> Logos(PlatformDbContext db, Guid companyId) =>
        db.Set<Attachment>().Where(a => a.EntityType == EntityType && a.EntityId == companyId);

    private static IResult Invalid(string message) => Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = [message] });

    /// <summary>Goes by the file's first bytes, not its name, so nothing but a real image is ever served back.</summary>
    private static (string ContentType, string Extension)? Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return ("image/png", ".png");
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return ("image/jpeg", ".jpg");
        return null;
    }
}
