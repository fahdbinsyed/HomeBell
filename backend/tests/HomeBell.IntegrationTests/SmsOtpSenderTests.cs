using HomeBell.BuildingBlocks.Application;
using HomeBell.Modules.Identity.Infrastructure;

namespace HomeBell.IntegrationTests;

/// <summary>Provider-neutral SMS sending: templates, retries of temporary failures, generic error to the caller.</summary>
public sealed class SmsOtpSenderTests
{
    private sealed class FakeGateway(params Func<SmsMessage, CancellationToken, Task<SmsResult>>[] steps) : ISmsGateway
    {
        public List<SmsMessage> Sent { get; } = [];

        public string Name => "fake";

        public async Task<SmsResult> SendAsync(SmsMessage message, CancellationToken cancellationToken)
        {
            Sent.Add(message);
            var step = steps[Math.Min(Sent.Count, steps.Length) - 1];
            return await step(message, cancellationToken);
        }
    }

    private static Task<SmsResult> Ok(SmsMessage m, CancellationToken ct) => Task.FromResult(new SmsResult("msg-1"));

    private static Task<SmsResult> Busy(SmsMessage m, CancellationToken ct) => throw new SmsTransientException("503 from provider");

    private static Task<SmsResult> Rejected(SmsMessage m, CancellationToken ct) => throw new InvalidOperationException("number not allowed");

    [Fact]
    public async Task Uses_the_purpose_template_sender_id_and_template_id()
    {
        var options = new SmsOptions { SenderId = "HOMEBELL" };
        // Config keys may differ in case from the purpose ("Login" vs "login").
        options.Templates["Login"] = new SmsTemplate { Text = "Your HomeBell code is {code}", TemplateId = "1207000000000000001" };
        var gateway = new FakeGateway(Ok);

        await new SmsOtpSender(gateway, options).SendAsync("+966500000001", "482913", "login", CancellationToken.None);
        await new SmsOtpSender(gateway, options).SendAsync("+966500000001", "Al Noor School", "welcome", CancellationToken.None);
        await new SmsOtpSender(gateway, options).SendAsync("+966500000001", "111222", "recovery", CancellationToken.None);

        Assert.Equal("Your HomeBell code is 482913", gateway.Sent[0].Text);
        Assert.Equal("1207000000000000001", gateway.Sent[0].TemplateId);
        Assert.Equal("HOMEBELL", gateway.Sent[0].SenderId);
        Assert.StartsWith("Al Noor School registered this number", gateway.Sent[1].Text);
        Assert.Contains("111222", gateway.Sent[2].Text); // no "recovery" template: the default one
    }

    [Fact]
    public async Task Retries_a_temporary_failure_once_then_succeeds()
    {
        var gateway = new FakeGateway(Busy, Ok);
        await new SmsOtpSender(gateway, new SmsOptions()).SendAsync("+919800000001", "123456", "login", CancellationToken.None);
        Assert.Equal(2, gateway.Sent.Count);
    }

    [Fact]
    public async Task Gives_up_after_max_attempts_with_the_generic_error()
    {
        var gateway = new FakeGateway(Busy);
        var ex = await Assert.ThrowsAsync<ApiProblemException>(() =>
            new SmsOtpSender(gateway, new SmsOptions { MaxAttempts = 3 }).SendAsync("+919800000001", "123456", "login", CancellationToken.None));
        Assert.Equal("OTP_TEMPORARILY_UNAVAILABLE", ex.Code);
        Assert.Equal(3, gateway.Sent.Count);
    }

    [Fact]
    public async Task Does_not_retry_a_permanent_rejection()
    {
        var gateway = new FakeGateway(Rejected, Ok);
        var ex = await Assert.ThrowsAsync<ApiProblemException>(() =>
            new SmsOtpSender(gateway, new SmsOptions()).SendAsync("+919800000001", "123456", "login", CancellationToken.None));
        Assert.Equal("OTP_TEMPORARILY_UNAVAILABLE", ex.Code);
        Assert.Single(gateway.Sent);
    }

    [Fact]
    public async Task A_slow_provider_attempt_times_out_and_is_retried()
    {
        var gateway = new FakeGateway(async (m, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new SmsResult(null);
        }, Ok);
        await new SmsOtpSender(gateway, new SmsOptions { AttemptTimeoutSeconds = 1 }).SendAsync("+919800000001", "123456", "login", CancellationToken.None);
        Assert.Equal(2, gateway.Sent.Count);
    }
}
