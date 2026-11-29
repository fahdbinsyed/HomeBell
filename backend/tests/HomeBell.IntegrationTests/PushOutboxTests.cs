using HomeBell.IntegrationTests.Infrastructure;
using HomeBell.Modules.Notifications.Contracts;
using HomeBell.Modules.Notifications.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HomeBell.IntegrationTests;

/// <summary>Phase 7: push delivery through the notification outbox (logging sender until FCM is configured).</summary>
public sealed class PushOutboxTests(ApiFactory factory)
{
    private async Task<object?> ScalarAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(factory.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    [Fact]
    public async Task Committed_notifications_are_pushed_once_and_stale_ones_are_closed()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var admin = school.Admin;
        var phone = TestData.NewPhone();
        await SchoolTestData.StudentAsync(school, await SchoolTestData.ClassAsync(school), "Amira", phone);
        var (guardian, verify) = await TestData.GuardianSignInAsync(factory, phone);
        using var _ = guardian;
        var userId = verify["me"].GetProperty("userId").GetGuid();
        Assert.Equal(204, (await guardian.PostAsync("/v1/me/push-tokens", new { provider = "fcm", token = $"fcm-{Guid.NewGuid():N}" })).Status);

        Guid fresh, stale;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var notifier = scope.ServiceProvider.GetRequiredService<INotifier>();
            fresh = await notifier.NotifyAsync(userId, school.TenantId, "pickup_status", "Amira is on her way out", "Dismissed at the gate.", new Dictionary<string, string> { ["requestId"] = Guid.NewGuid().ToString() }, default);
            stale = await notifier.NotifyAsync(userId, school.TenantId, "pickup_status", "Old", "Old.", null, default);
        }

        await ScalarAsync($"UPDATE notifications.notification SET created_at = now() - interval '2 hours', pushed_at = NULL WHERE id = '{stale}'");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            // The background worker may have picked the fresh row already; either way it ends pushed exactly once.
            await scope.ServiceProvider.GetRequiredService<IPushDispatcher>().DispatchPendingAsync(default);
        }

        var pushedAt = await ScalarAsync($"SELECT pushed_at FROM notifications.notification WHERE id = '{fresh}'");
        Assert.IsType<DateTime>(pushedAt);
        Assert.IsType<DateTime>(await ScalarAsync($"SELECT pushed_at FROM notifications.notification WHERE id = '{stale}'"));

        // A second pass does not touch already pushed rows.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IPushDispatcher>().DispatchPendingAsync(default);
        }

        Assert.Equal(pushedAt, await ScalarAsync($"SELECT pushed_at FROM notifications.notification WHERE id = '{fresh}'"));
    }
}
