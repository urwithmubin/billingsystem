using System.Linq.Expressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;

namespace Platform.Modules.Sales.Endpoints;

/// <summary>Sorting and export shared by the quote, order, challan and e-way bill lists.</summary>
internal static class SalesLists
{
    public const int MaxExport = 10_000;

    /// <summary>Sorts by the key, newest first within equal keys, so that pages never overlap.</summary>
    public static IQueryable<T> Sorted<T, TKey>(this IQueryable<T> q, Expression<Func<T, TKey>> key, bool? desc) where T : Entity =>
        desc == true ? q.OrderByDescending(key).ThenByDescending(e => e.Id) : q.OrderBy(key).ThenByDescending(e => e.Id);

    /// <summary>The whole filtered list as xlsx or csv.</summary>
    public static async Task<IResult> ExportAsync<T>(this IQueryable<T> rows, string format, string name, CancellationToken ct)
    {
        var all = await rows.Take(MaxExport + 1).ToListAsync(ct);
        if (all.Count > MaxExport) throw new BusinessRuleException($"The list has more than {MaxExport:N0} rows. Narrow it with a filter first.");
        return Export.File(all, format, name) ?? Results.Problem(title: "Use xlsx or csv.", statusCode: 400);
    }
}
