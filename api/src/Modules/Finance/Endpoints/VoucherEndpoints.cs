using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Finance.Services;
using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Finance.Endpoints;

public sealed record VoucherListItem(Guid Id, VoucherType VoucherType, string? VoucherNo, DateOnly VoucherDate, string CompanyName, string? Reference, string? Narration,
    decimal Total, VoucherStatus Status);

public sealed record VoucherLineDto(int LineNo, Guid AccountId, string AccountCode, string AccountName, Guid? PartyId, string? PartyName, Guid? ProjectId, string? ProjectCode,
    decimal Debit, decimal Credit, string? Narration);

public sealed record VoucherDetailDto(Guid Id, VoucherType VoucherType, string? VoucherNo, DateOnly VoucherDate, Guid CompanyId, string CompanyName, string? Reference,
    string? Narration, decimal Total, VoucherStatus Status, string CreatedByName, DateTimeOffset CreatedAt, string? PostedByName, DateTimeOffset? PostedAt,
    DateTimeOffset? CancelledAt, string? CancelReason, List<VoucherLineDto> Lines, uint RowVersion);

public sealed record VoucherActionRequest(string? Remarks, uint? RowVersion);

public sealed record PartyOption(Guid Id, string Code, string Name);

/// <summary>Vouchers entered by hand.</summary>
internal static class VoucherEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        const string view = Permissions.Finance.View, manage = Permissions.Finance.VouchersManage;
        var group = api.MapGroup("/finance/vouchers").WithTags("Finance");

        group.MapGet("/", async ([AsParameters] PageQuery page, VoucherType? type, VoucherStatus? status, Guid? companyId, DateOnly? from, DateOnly? to,
            PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = await VisibleAsync(db, access, ct);
            if (type is not null) q = q.Where(x => x.VoucherType == type);
            if (status is not null) q = q.Where(x => x.Status == status);
            if (companyId is not null) q = q.Where(x => x.CompanyId == companyId);
            if (from is not null) q = q.Where(x => x.VoucherDate >= from);
            if (to is not null) q = q.Where(x => x.VoucherDate <= to);
            if (!string.IsNullOrWhiteSpace(page.Search))
            {
                var term = $"%{page.Search.Trim()}%";
                q = q.Where(x => EF.Functions.ILike(x.VoucherNo!, term) || EF.Functions.ILike(x.Narration!, term) || EF.Functions.ILike(x.Reference!, term));
            }

            return await q.AsNoTracking().OrderByDescending(x => x.VoucherDate).ThenByDescending(x => x.CreatedAt)
                .Select(x => new VoucherListItem(x.Id, x.VoucherType, x.VoucherNo, x.VoucherDate, x.Company!.LegalName, x.Reference, x.Narration, x.Total, x.Status))
                .ToPagedAsync(page, ct);
        }).RequirePermission(view, manage);

        group.MapGet("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
            await LoadAsync(db, access, id, ct) is { } voucher ? Results.Ok(await ToDtoAsync(db, voucher, ct)) : Results.NotFound()).RequirePermission(view, manage);

        group.MapPost("/", async (VoucherRequest r, PlatformDbContext db, VoucherService service, ITenantContext context, CancellationToken ct) =>
        {
            var v = await service.ValidateAsync(r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            var voucher = new JournalVoucher { CreatedByName = context.UserName ?? "" };
            db.Add(voucher);
            service.Apply(voucher, r);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/finance/vouchers/{voucher.Id}", await ReadAsync(db, voucher.Id, ct));
        }).RequirePermission(manage);

        group.MapPut("/{id:guid}", async (Guid id, VoucherRequest r, PlatformDbContext db, IAccessControl access, VoucherService service, CancellationToken ct) =>
        {
            var voucher = await LoadAsync(db, access, id, ct);
            if (voucher is null) return Results.NotFound();
            if (voucher.Status != VoucherStatus.Draft) return Results.Problem(title: "Only a draft can be edited. Cancel this voucher and enter it again.", statusCode: 422);
            Concurrency.Expect(db, voucher, r.RowVersion);
            var v = await service.ValidateAsync(r, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            service.Apply(voucher, r);
            // Touch the header even when only lines changed, so that the row version moves on.
            db.Entry(voucher).Property(x => x.Total).IsModified = true;
            await db.SaveChangesAsync(ct);
            return Results.Ok(await ReadAsync(db, id, ct));
        }).RequirePermission(manage);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var voucher = await LoadAsync(db, access, id, ct);
            if (voucher is null) return Results.NotFound();
            if (voucher.Status != VoucherStatus.Draft) return Results.Problem(title: "Only a draft can be deleted. Cancel a posted voucher instead.", statusCode: 422);
            db.Remove(voucher);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(manage);

        group.MapPost("/{id:guid}/post", (Guid id, VoucherActionRequest r, PlatformDbContext db, IAccessControl access, VoucherService service, CancellationToken ct) =>
            ActAsync(db, access, id, r, x => service.PostAsync(x, ct), ct)).RequirePermission(manage);

        group.MapPost("/{id:guid}/cancel", (Guid id, VoucherActionRequest r, PlatformDbContext db, IAccessControl access, VoucherService service, CancellationToken ct) =>
            ActAsync(db, access, id, r, x => service.CancelAsync(x, r.Remarks, ct), ct)).RequirePermission(manage);

        // Customers, vendors or employees, for the lines of a control account and the ledger filter.
        api.MapGet("/finance/parties/{kind}", async (PartyKind kind, PlatformDbContext db, CancellationToken ct) =>
            Enum.IsDefined(kind) ? Results.Ok(await PartyNames.Query(db, kind).OrderBy(p => p.Name).Select(p => new PartyOption(p.Id, p.Code, p.Name)).ToListAsync(ct)) : Results.NotFound())
            .WithTags("Finance").RequirePermission(view, manage);
    }

    private static async Task<IResult> ActAsync(PlatformDbContext db, IAccessControl access, Guid id, VoucherActionRequest r, Func<JournalVoucher, Task> act, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var voucher = await LoadAsync(db, access, id, ct);
        if (voucher is null) return Results.NotFound();
        Concurrency.Expect(db, voucher, r.RowVersion);
        await act(voucher);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await ReadAsync(db, id, ct));
    }

    private static async Task<IQueryable<JournalVoucher>> VisibleAsync(PlatformDbContext db, IAccessControl access, CancellationToken ct)
    {
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        return allowed is null ? db.Set<JournalVoucher>() : db.Set<JournalVoucher>().Where(x => allowed.Contains(x.CompanyId));
    }

    private static async Task<JournalVoucher?> LoadAsync(PlatformDbContext db, IAccessControl access, Guid id, CancellationToken ct) =>
        await (await VisibleAsync(db, access, ct)).Include(x => x.Lines).Include(x => x.Company).SingleOrDefaultAsync(x => x.Id == id, ct);

    private static async Task<VoucherDetailDto> ReadAsync(PlatformDbContext db, Guid id, CancellationToken ct) =>
        await ToDtoAsync(db, await db.Set<JournalVoucher>().AsNoTracking().Include(x => x.Lines).Include(x => x.Company).SingleAsync(x => x.Id == id, ct), ct);

    private static async Task<VoucherDetailDto> ToDtoAsync(PlatformDbContext db, JournalVoucher x, CancellationToken ct)
    {
        var accountIds = x.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Set<LedgerAccount>().AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var projectIds = x.Lines.Select(l => l.ProjectId).OfType<Guid>().Distinct().ToList();
        var projects = projectIds.Count == 0 ? [] : await db.Set<Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var parties = await PartyNames.LoadAsync(db, x.Lines.Select(l => l.PartyId), ct);
        return new VoucherDetailDto(x.Id, x.VoucherType, x.VoucherNo, x.VoucherDate, x.CompanyId, x.Company!.LegalName, x.Reference, x.Narration, x.Total, x.Status,
            x.CreatedByName, x.CreatedAt, x.PostedByName, x.PostedAt, x.CancelledAt, x.CancelReason,
            [.. x.Lines.OrderBy(l => l.LineNo).Select(l => new VoucherLineDto(l.LineNo, l.AccountId, accounts[l.AccountId].Code, accounts[l.AccountId].Name, l.PartyId,
                l.PartyId is { } p ? parties.GetValueOrDefault(p)?.Name : null, l.ProjectId, l.ProjectId is { } pr ? projects.GetValueOrDefault(pr) : null, l.Debit, l.Credit, l.Narration))],
            x.RowVersion);
    }
}
