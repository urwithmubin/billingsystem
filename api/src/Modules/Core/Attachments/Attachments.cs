using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Core.Attachments;

/// <summary>A file attached to a business record (PO, invoice, expense bill, vendor document). The bytes live in <see cref="IFileStore"/>.</summary>
public sealed class Attachment : TenantEntity
{
    public required string EntityType { get; set; }
    public Guid EntityId { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public required string StorageKey { get; set; }
    public required string Sha256 { get; set; }
}

/// <summary>
/// Which record types accept attachments and the permissions to see and add them. Modules register one per type,
/// e.g. <c>services.AddSingleton(new AttachmentRule("Invoice", [Sales.View], [Sales.InvoicesManage]))</c>.
/// </summary>
public sealed record AttachmentRule(string EntityType, string[] ViewPermissions, string[] ManagePermissions);

public interface IFileStore
{
    Task SaveAsync(string key, Stream content, CancellationToken ct);
    Stream Open(string key);
    void Delete(string key);
}

/// <summary>Stores files under a local folder (a mounted volume in Docker). Swap for blob storage in production.</summary>
public sealed class LocalFileStore(IConfiguration configuration) : IFileStore
{
    private readonly string root = Path.GetFullPath(configuration["Storage:Path"] ?? Path.Combine(AppContext.BaseDirectory, "data", "files"));

    public async Task SaveAsync(string key, Stream content, CancellationToken ct)
    {
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = File.Create(path);
        await content.CopyToAsync(file, ct);
    }

    public Stream Open(string key) => File.OpenRead(PathFor(key));

    public void Delete(string key)
    {
        var path = PathFor(key);
        if (File.Exists(path)) File.Delete(path);
    }

    private string PathFor(string key)
    {
        var path = Path.GetFullPath(Path.Combine(root, key));
        if (!path.StartsWith(root, StringComparison.Ordinal)) throw new InvalidOperationException("Invalid storage key.");
        return path;
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> b)
    {
        b.ToTable("attachments", "system");
        b.Property(x => x.EntityType).HasMaxLength(50);
        b.Property(x => x.FileName).HasMaxLength(255);
        b.Property(x => x.ContentType).HasMaxLength(100);
        b.Property(x => x.StorageKey).HasMaxLength(300);
        b.Property(x => x.Sha256).HasMaxLength(64);
        b.HasIndex(x => new { x.TenantId, x.EntityType, x.EntityId });
    }
}

public sealed record AttachmentDto(Guid Id, string EntityType, Guid EntityId, string FileName, string ContentType, long SizeBytes, Guid? UploadedBy, DateTimeOffset UploadedAt);

internal static class AttachmentEndpoints
{
    public const long MaxBytes = 10 * 1024 * 1024;

    private static readonly Dictionary<string, string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".csv"] = "text/csv",
        [".txt"] = "text/plain",
    };

    private static async Task<AttachmentRule?> RuleAsync(IEnumerable<AttachmentRule> rules, IAccessControl access, string entityType, bool manage, CancellationToken ct)
    {
        var rule = rules.FirstOrDefault(r => string.Equals(r.EntityType, entityType, StringComparison.OrdinalIgnoreCase));
        if (rule is null) return null;
        foreach (var permission in manage ? rule.ManagePermissions : rule.ViewPermissions.Concat(rule.ManagePermissions))
        {
            if (await access.HasPermissionAsync(permission, ct)) return rule;
        }

        throw new PermissionDeniedException(string.Join(" or ", manage ? rule.ManagePermissions : rule.ViewPermissions));
    }

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/attachments").WithTags("Attachments");

        group.MapGet("/", async (string entityType, Guid entityId, PlatformDbContext db, IEnumerable<AttachmentRule> rules, IAccessControl access, CancellationToken ct) =>
        {
            if (await RuleAsync(rules, access, entityType, false, ct) is null) return Results.NotFound();
            return Results.Ok(await db.Set<Attachment>().AsNoTracking()
                .Where(a => a.EntityType == entityType && a.EntityId == entityId).OrderBy(a => a.CreatedAt)
                .Select(a => new AttachmentDto(a.Id, a.EntityType, a.EntityId, a.FileName, a.ContentType, a.SizeBytes, a.CreatedBy, a.CreatedAt))
                .ToListAsync(ct));
        });

        group.MapPost("/", async (HttpRequest http, PlatformDbContext db, IFileStore store, IEnumerable<AttachmentRule> rules, IAccessControl access,
            ITenantContext tenant, CancellationToken ct) =>
        {
            if (!http.HasFormContentType) return Results.BadRequest();
            var form = await http.ReadFormAsync(ct);
            var entityType = form["entityType"].ToString();
            var file = form.Files.GetFile("file");
            if (!Guid.TryParse(form["entityId"], out var entityId) || file is null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Choose a file and the record it belongs to."] });
            var rule = await RuleAsync(rules, access, entityType, true, ct);
            if (rule is null) return Results.ValidationProblem(new Dictionary<string, string[]> { ["entityType"] = ["Attachments are not allowed here."] });

            var extension = Path.GetExtension(file.FileName);
            if (!AllowedTypes.TryGetValue(extension, out var contentType))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Allowed: PDF, images, Excel, Word, CSV and text files."] });
            if (file.Length is 0 or > MaxBytes)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Files must be between 1 byte and 10 MB."] });

            var attachment = new Attachment
            {
                EntityType = rule.EntityType,
                EntityId = entityId,
                FileName = Path.GetFileName(file.FileName)[..Math.Min(255, Path.GetFileName(file.FileName).Length)],
                ContentType = contentType,
                SizeBytes = file.Length,
                StorageKey = "",
                Sha256 = "",
            };
            attachment.StorageKey = $"{tenant.TenantId:N}/{DateTime.UtcNow:yyyy/MM}/{attachment.Id:N}{extension.ToLowerInvariant()}";

            await using (var buffer = new MemoryStream())
            {
                await file.CopyToAsync(buffer, ct);
                attachment.Sha256 = Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
                buffer.Position = 0;
                await store.SaveAsync(attachment.StorageKey, buffer, ct);
            }

            db.Add(attachment);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/attachments/{attachment.Id}",
                new AttachmentDto(attachment.Id, attachment.EntityType, entityId, attachment.FileName, contentType, attachment.SizeBytes, attachment.CreatedBy, attachment.CreatedAt));
        }).DisableAntiforgery();

        group.MapGet("/{id:guid}/content", async (Guid id, PlatformDbContext db, IFileStore store, IEnumerable<AttachmentRule> rules, IAccessControl access, CancellationToken ct) =>
        {
            var a = await db.Set<Attachment>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (a is null || await RuleAsync(rules, access, a.EntityType, false, ct) is null) return Results.NotFound();
            return Results.File(store.Open(a.StorageKey), a.ContentType, a.FileName);
        });

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IFileStore store, IEnumerable<AttachmentRule> rules, IAccessControl access, CancellationToken ct) =>
        {
            var a = await db.Set<Attachment>().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (a is null || await RuleAsync(rules, access, a.EntityType, true, ct) is null) return Results.NotFound();
            db.Remove(a);
            await db.SaveChangesAsync(ct);
            store.Delete(a.StorageKey);
            return Results.NoContent();
        });
    }
}

public static class AttachmentServiceExtensions
{
    public static IServiceCollection AddAttachmentRule(this IServiceCollection services, string entityType, string[] view, string[] manage) =>
        services.AddSingleton(new AttachmentRule(entityType, view, manage));
}
