using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Reports.Domain;

/// <summary>
/// A named set of filters on a dashboard or report page (PRD section 24, "saved dashboard views"). The query is the page's
/// own query string, so a view is just a bookmark the page understands. Shared views are visible to everyone in the tenant.
/// </summary>
public sealed class SavedView : TenantEntity
{
    public Guid UserId { get; set; }
    public string OwnerName { get; set; } = "";

    /// <summary>The page the view belongs to, such as "dashboard" or "reports/project-finance".</summary>
    public required string Page { get; set; }
    public required string Name { get; set; }
    public string Query { get; set; } = "";
    public bool Shared { get; set; }
}

internal sealed class SavedViewConfiguration : IEntityTypeConfiguration<SavedView>
{
    public void Configure(EntityTypeBuilder<SavedView> b)
    {
        b.ToTable("saved_views", "reports");
        b.Property(x => x.OwnerName).HasMaxLength(200);
        b.Property(x => x.Page).HasMaxLength(60);
        b.Property(x => x.Name).HasMaxLength(80);
        b.Property(x => x.Query).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.Page, x.UserId });
    }
}
