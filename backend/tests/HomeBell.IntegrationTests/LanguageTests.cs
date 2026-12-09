using System.Text.Json.Nodes;
using HomeBell.IntegrationTests.Infrastructure;

namespace HomeBell.IntegrationTests;

/// <summary>Plan 15 step 2 (ADR-0022): school languages, each person's language, notifications in that language.</summary>
public sealed class LanguageTests(ApiFactory factory)
{
    private const string Isolate = "⁨";
    private const string PopIsolate = "⁩";

    private async Task<JsonNode> SettingsAsync(TestSchool school)
    {
        using var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", school.Admin.BearerToken);
        return JsonNode.Parse(await (await http.GetAsync(school.P("/settings"))).Content.ReadAsStringAsync())!;
    }

    private static Task<ApiResponse> SaveAsync(TestSchool school, JsonNode settings) =>
        school.Admin.SendAsync(HttpMethod.Put, "/v1/t/{tenantId}/settings", school.P("/settings"), settings, null);

    [Fact]
    public async Task School_turns_languages_on_and_sets_the_default()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var _ = school.Admin;
        var s = await SettingsAsync(school);
        Assert.Equal(["en"], s["languages"]!.AsArray().Select(l => l!.GetValue<string>()));
        Assert.Equal("en", s["locale"]!.GetValue<string>());

        // Older clients send no `languages`: still saved, read back as [locale].
        s.AsObject().Remove("languages");
        var old = await SaveAsync(school, s);
        Assert.Equal(200, old.Status);
        Assert.Equal(["en"], old["languages"].EnumerateArray().Select(l => l.GetString()));

        s["languages"] = new JsonArray("en", "xx");
        Assert.Equal("VALIDATION_FAILED", (await SaveAsync(school, s)).Code);
        s["languages"] = new JsonArray("en", "en");
        Assert.Equal("VALIDATION_FAILED", (await SaveAsync(school, s)).Code);
        s["languages"] = new JsonArray("en");
        s["locale"] = "ar";
        var notEnabled = await SaveAsync(school, s);
        Assert.Equal("VALIDATION_FAILED", notEnabled.Code);
        Assert.Contains("locale", notEnabled.Raw, StringComparison.Ordinal);

        s["languages"] = new JsonArray("en", "ar");
        var saved = await SaveAsync(school, s);
        Assert.Equal(200, saved.Status);
        Assert.Equal(["en", "ar"], saved["languages"].EnumerateArray().Select(l => l.GetString()));

        // An older screen saves other settings without `languages`: the school's list is kept.
        var older = JsonNode.Parse(saved.Raw)!;
        older.AsObject().Remove("languages");
        older["dismissal"]!["timeouts"]!["sentOutReminderMinutes"] = 6;
        var kept = await SaveAsync(school, older);
        Assert.Equal(200, kept.Status);
        Assert.Equal(["en", "ar"], kept["languages"].EnumerateArray().Select(l => l.GetString()));

