using HomeBell.IntegrationTests.Infrastructure;

namespace HomeBell.IntegrationTests;

/// <summary>Phase 7: OTP sends counted per school (platform usage and the school usage report).</summary>
public sealed class OtpUsageTests(ApiFactory factory)
{
    private static async Task<int> PlatformSentTodayAsync(ApiClient platform, Guid tenantId) =>
        (await platform.GetAsync("/v1/platform/tenants/{tenantId}/usage", $"/v1/platform/tenants/{tenantId}/usage"))["otp"].GetProperty("sentToday").GetInt32();

    [Fact]
    public async Task Sends_count_only_in_the_school_of_the_guardian()
    {
        var a = await SchoolTestData.NewSchoolAsync(factory);
        var b = await SchoolTestData.NewSchoolAsync(factory);
        using var adminA = a.Admin;
        using var adminB = b.Admin;
        var phone = TestData.NewPhone();
        await TestData.PendingGuardianAsync(factory, a.TenantId, phone, "Otp Parent");

        var (guardian, _) = await TestData.GuardianSignInAsync(factory, phone);
        using var g = guardian;

        // A number no school knows: counted globally only.
        using var anon = factory.Api();
        anon.DeviceId = Guid.NewGuid();
        Assert.Equal(202, (await anon.PostAsync("/v1/auth/otp/send", new { phone = TestData.NewPhone(), purpose = "login" })).Status);

        var (platform, _) = await PlatformTestData.SuperAdminAsync(factory);
        using var p = platform;
        Assert.Equal(1, await PlatformSentTodayAsync(platform, a.TenantId));
        Assert.Equal(0, await PlatformSentTodayAsync(platform, b.TenantId));

        // School report: today's row (school-local day) has the one send.
        var reportA = await adminA.GetAsync("/v1/t/{tenantId}/reports/usage", a.P("/reports/usage"));
        Assert.Equal(200, reportA.Status);
        Assert.Equal(1, reportA["days"].EnumerateArray().Last().GetProperty("otpSent").GetInt32());
        Assert.Equal(1, reportA["days"].EnumerateArray().Sum(d => d.GetProperty("otpSent").GetInt32()));
        var reportB = await adminB.GetAsync("/v1/t/{tenantId}/reports/usage", b.P("/reports/usage"));
        Assert.Equal(0, reportB["days"].EnumerateArray().Sum(d => d.GetProperty("otpSent").GetInt32()));
    }
}
