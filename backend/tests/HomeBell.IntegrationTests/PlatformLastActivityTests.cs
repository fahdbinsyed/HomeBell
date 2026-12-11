using System.Text.Json;
using System.Text.Json.Nodes;
using HomeBell.IntegrationTests.Infrastructure;
using Npgsql;

namespace HomeBell.IntegrationTests;

/// <summary>
/// The owner panel's "last activity" is the school's latest pickup request, and it drives the
/// <c>no_recent_activity</c> flag (school older than 14 days, no pickup request in 14 days).
/// </summary>
public sealed class PlatformLastActivityTests(ApiFactory factory)
{
    private const string Tenants = "/v1/platform/tenants";
    private const string Tenant = "/v1/platform/tenants/{tenantId}";

    private static readonly TimeSpan Ms = TimeSpan.FromMilliseconds(1);

    private static string T(Guid id) => Tenant.Replace("{tenantId}", id.ToString(), StringComparison.Ordinal);

    private async Task<object?> OwnerSqlAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(factory.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    /// <summary>A school open for pickup all day, with one child whose guardian requests a pickup.</summary>
    private async Task<TestSchool> SchoolWithPickupAsync()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using (var http = factory.CreateClient())
        {
            http.DefaultRequestHeaders.Authorization = new("Bearer", school.Admin.BearerToken);
            var s = JsonNode.Parse(await (await http.GetAsync(school.P("/settings"))).Content.ReadAsStringAsync())!;
            s["dismissal"]!["windows"] = new JsonArray(Enumerable.Range(1, 7).Select(d => (JsonNode)new JsonObject { ["dayOfWeek"] = d, ["opensAt"] = "00:00", ["closesAt"] = "23:59" }).ToArray());
            s["dismissal"]!["timeouts"]!["endOfDayTime"] = "23:59";
            Assert.Equal(200, (await school.Admin.SendAsync(HttpMethod.Put, "/v1/t/{tenantId}/settings", school.P("/settings"), s, null)).Status);
        }

        var phone = TestData.NewPhone();
        var classId = await SchoolTestData.ClassAsync(school);
        var student = await SchoolTestData.StudentAsync(school, classId, "Amira", phone);
        var (guardian, verify) = await TestData.GuardianSignInAsync(factory, phone);
        using var _ = guardian;
        Assert.Equal("authenticated", verify["outcome"].GetString());
        var created = await guardian.PostAsync("/v1/me/pickup-requests",
            new { tenantId = school.TenantId, studentIds = new[] { student.GetProperty("id").GetGuid() } }, headers: PlatformTestData.Idem());
        Assert.Equal(201, created.Status);
        return school;
    }

    private static bool Flagged(ApiResponse tenant) =>
        tenant["flags"].EnumerateArray().Any(f => f.GetString() == "no_recent_activity");

    private static DateTimeOffset? LastActivity(ApiResponse tenant) =>
        tenant["lastActivityAt"].ValueKind == JsonValueKind.Null ? null : tenant["lastActivityAt"].GetDateTimeOffset();

    [Fact]
    public async Task Last_activity_is_the_latest_pickup_request_and_drives_the_flag()
    {
        var (platform, _) = await PlatformTestData.SuperAdminAsync(factory);
        using var __ = platform;

        // Two schools old enough for the 14-day rule: one with a pickup today, one with none.
        var withPickup = await SchoolWithPickupIdAsync();
        var quiet = (await SchoolTestData.NewSchoolAsync(factory));
        quiet.Admin.Dispose();
        await OwnerSqlAsync($"UPDATE platform.tenant SET created_at = created_at - interval '30 days' WHERE id IN ('{withPickup}', '{quiet.TenantId}')");

        var requestedAt = (DateTime)(await OwnerSqlAsync($"SELECT max(requested_at) FROM dismissal.pickup_request WHERE tenant_id = '{withPickup}'"))!;

        var busy = await platform.GetAsync(Tenant, T(withPickup));
        Assert.Equal(200, busy.Status);
        Assert.Equal(new DateTimeOffset(requestedAt, TimeSpan.Zero), LastActivity(busy)!.Value, Ms); // the API sends milliseconds
        Assert.False(Flagged(busy));

        var idle = await platform.GetAsync(Tenant, T(quiet.TenantId));
        Assert.Null(LastActivity(idle));
        Assert.True(Flagged(idle));

        // The list agrees with the detail, and the flag filter finds the quiet school only.
        var flagged = await platform.GetAsync(Tenants, $"{Tenants}?flag=no_recent_activity&limit=100");
        var flaggedIds = flagged["items"].EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(quiet.TenantId, flaggedIds);
        Assert.DoesNotContain(withPickup, flaggedIds);

        // A pickup older than 14 days no longer counts as recent.
        await OwnerSqlAsync($"UPDATE dismissal.pickup_request SET requested_at = requested_at - interval '20 days' WHERE tenant_id = '{withPickup}'");
        var stale = await platform.GetAsync(Tenant, T(withPickup));
        Assert.Equal(new DateTimeOffset(requestedAt, TimeSpan.Zero).AddDays(-20), LastActivity(stale)!.Value, Ms);
        Assert.True(Flagged(stale));
    }

    [Fact]
    public async Task One_schools_pickups_do_not_show_on_another_school()
    {
        var withPickup = await SchoolWithPickupIdAsync();
        var other = await SchoolTestData.NewSchoolAsync(factory);
        other.Admin.Dispose();
        var (platform, _) = await PlatformTestData.SuperAdminAsync(factory);
        using var _ = platform;

        Assert.NotNull(LastActivity(await platform.GetAsync(Tenant, T(withPickup))));
        Assert.Null(LastActivity(await platform.GetAsync(Tenant, T(other.TenantId))));
    }

    [Fact]
    public async Task Sorting_by_last_activity_puts_recent_schools_first_and_schools_without_pickups_last()
    {
        await SchoolWithPickupIdAsync();
        var (platform, _) = await PlatformTestData.SuperAdminAsync(factory);
        using var _ = platform;

        var page = await platform.GetAsync(Tenants, $"{Tenants}?sort=lastActivityAt&direction=desc&limit=100");
        Assert.Equal(200, page.Status);
        var values = page["items"].EnumerateArray()
            .Select(i => i.GetProperty("lastActivityAt"))
            .Select(v => v.ValueKind == JsonValueKind.Null ? (DateTimeOffset?)null : v.GetDateTimeOffset())
            .ToList();
        Assert.NotNull(values[0]);
        for (var i = 1; i < values.Count; i++)
        {
            Assert.True(values[i] is null || (values[i - 1] is { } prev && prev >= values[i]!.Value),
                $"Item {i} is out of order: {values[i - 1]} then {values[i]}");
        }
    }

    private async Task<Guid> SchoolWithPickupIdAsync()
    {
        var school = await SchoolWithPickupAsync();
        school.Admin.Dispose();
        return school.TenantId;
    }
}
