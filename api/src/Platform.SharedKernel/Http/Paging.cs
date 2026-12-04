using Microsoft.EntityFrameworkCore;

namespace Platform.SharedKernel.Http;

/// <summary>Query-string paging and search shared by every list endpoint.</summary>
public sealed record PageQuery(int? Page, int? PageSize, string? Search)
{
    public const int MaxPageSize = 200;

    public int SafePage => Math.Max(1, Page ?? 1);

    public int SafePageSize => Math.Clamp(PageSize ?? 25, 1, MaxPageSize);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public static class PagingExtensions
{
    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, PageQuery page, CancellationToken ct)
    {
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page.SafePage - 1) * page.SafePageSize).Take(page.SafePageSize).ToListAsync(ct);
        return new PagedResult<T>(items, page.SafePage, page.SafePageSize, total);
    }
}
