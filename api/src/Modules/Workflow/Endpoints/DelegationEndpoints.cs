using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Workflow.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Workflow.Endpoints;

/// <summary>
/// Out-of-office cover for approvals. Anyone can hand their own approvals to a colleague for a date range;
/// users who manage workflow can set it up for someone else. Delegations are cancelled, never edited or deleted.
/// </summary>
internal static class DelegationEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/approval-delegations").WithTags("Workflow");

        // Colleagues to hand approvals to (names only).
        group.MapGet("/people", async (IApproverDirectory directory, CancellationToken ct) =>
            (await directory.ActiveUsersAsync(ct)).Select(u => new DelegationPerson(u.UserId, u.Name)).ToList());

        // Delegations from or to the caller; with workflow.manage (or as admin) everyone's.
        group.MapGet("", async (bool? all, PlatformDbContext db, ITenantContext context, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var q = db.Set<ApprovalDelegation>().AsNoTracking();
            if (all != true || !await CanManageAsync(access, ct)) q = q.Where(d => d.FromUserId == context.UserId || d.ToUserId == context.UserId);
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            return (await q.OrderByDescending(d => d.StartsOn).Take(200).ToListAsync(ct)).Select(d => ToDto(d, today)).ToList();
        });

        group.MapPost("", async (DelegationRequest request, PlatformDbContext db, ITenantContext context, IAccessControl access,
            IApproverDirectory directory, IEmailOutbox email, TimeProvider clock, CancellationToken ct) =>
        {
            var from = request.FromUserId ?? context.UserId!.Value;
            if (from != context.UserId && !await CanManageAsync(access, ct)) throw new PermissionDeniedException(Permissions.Setup.WorkflowManage);

            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var fromUser = await directory.UserAsync(from, ct);
            var toUser = await directory.UserAsync(request.ToUserId, ct);
            var overlapping = await db.Set<ApprovalDelegation>().AnyAsync(d => d.FromUserId == from && d.CancelledAt == null
                && d.StartsOn <= request.EndsOn && d.EndsOn >= request.StartsOn, ct);
            var v = new Validator()
                .Must(fromUser is not null, "fromUserId", "Pick an active user.")
                .Must(toUser is not null, "toUserId", "Pick an active user.")
                .Must(request.ToUserId != from, "toUserId", "Pick someone else.")
                .Must(request.EndsOn >= request.StartsOn, "endsOn", "Must be on or after the start date.")
                .Must(request.EndsOn >= today, "endsOn", "Cannot be in the past.")
                .Must(request.EndsOn.DayNumber - request.StartsOn.DayNumber <= 90, "endsOn", "At most 90 days at a time.")
                .Must(!overlapping, "startsOn", "These dates overlap another delegation for the same person. Cancel that one first.")
                .MaxLength("reason", request.Reason, 300);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);

            var d = new ApprovalDelegation
            {
                FromUserId = from, FromUserName = fromUser!.Name, ToUserId = request.ToUserId, ToUserName = toUser!.Name,
                StartsOn = request.StartsOn, EndsOn = request.EndsOn, Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            };
            db.Add(d);
            email.Enqueue(toUser.Email, $"You are covering approvals for {fromUser.Name}",
                $"Hello {toUser.Name},\n\nFrom {request.StartsOn:dd MMM yyyy} to {request.EndsOn:dd MMM yyyy} you can approve documents waiting for {fromUser.Name}" +
                $"{(d.Reason is null ? "" : $" ({d.Reason})")}. They will appear in your approvals inbox.\n",
                "approval.delegated");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(d, today));
        });

        group.MapPost("/{id:guid}/cancel", async (Guid id, PlatformDbContext db, ITenantContext context, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var d = await db.Set<ApprovalDelegation>().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (d is null) return Results.NotFound();
            if (d.FromUserId != context.UserId && !await CanManageAsync(access, ct)) throw new PermissionDeniedException(Permissions.Setup.WorkflowManage);
            d.CancelledAt ??= clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(d, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)));
        });
    }

    private static async Task<bool> CanManageAsync(IAccessControl access, CancellationToken ct) =>
        await access.IsTenantAdminAsync(ct) || await access.HasPermissionAsync(Permissions.Setup.WorkflowManage, ct);

    private static DelegationDto ToDto(ApprovalDelegation d, DateOnly today) => new(d.Id, d.FromUserId, d.FromUserName, d.ToUserId, d.ToUserName,
        d.StartsOn, d.EndsOn, d.Reason, d.CancelledAt is not null,
        d.CancelledAt is not null ? "Cancelled" : d.EndsOn < today ? "Ended" : d.StartsOn > today ? "Scheduled" : "Active");
}
