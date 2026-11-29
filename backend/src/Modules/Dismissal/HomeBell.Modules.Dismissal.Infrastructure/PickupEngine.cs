using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.Modules.Dismissal.Domain;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Notifications.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HomeBell.Modules.Dismissal.Infrastructure;

/// <summary>Who changed a pickup: PickupActorType plus the ActorRef shown in history.</summary>
internal sealed record PickupActor(string Kind, string? RefType, Guid? Id, string? Name)
{
    public static PickupActor System { get; } = new(PickupActorType.System, AuditActorType.System, null, "System");

    public static PickupActor Guardian(ICurrentActor actor) => new(PickupActorType.Guardian, AuditActorType.User, actor.Id, actor.DisplayName);

    public static PickupActor Staff(ICurrentActor actor) =>
        new(PickupActorType.Staff, actor.Type == ActorType.Support ? AuditActorType.Support : AuditActorType.User, actor.Id, actor.DisplayName);
}

/// <summary>
/// The only way a pickup changes state (same role as packages/mocks/src/dismissal.ts). In one transaction it
/// writes the state, the history row, the next queue seq, the durable queue event, audit and in-app
/// notifications; realtime messages are buffered and sent after commit (<see cref="RealtimeOutbox"/>).
/// </summary>
internal sealed class PickupEngine(
    DismissalDbContext db,
    PickupViews views,
    RealtimeOutbox outbox,
    IAuditWriter audit,
    INotifier notifier,
    IGuardianLinks links,
    IClock clock)
{
    private static readonly Dictionary<string, string> AuditByState = new()
    {
        [PickupRequestState.Requested] = AuditAction.PickupRequested,
        [PickupRequestState.SentOut] = AuditAction.PickupSentOut,
        [PickupRequestState.Acknowledged] = AuditAction.PickupAcknowledged,
        [PickupRequestState.Cancelled] = AuditAction.PickupCancelled,
        [PickupRequestState.Exception] = AuditAction.PickupException,
        [PickupRequestState.Resolved] = AuditAction.PickupResolved,
    };

    public async Task CreateAsync(PickupRequest p, PickupActor actor, CancellationToken ct)
    {
        db.Pickups.Add(p);
        db.History.Add(History(p, null, PickupRequestState.Requested, actor, null, p.RequestedAt));
        audit.Write(new AuditEntry(AuditAction.PickupRequested, AuditOutcome.Success, "pickup_request", p.Id.ToString(),
            Data: new Dictionary<string, object?> { ["studentId"] = p.StudentId }, TenantId: p.TenantId));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_pickup_one_open" })
        {
            // Lost a race with another request for the same child (double tap, two devices).
            throw Problem.Of(ErrorCodes.DuplicateActiveRequest, "An open request already exists for today.");
        }

        await PublishAsync(p, QueueEventType.QueueRequestCreated, wasDisplayed: false, ct);
    }

    /// <param name="before">Runs before the state changes (e.g. to record sent-out or acknowledgment details).</param>
    public async Task TransitionAsync(PickupRequest p, string to, PickupActor actor, string? reason, CancellationToken ct, Action<PickupRequest, DateTimeOffset>? before = null, string? reasonCode = null)
    {
        var wasDisplayed = p.IsDisplayed;
        var now = clock.UtcNow;
        before?.Invoke(p, now);
        var from = p.MoveTo(to, now);
        db.History.Add(History(p, from, to, actor, reason, now));
        audit.Write(new AuditEntry(AuditByState[to], AuditOutcome.Success, "pickup_request", p.Id.ToString(), ReasonCode: reasonCode,
            Data: new Dictionary<string, object?> { ["from"] = from, ["to"] = to, ["reason"] = reason }, TenantId: p.TenantId));
        await db.SaveChangesAsync(ct);
        await PublishAsync(p, QueueEventType.QueueRequestUpdated, wasDisplayed, ct);
    }

    /// <summary>In-app notification to every guardian linked to the child who can still use the app.</summary>
    public async Task NotifyGuardiansAsync(PickupRequest p, string type, string title, string body, CancellationToken ct)
    {
        foreach (var userId in await AudienceAsync(p, ct))
        {
            await notifier.NotifyAsync(userId, p.TenantId, type, title, body, new Dictionary<string, string> { ["pickupRequestId"] = p.Id.ToString() }, ct);
        }
    }

    /// <summary>Emits a queue event for a flag change that is not a state change (reminder sent).</summary>
    public Task TouchAsync(PickupRequest p, CancellationToken ct) => PublishAsync(p, QueueEventType.QueueRequestUpdated, p.IsDisplayed, ct);

    private async Task<IReadOnlyList<Guid>> AudienceAsync(PickupRequest p, CancellationToken ct)
    {
        var linked = await links.LinkedGuardiansAsync(p.TenantId, p.StudentId, ct);
        return linked
            .Where(g => g.State is not (GuardianState.Deactivated or GuardianState.Revoked or GuardianState.PendingActivation))
            .Select(g => g.UserId)
            .Append(p.GuardianUserId)
            .Distinct()
            .ToList();
    }

    private async Task PublishAsync(PickupRequest p, string type, bool wasDisplayed, CancellationToken ct)
    {
        var now = clock.UtcNow;
        p.Seq = await db.NextSeqAsync(p.TenantId, p.QueueDate, ct);
        var settings = await views.SettingsAsync(p.TenantId, ct);
        await db.SaveChangesAsync(ct); // seq on the row before positions are read
        var positions = await views.PositionsAsync(p.TenantId, p.QueueDate, ct);
        var item = views.QueueItem(p, settings, positions);
        var displayItem = p.IsDisplayed ? PickupViews.DisplayItem(p, settings) : null;
        var ev = new QueueEvent(Guid.CreateVersion7(), p.TenantId, p.QueueDate, p.Seq, type, p.Id,
            JsonSerializer.Serialize(item, JsonDefaults.Options),
            displayItem is null ? null : JsonSerializer.Serialize(displayItem, JsonDefaults.Options), now);
        db.Events.Add(ev);
        await db.SaveChangesAsync(ct);

        outbox.ToQueue(p.TenantId, new EventEnvelope(ev.Id, type, p.TenantId, p.QueueDate, p.Seq, now, new { item }));
        if (displayItem is not null)
        {
            outbox.ToDisplays(p.TenantId, new EventEnvelope(Guid.CreateVersion7(), "display.item.upserted", p.TenantId, p.QueueDate, p.Seq, now, new { item = displayItem }));
        }
        else if (wasDisplayed)
        {
            outbox.ToDisplays(p.TenantId, new EventEnvelope(Guid.CreateVersion7(), "display.item.removed", p.TenantId, p.QueueDate, p.Seq, now, new { itemId = p.Id }));
        }

        var tenantName = await views.TenantNameAsync(p.TenantId, ct);
        foreach (var userId in await AudienceAsync(p, ct))
        {
            outbox.ToUser(userId, new EventEnvelope(Guid.CreateVersion7(), "guardian.request.status_changed", p.TenantId, null, null, now,
                new { request = views.GuardianView(p, tenantName, userId, positions) }));
        }
    }

    private static PickupStatusChange History(PickupRequest p, string? from, string to, PickupActor actor, string? reason, DateTimeOffset at) =>
        new(Guid.CreateVersion7(), p.TenantId, p.Id, from, to, actor.Kind, actor.RefType, actor.Id, actor.Name, reason, at);
}
