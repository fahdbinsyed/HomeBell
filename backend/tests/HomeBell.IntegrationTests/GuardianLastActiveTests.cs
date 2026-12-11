using System.Text.Json;
using System.Text.Json.Nodes;
using HomeBell.IntegrationTests.Infrastructure;

namespace HomeBell.IntegrationTests;

/// <summary>
/// A guardian's "last active" at a school (guardian panel and Reports → Guardian activity) is the later of their last
/// school-code sign-in there and their last pickup request there.
/// </summary>
public sealed class GuardianLastActiveTests(ApiFactory factory)
{
    private const string Guardian = "/v1/t/{tenantId}/guardians/{guardianId}";
    private const string Activity = "/v1/t/{tenantId}/reports/guardian-activity";

    /// <summary>A school open for pickup all day with one child; returns the child and its guardian row.</summary>
    private async Task<(TestSchool School, Guid StudentId, Guid GuardianId)> SchoolAsync(string phone)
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

        var student = (await SchoolTestData.StudentAsync(school, await SchoolTestData.ClassAsync(school), "Amira", phone)).GetProperty("id").GetGuid();
        var guardians = await school.Admin.GetAsync("/v1/t/{tenantId}/guardians", school.P($"/guardians?studentId={student}"));
        return (school, student, guardians["items"][0].GetProperty("id").GetGuid());
    }

    private static DateTimeOffset? Read(JsonElement e) =>
        e.ValueKind == JsonValueKind.Null ? null : e.GetDateTimeOffset();

    private static async Task<DateTimeOffset?> PanelAsync(TestSchool school, Guid guardianId) =>
        Read((await school.Admin.GetAsync(Guardian, school.P($"/guardians/{guardianId}")))["lastActiveAt"]);

    private static async Task<DateTimeOffset?> ReportAsync(TestSchool school, Guid guardianId)
    {
        var report = await school.Admin.GetAsync(Activity, school.P("/reports/guardian-activity"));
        Assert.Equal(200, report.Status);
        return Read(report["items"].EnumerateArray().Single(r => r.GetProperty("guardianId").GetGuid() == guardianId).GetProperty("lastActiveAt"));
    }

    [Fact]
    public async Task A_pickup_request_shows_as_last_active_at_that_school_only()
    {
        var phone = TestData.NewPhone();
        var (a, studentA, guardianA) = await SchoolAsync(phone);
        var (b, _, guardianB) = await SchoolAsync(phone); // the same parent at a second school
        using var __ = a.Admin;
        using var ___ = b.Admin;

        var (guardian, verify) = await TestData.GuardianSignInAsync(factory, phone);
        using var _ = guardian;
        Assert.Equal("authenticated", verify["outcome"].GetString());

        // An SMS sign-in belongs to the person, not one school, so it does not count.
        Assert.Null(await PanelAsync(a, guardianA));

        var before = DateTimeOffset.UtcNow.AddSeconds(-5);
        var created = await guardian.PostAsync("/v1/me/pickup-requests", new { tenantId = a.TenantId, studentIds = new[] { studentA } }, headers: PlatformTestData.Idem());
        Assert.Equal(201, created.Status);
        var requestedAt = created["created"][0].GetProperty("requestedAt").GetDateTimeOffset();
        Assert.True(requestedAt > before);

        Assert.Equal(requestedAt, await PanelAsync(a, guardianA));
        Assert.Equal(requestedAt, await ReportAsync(a, guardianA));

        // Nothing leaks to the same person's guardian row at the other school.
        Assert.Null(await PanelAsync(b, guardianB));
        Assert.Null(await ReportAsync(b, guardianB));
    }
}

/// <summary>Signing in with a school's code counts as activity at that school.</summary>
public sealed class GuardianLastActiveSchoolCodeTests(SchoolCodeApiFactory factory) : IClassFixture<SchoolCodeApiFactory>
{
    [Fact]
    public async Task A_school_code_sign_in_shows_as_last_active()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var _ = school.Admin;
        var phone = TestData.NewPhone();
        var student = (await SchoolTestData.StudentAsync(school, await SchoolTestData.ClassAsync(school), "Amira", phone)).GetProperty("id").GetGuid();
        var guardianId = (await school.Admin.GetAsync("/v1/t/{tenantId}/guardians", school.P($"/guardians?studentId={student}")))["items"][0].GetProperty("id").GetGuid();
        var panel = school.P($"/guardians/{guardianId}");
        Assert.Equal(JsonValueKind.Null, (await school.Admin.GetAsync("/v1/t/{tenantId}/guardians/{guardianId}", panel))["lastActiveAt"].ValueKind);

        var code = await school.Admin.PostAsync("/v1/t/{tenantId}/guardians/{guardianId}/sign-in-codes", new { kind = "link" }, school.P($"/guardians/{guardianId}/sign-in-codes"));
        Assert.Equal(201, code.Status);
        using var phoneApi = factory.Api();
        phoneApi.DeviceId = Guid.NewGuid();
        var before = factory.Clock.UtcNow.AddSeconds(-1);
        var redeemed = await phoneApi.PostAsync("/v1/auth/sign-in-codes/redeem",
            new { proof = "code", secret = code["code"].GetString(), phone, device = TestData.Device() });
        Assert.Equal(200, redeemed.Status);
        Assert.Equal("authenticated", redeemed["outcome"].GetString());

        var lastActive = (await school.Admin.GetAsync("/v1/t/{tenantId}/guardians/{guardianId}", panel))["lastActiveAt"].GetDateTimeOffset();
        Assert.True(lastActive >= before && lastActive <= factory.Clock.UtcNow.AddSeconds(1), $"lastActiveAt {lastActive} not near now");
    }
}
