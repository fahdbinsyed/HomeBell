using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Domain.Localization;
using HomeBell.BuildingBlocks.Infrastructure.Http;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Dismissal.Domain;
using HomeBell.Modules.Notifications.Contracts;
using HomeBell.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using P = HomeBell.BuildingBlocks.Domain.Contract.Permission;

namespace HomeBell.Modules.Dismissal.Infrastructure;

public sealed record QueueEventDto(Guid EventId, string Type, int Version, Guid TenantId, DateOnly QueueDate, long Seq, DateTimeOffset OccurredAt, object Data);

public sealed record QueueEventPageDto(IReadOnlyList<QueueEventDto> Events, long LatestSeq, bool HasMore);

public sealed record SentOutBulkBody(List<Guid>? RequestIds);

public sealed record BulkFailureDto(Guid Id, string Code, string? Detail = null);

public sealed record BulkActionResultDto(IReadOnlyList<Guid> Succeeded, IReadOnlyList<BulkFailureDto> Failed);

public sealed record StaffCancelBody(string? Reason);

public sealed record ResolveBody(string? Resolution, string? Note);

/// <summary>Staff live queue and pickup actions (/v1/t/{tenantId}/queue, /pickup-requests).</summary>
internal static class QueueEndpoints
{
    public const int MaxCatchUp = 500;

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var t = endpoints.MapGroup("/v1/t/{tenantId:guid}");

