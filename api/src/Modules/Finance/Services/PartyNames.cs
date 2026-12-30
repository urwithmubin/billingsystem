using Microsoft.EntityFrameworkCore;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.People.Domain;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Finance.Services;

/// <summary>Set by property, not constructor, so that queries can still filter and sort on it.</summary>
public sealed record PartyName
{
    public Guid Id { get; init; }
    public required string Code { get; init; }
    public required string Name { get; init; }
}

internal static class PartyNames
{
    public static IQueryable<PartyName> Query(PlatformDbContext db, PartyKind kind) => kind switch
    {
        PartyKind.Customer => db.Set<Customer>().AsNoTracking().Select(c => new PartyName { Id = c.Id, Code = c.Code, Name = c.LegalName }),
        PartyKind.Vendor => db.Set<Vendor>().AsNoTracking().Select(v => new PartyName { Id = v.Id, Code = v.Code, Name = v.LegalName }),
        _ => db.Set<Employee>().AsNoTracking().Select(e => new PartyName { Id = e.Id, Code = e.Code, Name = e.Name }),
    };

    /// <summary>Names for ids of any kind.</summary>
    public static async Task<Dictionary<Guid, PartyName>> LoadAsync(PlatformDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        var result = new Dictionary<Guid, PartyName>();
        if (wanted.Count == 0) return result;
        foreach (var c in await db.Set<Customer>().AsNoTracking().Where(c => wanted.Contains(c.Id)).Select(c => new PartyName { Id = c.Id, Code = c.Code, Name = c.LegalName }).ToListAsync(ct)) result[c.Id] = c;
        if (result.Count < wanted.Count)
            foreach (var v in await db.Set<Vendor>().AsNoTracking().Where(v => wanted.Contains(v.Id)).Select(v => new PartyName { Id = v.Id, Code = v.Code, Name = v.LegalName }).ToListAsync(ct)) result[v.Id] = v;
        if (result.Count < wanted.Count)
            foreach (var e in await db.Set<Employee>().AsNoTracking().Where(e => wanted.Contains(e.Id)).Select(e => new PartyName { Id = e.Id, Code = e.Code, Name = e.Name }).ToListAsync(ct)) result[e.Id] = e;
        return result;
    }
}
