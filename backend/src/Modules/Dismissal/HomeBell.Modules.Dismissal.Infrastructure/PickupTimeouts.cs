using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Domain.Localization;
using HomeBell.Modules.Dismissal.Domain;
using HomeBell.Modules.Notifications.Contracts;
using HomeBell.Modules.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HomeBell.Modules.Dismissal.Infrastructure;

/// <summary>
/// Pickup timeouts (07-audit-outbox-workers §4): sent_out reminder after <c>sentOutReminderMinutes</c>,
/// sent_out → exception after <c>sentOutExceptionMinutes</c>, and open requests → exception at the tenant's
/// end-of-day time (or once their queue day has passed). Each request is claimed with
/// <c>FOR UPDATE SKIP LOCKED</c> inside its own transaction, so several API instances can sweep at once.
/// </summary>
internal sealed class PickupTimeoutSweeper(
    DismissalDbContext db,
    ITenantContext tenant,
    ITenantDirectory tenants,
    PickupViews views,
    PickupEngine engine,
    RealtimeOutbox outbox,
    IUnitOfWork uow,
    IClock clock) : IPickupTimeoutSweep
{
    private enum Action
    {
        None,
        Remind,
        TimeOut,
        EndOfDay,
    }

    /// <returns>Number of requests changed.</returns>
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        List<(Guid Id, Guid TenantId)> candidates;
        using (tenant.CrossTenant("pickup timeout sweep: open requests of every school"))
        {
            candidates = (await db.Pickups.AsNoTracking()
                    .Where(p => p.State == PickupRequestState.Requested || p.State == PickupRequestState.SentOut)
                    .OrderBy(p => p.RequestedAt)
                    .Select(p => new { p.Id, p.TenantId })
                    .Take(1000)
                    .ToListAsync(ct))
                .Select(x => (x.Id, x.TenantId)).ToList();
        }

        var changed = 0;
        foreach (var group in candidates.GroupBy(c => c.TenantId))
        {
            var info = await tenants.FindAsync(group.Key, ct);
            if (info is null)
            {
                continue;
            }

            using var _ = tenant.Scope(group.Key);
            var settings = await views.SettingsAsync(group.Key, ct);
            var (today, localTime, _) = TenantTime.Local(info.Timezone, now);
            foreach (var (id, _) in group)
            {
                var done = await uow.ExecuteAsync(async ct2 =>
                {
                    db.JoinUnitOfWork();
                    var p = (await db.Pickups
                            .FromSql($"SELECT t.*, t.xmin FROM dismissal.pickup_request t WHERE t.id = {id} FOR UPDATE SKIP LOCKED")
                            .IgnoreQueryFilters()
                            .ToListAsync(ct2))
                        .FirstOrDefault();
                    if (p is null)
                    {
                        return false; // another instance holds it
                    }

                    switch (Decide(p, settings, today, localTime, now))
                    {
                        case Action.Remind:
                            p.MarkReminderSent(now);
                            await engine.NotifyGuardiansAsync(p, NotificationType.PickupReminder, new NotificationText(NotifyText.PickupReminder), ct2);
                            await engine.TouchAsync(p, ct2);
                            return true;
                        case Action.TimeOut:
                            await engine.TransitionAsync(p, PickupRequestState.Exception, PickupActor.System,
                                $"No acknowledgment within {settings.SentOutExceptionMinutes} minutes", ct2, reasonCode: "sent_out_timeout");
                            return true;
                        case Action.EndOfDay:
                            await engine.TransitionAsync(p, PickupRequestState.Exception, PickupActor.System,
                                "Not confirmed by the end of the school day", ct2, reasonCode: "end_of_day");
                            return true;
                        default:
                            return false;
                    }
                }, ct);
                db.ChangeTracker.Clear();
                await outbox.FlushAsync(ct);
                changed += done ? 1 : 0;
            }
        }

        return changed;
    }

    private static Action Decide(PickupRequest p, Schools.Contracts.SchoolSettingsInfo s, DateOnly today, TimeOnly localTime, DateTimeOffset now)
    {
        if (!p.IsDisplayed)
        {
            return Action.None;
        }

        if (p.QueueDate < today || (p.QueueDate == today && localTime >= s.EndOfDayTime))
        {
            return Action.EndOfDay;
        }

        if (p.State == PickupRequestState.SentOut && p.SentOutAt is { } sent)
        {
            if (sent <= now.AddMinutes(-s.SentOutExceptionMinutes))
            {
                return Action.TimeOut;
            }

            if (p.ReminderSentAt is null && sent <= now.AddMinutes(-s.SentOutReminderMinutes))
            {
                return Action.Remind;
            }
        }

        return Action.None;
    }
}

/// <summary>One pass of the pickup timeout sweep (the background worker calls it; tests call it directly).</summary>
public interface IPickupTimeoutSweep
{
    Task<int> SweepAsync(CancellationToken ct);
}

/// <summary>Runs <see cref="PickupTimeoutSweeper"/> every <c>Dismissal:TimeoutSweepSeconds</c> (default 30 s).</summary>
internal sealed class PickupTimeoutWorker(IServiceScopeFactory scopes, DismissalOptions options, ILogger<PickupTimeoutWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, options.TimeoutSweepSeconds)));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var changed = await scope.ServiceProvider.GetRequiredService<IPickupTimeoutSweep>().SweepAsync(stoppingToken);
                if (changed > 0)
                {
                    logger.LogInformation("Pickup timeout sweep changed {Count} requests", changed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Pickup timeout sweep failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