        t.MapGet("/queue", async (Guid tenantId, DateOnly? queueDate, string[]? state, Guid? classId, string? q, DismissalDbContext db, PickupViews views,
            ITenantDirectory tenants, IEntitlements entitlements, IClock clock, CancellationToken ct) =>
        {
            var date = queueDate ?? await TodayAsync(tenants, tenantId, clock, ct);
            var query = db.Pickups.AsNoTracking().Where(p => p.QueueDate == date);
            if (state is { Length: > 0 })
            {
                query = query.Where(p => state.Contains(p.State));
            }

            if (classId is { } c)
            {
                query = query.Where(p => p.ClassId == c);
            }

            var rows = await query.OrderBy(p => p.RequestedAt).ThenBy(p => p.Id).ToListAsync(ct);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var needle = q.Trim();
                rows = rows.Where(p => Contains(p.StudentFirstName, needle) || Contains(p.StudentLastName, needle) || Contains(p.StudentPreferredName, needle) || Contains(p.GuardianName, needle)).ToList();
            }

            var settings = await views.SettingsAsync(tenantId, ct);
            var positions = await views.PositionsAsync(tenantId, date, ct);
            return new QueueSnapshotDto(tenantId, date, await db.LatestSeqAsync(tenantId, date, ct),
                rows.Select(p => views.QueueItem(p, settings, positions)).ToList(),
                settings.SentOutStepEnabled && await entitlements.HasFeatureAsync(tenantId, FeatureKey.DismissalSentOutStep, ct),
                settings.RequestedStaleMinutes, clock.UtcNow);
        }).RequireTenantPermission(P.SchoolQueueRead);

        t.MapGet("/queue/events", async (Guid tenantId, DateOnly? queueDate, long? afterSeq, DismissalDbContext db, ITenantDirectory tenants, IClock clock, CancellationToken ct) =>
        {
            var date = queueDate ?? await TodayAsync(tenants, tenantId, clock, ct);
            var after = Math.Max(0, afterSeq ?? 0);
            var (events, latest) = await CatchUpAsync(db, tenantId, date, after, ct);
            return new QueueEventPageDto(events.Select(e => new QueueEventDto(e.Id, e.Type, 1, tenantId, date, e.Seq, e.OccurredAt,
                new { item = JsonDocument.Parse(e.ItemJson).RootElement })).ToList(), latest, false);
        }).RequireTenantPermission(P.SchoolQueueRead);

        t.MapGet("/pickup-requests/{requestId:guid}", async (Guid requestId, DismissalDbContext db, PickupViews views, CancellationToken ct) =>
        {
            var p = await db.Pickups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw Problem.NotFound();
            return await views.DetailAsync(p, ct);
        }).RequireTenantPermission(P.SchoolQueueRead);

        t.MapPost("/pickup-requests/{requestId:guid}/sent-out", async (Guid tenantId, Guid requestId, ICurrentActor actor, DismissalDbContext db, PickupViews views,
            PickupEngine engine, IEntitlements entitlements, IUnitOfWork uow, CancellationToken ct) =>
        {
            await RequireSentOutStepAsync(tenantId, views, entitlements, ct);
            var p = await db.Pickups.FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw Problem.NotFound();
            if (p.State != PickupRequestState.SentOut)
            {
                if (p.State != PickupRequestState.Requested)
                {
                    throw Problem.Of(p.ClosedAt is not null ? ErrorCodes.PickupRequestClosed : ErrorCodes.InvalidPickupTransition,
                        meta: new Dictionary<string, object?> { ["currentState"] = p.State });
                }

                await uow.ExecuteAsync(ct2 => SendOutAsync(p, actor, views, engine, ct2), ct);
            }

            return await ItemAsync(p, views, ct);
        }).RequireTenantPermission(P.SchoolQueueDispatch, isWrite: true).RequireIdempotency("dismissal.pickup.sent_out").FlushRealtime();

        t.MapPost("/pickup-requests/sent-out", async (Guid tenantId, SentOutBulkBody b, ICurrentActor actor, DismissalDbContext db, PickupViews views,
            PickupEngine engine, IEntitlements entitlements, IUnitOfWork uow, CancellationToken ct) =>
        {
            new Validator().Required("requestIds", b.RequestIds).ThrowIfInvalid();
            if (b.RequestIds!.Count is 0 or > 50)
            {
                throw Problem.Of(ErrorCodes.ValidationFailed, "Send between 1 and 50 requests.");
            }

            await RequireSentOutStepAsync(tenantId, views, entitlements, ct);
            var ids = b.RequestIds.Distinct().ToList();
            var rows = await db.Pickups.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            var succeeded = new List<Guid>();
            var failed = new List<BulkFailureDto>();
            await uow.ExecuteAsync(async ct2 =>
            {
                foreach (var id in ids)
                {
                    if (!rows.TryGetValue(id, out var p))
                    {
                        failed.Add(new BulkFailureDto(id, ErrorCodes.NotFound));
                    }
                    else if (p.State == PickupRequestState.SentOut)
                    {
                        succeeded.Add(id);
                    }
                    else if (p.State != PickupRequestState.Requested)
                    {
                        failed.Add(new BulkFailureDto(id, ErrorCodes.InvalidPickupTransition, $"Request is {p.State}"));
                    }
                    else
                    {
                        await SendOutAsync(p, actor, views, engine, ct2);
                        succeeded.Add(id);
                    }
                }
            }, ct);
            return new BulkActionResultDto(succeeded, failed);
        }).RequireTenantPermission(P.SchoolQueueDispatch, isWrite: true).RequireIdempotency("dismissal.pickup.sent_out_bulk").FlushRealtime();

        t.MapPost("/pickup-requests/{requestId:guid}/cancel", async (Guid requestId, StaffCancelBody b, ICurrentActor actor, DismissalDbContext db, PickupViews views,
            PickupEngine engine, IUnitOfWork uow, CancellationToken ct) =>
        {
            var reason = b.Reason?.Trim();
            if (reason is null || reason.Length < 3 || reason.Length > 500)
            {
                throw new ApiProblemException(ErrorCodes.ValidationFailed, "A reason is required.", errors: [new FieldError("reason", "required", "A reason is required")]);
            }

            var p = await db.Pickups.FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw Problem.NotFound();
            if (!p.IsOpen)
            {
                throw Problem.Of(ErrorCodes.PickupRequestClosed, meta: new Dictionary<string, object?> { ["currentState"] = p.State });
            }

            await uow.ExecuteAsync(ct2 => engine.TransitionAsync(p, PickupRequestState.Cancelled, PickupActor.Staff(actor), reason, ct2), ct);
            return await ItemAsync(p, views, ct);
        }).RequireTenantPermission(P.SchoolQueueDispatch, isWrite: true).FlushRealtime();

        t.MapPost("/pickup-requests/{requestId:guid}/resolve", async (Guid requestId, ResolveBody b, ICurrentActor actor, DismissalDbContext db, PickupViews views,
            PickupEngine engine, IUnitOfWork uow, CancellationToken ct) =>
        {
            var p = await db.Pickups.FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw Problem.NotFound();
            if (p.State != PickupRequestState.Exception)
            {
                throw Problem.Of(ErrorCodes.InvalidPickupTransition, "Only exceptions can be resolved", new Dictionary<string, object?> { ["currentState"] = p.State });
            }

            if (!PickupResolution.IsValid(b.Resolution))
            {
                throw new ApiProblemException(ErrorCodes.ValidationFailed, "Choose a resolution.", errors: [new FieldError("resolution", "invalid", "Choose a resolution")]);
            }

            var note = b.Note?.Trim();
            if (string.IsNullOrEmpty(note) || note.Length > 500)
            {
                throw new ApiProblemException(ErrorCodes.ValidationFailed, "Add a note describing the follow-up.", errors: [new FieldError("note", "required", "Add a note describing the follow-up")]);
            }

            await uow.ExecuteAsync(ct2 => engine.TransitionAsync(p, PickupRequestState.Resolved, PickupActor.Staff(actor), note, ct2, before: (x, _) => x.SetResolution(b.Resolution!)), ct);
            return await ItemAsync(p, views, ct);
        }).RequireTenantPermission(P.SchoolQueueResolve, isWrite: true).FlushRealtime();
    }

    internal static async Task<(List<QueueEvent> Events, long Latest)> CatchUpAsync(DismissalDbContext db, Guid tenantId, DateOnly date, long after, CancellationToken ct)
    {
        var latest = await db.LatestSeqAsync(tenantId, date, ct);
        var events = await db.Events.AsNoTracking()
            .Where(e => e.QueueDate == date && e.Seq > after)
            .OrderBy(e => e.Seq)
            .Take(MaxCatchUp + 1)
            .ToListAsync(ct);
        // More than 500 missed, or the first missed event is gone (purged): reload the snapshot instead.
        if (events.Count > MaxCatchUp || (events.Count > 0 && events[0].Seq != after + 1) || (events.Count == 0 && after < latest))
        {
            throw Problem.Of(ErrorCodes.QueueCatchupGapTooLarge, meta: new Dictionary<string, object?> { ["latestSeq"] = latest });
        }

        return (events, latest);
    }

    private static async Task SendOutAsync(PickupRequest p, ICurrentActor actor, PickupViews views, PickupEngine engine, CancellationToken ct)
    {
        var staff = PickupActor.Staff(actor);
        await engine.TransitionAsync(p, PickupRequestState.SentOut, staff, null, ct,
            before: (x, now) => x.MarkSentOut(now, staff.RefType!, staff.Id, staff.Name ?? "Staff"));
        var school = await views.TenantNameAsync(p.TenantId, ct);
        await engine.NotifyGuardiansAsync(p, NotificationType.PickupStatus,
            new NotificationText(NotifyText.PickupOnTheWay, new Dictionary<string, string> { ["child"] = p.FirstName, ["school"] = school }), ct);
    }

    private static async Task RequireSentOutStepAsync(Guid tenantId, PickupViews views, IEntitlements entitlements, CancellationToken ct)
    {
        var s = await views.SettingsAsync(tenantId, ct);
        if (!s.SentOutStepEnabled || !await entitlements.HasFeatureAsync(tenantId, FeatureKey.DismissalSentOutStep, ct))
        {
            throw Problem.Of(ErrorCodes.SentOutStepDisabled);
        }
    }

    private static async Task<QueueItemDto> ItemAsync(PickupRequest p, PickupViews views, CancellationToken ct) =>
        views.QueueItem(p, await views.SettingsAsync(p.TenantId, ct), await views.PositionsAsync(p.TenantId, p.QueueDate, ct));

    internal static async Task<DateOnly> TodayAsync(ITenantDirectory tenants, Guid tenantId, IClock clock, CancellationToken ct) =>
        TenantTime.Today((await tenants.FindAsync(tenantId, ct))?.Timezone, clock.UtcNow);

    private static bool Contains(string? value, string needle) => value is not null && value.Contains(needle, StringComparison.OrdinalIgnoreCase);
}
