using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HomeBell.Modules.Notifications.Infrastructure;

/// <summary>"Notifications:Push" configuration.</summary>
public sealed class PushOptions
{
    /// <summary>Runs the push outbox worker in this process.</summary>
    public bool WorkerEnabled { get; set; } = true;

    public int SweepSeconds { get; set; } = 3;

    /// <summary>Notifications older than this are not pushed (a stale "your child is out" push is worse than none).</summary>
    public int MaxAgeMinutes { get; set; } = 30;

    public int BatchSize { get; set; } = 100;
}

/// <summary>One push to one app install. <see cref="Data"/> carries the deep-link context of the notification.</summary>
public sealed record PushMessage(Guid NotificationId, string Provider, string Token, string Type, string Title, string Body, IReadOnlyDictionary<string, string> Data);

/// <summary>Result of a push send. <see cref="TokenInvalid"/> = the provider says the token is gone (unregistered app).</summary>
public sealed record PushResult(bool Delivered, bool TokenInvalid = false);

/// <summary>
/// Push delivery provider. The logging sender is the default until provider credentials exist. The guardian
/// app registers raw device tokens: <c>fcm</c> on Android and <c>apns</c> on iOS, so real delivery needs an
/// FCM sender and an APNs sender behind this interface (UAT phase 3).
/// </summary>
public interface IPushSender
{
    Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken);
}

/// <summary>Logs instead of sending. Logs ids and type only: titles and bodies can carry student names.</summary>
internal sealed class LoggingPushSender(ILogger<LoggingPushSender> logger) : IPushSender
{
    public Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
    {
        logger.LogInformation("Push (not sent: no provider configured) {Provider} notification {NotificationId} type {Type}", message.Provider, message.NotificationId, message.Type);
        return Task.FromResult(new PushResult(true));
    }
}

public interface IPushDispatcher
{
    /// <summary>Sends pending notifications; returns how many notifications were processed.</summary>
    Task<int> DispatchPendingAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Push outbox: in-app notifications are the outbox rows, so a push goes out only for a committed
/// notification (never for a rolled-back transaction). Rows are claimed before sending, so delivery is at most once:
/// a crash mid-batch loses those pushes, never duplicates them (the in-app notification remains the record).
/// </summary>
internal sealed class PushDispatcher(NotificationsDbContext db, IPushSender sender, PushOptions options, IClock clock, ILogger<PushDispatcher> logger) : IPushDispatcher
{
    public async Task<int> DispatchPendingAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var oldest = now.AddMinutes(-Math.Max(1, options.MaxAgeMinutes));
        // Stale rows are closed without sending, so the outbox scan stays small.
        await db.Notifications.Where(n => n.PushedAt == null && n.CreatedAt < oldest).ExecuteUpdateAsync(u => u.SetProperty(n => n.PushedAt, now), cancellationToken);
        var batch = Math.Clamp(options.BatchSize, 1, 1000);
        // Claim before sending (SKIP LOCKED): several API instances never push the same notification twice.
        var claimed = await db.Database.SqlQuery<Guid>($"""
            UPDATE notifications.notification SET pushed_at = {now}
            WHERE id IN (SELECT id FROM notifications.notification WHERE pushed_at IS NULL AND created_at >= {oldest}
                         ORDER BY created_at LIMIT {batch} FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
        var pending = claimed.Count == 0 ? [] : await db.Notifications.AsNoTracking().Where(n => claimed.Contains(n.Id)).OrderBy(n => n.CreatedAt).ToListAsync(cancellationToken);
        if (pending.Count == 0)
        {
            return 0;
        }

        var users = pending.Select(n => n.UserId).Distinct().ToList();
        var tokens = (await db.PushTokens.AsNoTracking().Where(t => users.Contains(t.UserId)).ToListAsync(cancellationToken)).ToLookup(t => t.UserId);
        var dead = new List<Guid>();
        foreach (var n in pending)
        {
            var data = Data(n.DataJson);
            data["notificationId"] = n.Id.ToString();
            data["type"] = n.Type;
            foreach (var token in tokens[n.UserId])
            {
                try
                {
                    var result = await sender.SendAsync(new PushMessage(n.Id, token.Provider, token.Token, n.Type, n.Title, n.Body, data), cancellationToken);
                    if (result.TokenInvalid)
                    {
                        dead.Add(token.Id);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Best effort: the in-app notification is the record; one failing install does not block the others.
                    logger.LogWarning(ex, "Push send failed for notification {NotificationId}", n.Id);
                }
            }
        }

        if (dead.Count > 0)
        {
            await db.PushTokens.Where(t => dead.Contains(t.Id)).ExecuteDeleteAsync(cancellationToken);
        }

        return pending.Count;
    }

    private static Dictionary<string, string> Data(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

internal sealed class PushWorker(IServiceScopeFactory scopes, PushOptions options, ILogger<PushWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, options.SweepSeconds)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IPushDispatcher>().DispatchPendingAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Push dispatch failed");
            }
        }
    }
}
