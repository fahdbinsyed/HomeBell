using HomeBell.BuildingBlocks.Application;
using HomeBell.Modules.Identity.Application;

namespace HomeBell.IntegrationTests;

/// <summary>Pure rules: OTP policy and log masking (no database).</summary>
public sealed class OtpPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly OtpOptions Options = new() { AllowedCountryCodes = ["+1", "+971"] };

    private static OtpSendStats Stats(int sentMinutesAgo = -1, int count = 0, int dead = 0, int ip = 0, int device = 0, int global = 0) =>
        new(Enumerable.Range(0, count).Select(i => Now.AddMinutes(-(sentMinutesAgo + i))).ToList(),
            Enumerable.Range(0, dead).Select(i => Now.AddMinutes(-(1 + i))).ToList(), ip, device, global);

    private static string CodeOf(Action a) => Assert.Throws<ApiProblemException>(a).Code;

    [Fact]
    public void First_send_leaves_two_in_the_window() => Assert.Equal(2, OtpPolicy.CheckSend(Options, "+15551234567", Stats(), Now));

    [Fact]
    public void Fourth_send_in_fifteen_minutes_is_refused() =>
        Assert.Equal("OTP_SEND_LIMIT_REACHED", CodeOf(() => OtpPolicy.CheckSend(Options, "+15551234567", Stats(sentMinutesAgo: 1, count: 3), Now)));

    [Fact]
    public void Sixth_send_in_a_day_is_refused() =>
        Assert.Equal("OTP_SEND_LIMIT_REACHED", CodeOf(() => OtpPolicy.CheckSend(Options, "+15551234567", Stats(sentMinutesAgo: 60, count: 5), Now)));

    [Fact]
    public void Three_recent_dead_challenges_lock() =>
        Assert.Equal("OTP_LOCKED", CodeOf(() => OtpPolicy.CheckSend(Options, "+15551234567", Stats(dead: 3), Now)));

    [Fact]
    public void Ip_device_and_budget_limits()
    {
        Assert.Equal("RATE_LIMITED", CodeOf(() => OtpPolicy.CheckSend(Options, "+15551234567", Stats(ip: 10), Now)));
        Assert.Equal("RATE_LIMITED", CodeOf(() => OtpPolicy.CheckSend(Options, "+15551234567", Stats(device: 5), Now)));
        Assert.Equal("OTP_TEMPORARILY_UNAVAILABLE", CodeOf(() => OtpPolicy.CheckSend(Options, "+15551234567", Stats(global: 10_000), Now)));
    }

    [Fact]
    public void Country_allowlist() =>
        Assert.Equal("PHONE_NOT_SUPPORTED", CodeOf(() => OtpPolicy.CheckSend(Options, "+447700900000", Stats(), Now)));
}

public sealed class LogMaskingTests
{
    [Theory]
    [InlineData("phone=+15550100001", "phone=+1•••••0001")]
    [InlineData("call +971501234567 now", "call +971•••••4567 now")]
    [InlineData("code=123456", "code=[REDACTED]")]
    [InlineData("your code is 482913", "your code is ••••••")]
    [InlineData("password: hunter2-long", "password: [REDACTED]")]
    [InlineData("Login failed for owner@homebell.test", "Login failed for o•••@homebell.test")]
    [InlineData("Authorization: Bearer abc.def.ghi", "Authorization: Bearer [REDACTED]")]
    public void Scrub_masks_sensitive_values(string input, string expected) => Assert.Equal(expected, SensitiveData.Scrub(input));

    [Fact]
    public void Record_ids_stay_readable() =>
        Assert.Equal("guardian 0193a1b2-7c4d-7e8f-9a0b-1c2d3e4f5a6b blocked", SensitiveData.Scrub("guardian 0193a1b2-7c4d-7e8f-9a0b-1c2d3e4f5a6b blocked"));

    [Fact]
    public void Unknown_sensitive_data_is_never_written_in_clear() =>
        Assert.Equal("[MASKED:11 chars]", SensitiveData.Mask("secret note"));
}

/// <summary>Plan 15 (ADR-0022): which language a person gets, and server-written text.</summary>
public sealed class LanguageRuleTests
{
    [Fact]
    public void Picks_the_persons_choice_when_offered_else_the_school_default_else_English()
    {
        Assert.Equal("ar", HomeBell.BuildingBlocks.Domain.Localization.Languages.Pick("ar", ["en", "ar"], "en"));
        Assert.Equal("en", HomeBell.BuildingBlocks.Domain.Localization.Languages.Pick("ta", ["en", "ar"], "en"));
        Assert.Equal("ar", HomeBell.BuildingBlocks.Domain.Localization.Languages.Pick(null, ["en", "ar"], "ar"));
        Assert.Equal("ta", HomeBell.BuildingBlocks.Domain.Localization.Languages.Pick("ta", null, null));
        Assert.Equal("en", HomeBell.BuildingBlocks.Domain.Localization.Languages.Pick("xx", null, "xx"));
        Assert.True(HomeBell.BuildingBlocks.Domain.Localization.Languages.IsAllowed("en", allowDrafts: false));
        Assert.False(HomeBell.BuildingBlocks.Domain.Localization.Languages.IsAllowed("ar", allowDrafts: false));
        Assert.True(HomeBell.BuildingBlocks.Domain.Localization.Languages.IsAllowed("ar", allowDrafts: true));
    }

    [Fact]
    public void Writes_text_with_values_and_isolates_them_in_right_to_left_text()
    {
        var values = new Dictionary<string, string> { ["school"] = "Greenfield", ["device"] = "Pixel 8" };
        var en = HomeBell.BuildingBlocks.Domain.Localization.Languages.Notification("en", "codeUsed", values);
        Assert.Equal("A code from Greenfield was used on Pixel 8. If this was not you, contact the school.", en.Body);
        var ar = HomeBell.BuildingBlocks.Domain.Localization.Languages.Notification("ar", "codeUsed", values);
        Assert.Contains("⁨Pixel 8⁩", ar.Body, StringComparison.Ordinal);
        Assert.Equal(en, HomeBell.BuildingBlocks.Domain.Localization.Languages.Notification("xx", "codeUsed", values));
        Assert.Throws<ArgumentException>(() => HomeBell.BuildingBlocks.Domain.Localization.Languages.Notification("en", "nope", null));
    }
}

/// <summary>SMTP client settings for real relays (STARTTLS and login) and for Mailpit (neither).</summary>
public sealed class SmtpClientTests
{
    [Fact]
    public void Mailpit_defaults_use_no_tls_and_no_login()
    {
        using var client = new HomeBell.Modules.Identity.Infrastructure.SmtpOptions().CreateClient();
        Assert.False(client.EnableSsl);
        Assert.Null(client.Credentials);
    }

    [Fact]
    public void A_relay_with_a_username_gets_starttls_and_the_login()
    {
        var options = new HomeBell.Modules.Identity.Infrastructure.SmtpOptions
        {
            Host = "smtp.example.test",
            Port = 587,
            EnableSsl = true,
            Username = "relay-user",
            Password = "not-a-real-secret",
        };
        using var client = options.CreateClient();
        Assert.True(client.EnableSsl);
        Assert.Equal(587, client.Port);
        var login = Assert.IsType<System.Net.NetworkCredential>(client.Credentials);
        Assert.Equal("relay-user", login.UserName);
    }
}
