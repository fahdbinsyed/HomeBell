using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.Modules.Identity.Contracts;

namespace HomeBell.Modules.Identity.Infrastructure;

/// <summary>
/// SMS settings for one region (section <c>Sms</c>). Each region has one provider (STC in KSA, Jio in India).
/// Credentials live in the provider's own section and environment variables, never here or in the repository.
/// </summary>
public sealed class SmsOptions
{
    /// <summary>Gateway name (<see cref="ISmsGateway.Name"/>). Empty: no SMS (OTP sends fail closed).</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Registered sender ID / header (KSA sender name, India DLT header).</summary>
    public string? SenderId { get; set; }

    /// <summary>Tries per message for temporary failures (timeouts, provider 5xx, throttling).</summary>
    public int MaxAttempts { get; set; } = 2;

    /// <summary>Time allowed for one attempt.</summary>
    public int AttemptTimeoutSeconds { get; set; } = 8;

    /// <summary>
    /// Message text per purpose. <c>{code}</c> is the OTP; <c>{school}</c> the school name (welcome). India (DLT)
    /// requires the exact registered text, so each region sets its approved templates. <c>default</c> is used for
    /// any purpose without its own template.
    /// </summary>
    public Dictionary<string, SmsTemplate> Templates { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["default"] = new() { Text = "HomeBell code: {code}. It expires in 5 minutes. Never share this code." },
        ["welcome"] = new() { Text = "{school} registered this number for school pickup on HomeBell. Install the HomeBell app and sign in with this phone number." },
    };
}

public sealed class SmsTemplate
{
    public string Text { get; set; } = string.Empty;

    /// <summary>Provider template ID where the provider needs one (India DLT content template ID).</summary>
    public string? TemplateId { get; set; }
}

/// <summary>One message ready for a provider. <see cref="Text"/> contains the code: never log it.</summary>
public sealed record SmsMessage(string PhoneE164, string Text, string? SenderId, string? TemplateId, string Purpose);

public sealed record SmsResult(string? ProviderMessageId);

/// <summary>A failure worth retrying (timeout, provider 5xx, throttling).</summary>
public sealed class SmsTransientException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A provider adapter (STC, Jio). Throws <see cref="SmsTransientException"/> for retryable failures and any other exception for permanent ones.</summary>
public interface ISmsGateway
{
    string Name { get; }

    Task<SmsResult> SendAsync(SmsMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// OTP and welcome messages over the region's SMS gateway. Retries temporary failures, logs the outcome with a masked
/// phone (never the text or code), and turns any failure into the generic OTP_TEMPORARILY_UNAVAILABLE.
/// </summary>
public sealed class SmsOtpSender(ISmsGateway gateway, SmsOptions options) : IOtpSender
{
    public async Task SendAsync(string phoneE164, string code, string purpose, CancellationToken cancellationToken)
    {
        var template = options.Templates.GetValueOrDefault(purpose) ?? options.Templates.GetValueOrDefault("default")
            ?? throw new InvalidOperationException("Sms:Templates needs a 'default' template.");
        var message = new SmsMessage(phoneE164, template.Text.Replace("{code}", code, StringComparison.Ordinal).Replace("{school}", code, StringComparison.Ordinal),
            options.SenderId, template.TemplateId, purpose);
        var masked = Phone.Mask(phoneE164);
        var attempts = Math.Max(1, options.MaxAttempts);
        for (var attempt = 1; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, options.AttemptTimeoutSeconds)));
            try
            {
                var result = await gateway.SendAsync(message, timeout.Token);
                LogHelper.WriteLine(AppLogLevel.Info, Guid.CreateVersion7(),
                    $"SMS accepted by {gateway.Name} ({purpose}, attempt {attempt}) to {masked}, provider id {result.ProviderMessageId ?? "-"}");
                return;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && IsTransient(ex) && attempt < attempts)
            {
                LogHelper.WriteLine(AppLogLevel.Warning, Guid.CreateVersion7(), $"SMS via {gateway.Name} to {masked} failed (attempt {attempt}, {ex.GetType().Name}); retrying");
                await Task.Delay(TimeSpan.FromMilliseconds(300 * attempt), cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogHelper.WriteLine(AppLogLevel.Error, Guid.CreateVersion7(), $"SMS via {gateway.Name} to {masked} failed ({purpose}, attempt {attempt}, {ex.GetType().Name})");
                throw Problem.Of(ErrorCodes.OtpTemporarilyUnavailable);
            }
        }
    }

    // A per-attempt timeout surfaces as OperationCanceledException while the request itself is still alive.
    private static bool IsTransient(Exception ex) => ex is SmsTransientException or OperationCanceledException or HttpRequestException or TimeoutException;
}