        var me = await school.Admin.GetAsync("/v1/auth/me");
        var membership = Assert.Single(me["memberships"].EnumerateArray(), m => m.GetProperty("tenantId").GetGuid() == school.TenantId);
        Assert.Equal(["en", "ar"], membership.GetProperty("languages").EnumerateArray().Select(l => l.GetString()));
        Assert.Equal("ar", membership.GetProperty("defaultLanguage").GetString());
    }

    [Fact]
    public async Task Staff_choose_their_language()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var _ = school.Admin;
        var me = await school.Admin.GetAsync("/v1/auth/me");
        Assert.Equal("en", me["locale"].GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, me["preferredLocale"].ValueKind);

        var ta = await school.Admin.SendAsync(HttpMethod.Patch, "/v1/auth/me/language", null, new { locale = "ta" }, null);
        Assert.Equal(200, ta.Status);
        Assert.Equal("ta", ta["locale"].GetString());
        Assert.Equal("ta", ta["preferredLocale"].GetString());
        Assert.Equal("ta", (await school.Admin.GetAsync("/v1/auth/me"))["preferredLocale"].GetString());

        Assert.Equal("VALIDATION_FAILED", (await school.Admin.SendAsync(HttpMethod.Patch, "/v1/auth/me/language", null, new { locale = "xx" }, null)).Code);
        Assert.Equal("VALIDATION_FAILED", (await school.Admin.SendAsync(HttpMethod.Patch, "/v1/auth/me/language", null, new { }, null)).Code);

        var phone = TestData.NewPhone();
        await TestData.PendingGuardianAsync(factory, TestData.Greenfield, phone, "Lang Guardian");
        var (guardian, _) = await TestData.GuardianSignInAsync(factory, phone);
        using var g = guardian;
        Assert.Equal(403, (await guardian.SendAsync(HttpMethod.Patch, "/v1/auth/me/language", null, new { locale = "en" }, null)).Status);
    }

    [Fact]
    public async Task Notifications_use_the_guardians_language_else_the_schools_default()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var _ = school.Admin;
        var s = await SettingsAsync(school);
        s["dismissal"]!["windows"] = new JsonArray(Enumerable.Range(1, 7).Select(d => (JsonNode)new JsonObject { ["dayOfWeek"] = d, ["opensAt"] = "00:00", ["closesAt"] = "23:59" }).ToArray());
        s["dismissal"]!["sentOutStepEnabled"] = true;
        s["dismissal"]!["timeouts"]!["endOfDayTime"] = "23:59";
        s["languages"] = new JsonArray("en", "ar");
        s["locale"] = "ar";
        Assert.Equal(200, (await SaveAsync(school, s)).Status);

        var phone = TestData.NewPhone();
        var classId = await SchoolTestData.ClassAsync(school);
        var student = await SchoolTestData.StudentAsync(school, classId, "Amira", phone);
        var studentId = student.GetProperty("id").GetGuid();
        var (guardian, _) = await TestData.GuardianSignInAsync(factory, phone);
        using var g = guardian;

        var profile = await guardian.GetAsync("/v1/me/profile");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, profile["preferredLocale"].ValueKind);
        var summary = Assert.Single(profile["guardianProfiles"].EnumerateArray());
        Assert.Equal("ar", summary.GetProperty("defaultLanguage").GetString());

        async Task<string> SendOutAndReadTitleAsync()
        {
            var created = await guardian.PostAsync("/v1/me/pickup-requests", new { tenantId = school.TenantId, studentIds = new[] { studentId } }, headers: PlatformTestData.Idem());
            Assert.Equal(201, created.Status);
            var id = created["created"][0].GetProperty("id").GetGuid();
            Assert.Equal(200, (await school.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/sent-out", null, school.P($"/pickup-requests/{id}/sent-out"), PlatformTestData.Idem())).Status);
            Assert.Equal(200, (await guardian.PostAsync("/v1/me/pickup-requests/{requestId}/acknowledge", null, $"/v1/me/pickup-requests/{id}/acknowledge", PlatformTestData.Idem())).Status);
            var notes = await guardian.GetAsync("/v1/me/notifications");
            return notes["items"][0].GetProperty("title").GetString()!;
        }

        // No choice yet: the school's default (Arabic), with the Latin name isolated so it reads right to left.
        Assert.Equal($"{Isolate}Amira{PopIsolate} في الطريق إليك", await SendOutAndReadTitleAsync());

        // Tamil is shipped but this school did not turn it on: still the school's default.
        Assert.Equal(200, (await guardian.SendAsync(HttpMethod.Patch, "/v1/me/profile", null, new { locale = "ta" }, null)).Status);
        Assert.Equal($"{Isolate}Amira{PopIsolate} في الطريق إليك", await SendOutAndReadTitleAsync());

        // The guardian's own choice, when the school offers it.
        var en = await guardian.SendAsync(HttpMethod.Patch, "/v1/me/profile", null, new { locale = "en" }, null);
        Assert.Equal("en", en["preferredLocale"].GetString());
        Assert.Equal("Amira is on the way", await SendOutAndReadTitleAsync());

        Assert.Equal("VALIDATION_FAILED", (await guardian.SendAsync(HttpMethod.Patch, "/v1/me/profile", null, new { locale = "xx" }, null)).Code);
    }
}
