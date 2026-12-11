using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.Modules.Notifications.Infrastructure;
using Microsoft.Extensions.Logging;

namespace HomeBell.IntegrationTests;

/// <summary>FCM HTTP v1 and APNs senders against a fake HTTP handler (no network, generated keys).</summary>
public sealed class PushSenderTests
{
    private sealed record Sent(HttpRequestMessage Request, string Body);

    private sealed class FakeHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] steps) : HttpMessageHandler
    {
        public List<Sent> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Sent(request, body));
            return steps[Math.Min(Requests.Count, steps.Length) - 1](request);
        }
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }

    private const string Title = "Amira is on her way out";
    private const string Body = "Dismissed at the main gate.";
    private static readonly Guid RequestId = Guid.NewGuid();

    private static PushMessage Message(string provider, string token) =>
        new(Guid.NewGuid(), provider, token, "pickup_status", Title, Body,
            new Dictionary<string, string> { ["pickupRequestId"] = RequestId.ToString(), ["notificationId"] = Guid.NewGuid().ToString(), ["type"] = "pickup_status" });

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private static byte[] FromBase64Url(string s)
    {
        var b = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(b.PadRight(b.Length + ((4 - (b.Length % 4)) % 4), '='));
    }

    private static (JsonElement Header, JsonElement Claims, byte[] Signed, byte[] Signature) Jwt(string jwt)
    {
        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        return (Parse(Encoding.UTF8.GetString(FromBase64Url(parts[0]))), Parse(Encoding.UTF8.GetString(FromBase64Url(parts[1]))),
            Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), FromBase64Url(parts[2]));
    }

    // ---------- FCM ----------

    private static readonly RSA FcmKey = RSA.Create(2048);

    private static string ServiceAccountJson() => JsonSerializer.Serialize(new Dictionary<string, string>
    {
        ["type"] = "service_account",
        ["project_id"] = "homebell-uat",
        ["private_key_id"] = "key-1",
        ["private_key"] = FcmKey.ExportPkcs8PrivateKeyPem(),
        ["client_email"] = "push@homebell-uat.iam.gserviceaccount.com",
        ["token_uri"] = "https://oauth2.googleapis.com/token",
    });

    private static HttpResponseMessage OAuth(HttpRequestMessage r) => Json(HttpStatusCode.OK, new { access_token = "at-" + Guid.NewGuid().ToString("N")[..6], expires_in = 3599, token_type = "Bearer" });

    private static HttpResponseMessage FcmOk(HttpRequestMessage r) => Json(HttpStatusCode.OK, new { name = "projects/homebell-uat/messages/1" });

    private static Func<HttpRequestMessage, HttpResponseMessage> FcmError(HttpStatusCode status, string grpcStatus, string message, string? errorCode = null) =>
        _ => Json(status, new
        {
            error = new
            {
                code = (int)status,
                message,
                status = grpcStatus,
                details = errorCode is null ? Array.Empty<object>() : [new Dictionary<string, string> { ["@type"] = "type.googleapis.com/google.firebase.fcm.v1.FcmError", ["errorCode"] = errorCode }],
            },
        });

    private static (FcmPushSender Sender, FakeHandler Http, Clock Clock, CapturingLogger<FcmPushSender> Log) Fcm(params Func<HttpRequestMessage, HttpResponseMessage>[] steps)
    {
        var http = new FakeHandler(steps);
        var clock = new Clock();
        var log = new CapturingLogger<FcmPushSender>();
        var options = new PushOptions { Fcm = new FcmOptions { ServiceAccountJson = Convert.ToBase64String(Encoding.UTF8.GetBytes(ServiceAccountJson())) } };
        return (new FcmPushSender(new HttpClient(http), FcmServiceAccount.Load(options.Fcm), options, clock, log), http, clock, log);
    }

    [Fact]
    public async Task Fcm_signs_a_service_account_jwt_and_sends_to_the_pickup_channel_with_the_deep_link_data()
    {
        var (sender, http, clock, _) = Fcm(OAuth, FcmOk);
        using var _s = sender;
        var token = "fcm-device-token-1";

        Assert.Equal(new PushResult(true), await sender.SendAsync(Message("fcm", token), default));

        var oauth = http.Requests[0];
        Assert.Equal("https://oauth2.googleapis.com/token", oauth.Request.RequestUri!.ToString());
        var form = oauth.Body.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Assert.Equal("urn:ietf:params:oauth:grant-type:jwt-bearer", form["grant_type"]);
        var (header, claims, signed, signature) = Jwt(form["assertion"]);
        Assert.Equal("RS256", header.GetProperty("alg").GetString());
        Assert.Equal("key-1", header.GetProperty("kid").GetString());
        Assert.Equal("push@homebell-uat.iam.gserviceaccount.com", claims.GetProperty("iss").GetString());
        Assert.Equal("https://www.googleapis.com/auth/firebase.messaging", claims.GetProperty("scope").GetString());
        Assert.Equal("https://oauth2.googleapis.com/token", claims.GetProperty("aud").GetString());
        Assert.Equal(clock.UtcNow.ToUnixTimeSeconds(), claims.GetProperty("iat").GetInt64());
        Assert.Equal(clock.UtcNow.ToUnixTimeSeconds() + 3600, claims.GetProperty("exp").GetInt64());
        Assert.True(FcmKey.VerifyData(signed, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

        var send = http.Requests[1];
        Assert.Equal("https://fcm.googleapis.com/v1/projects/homebell-uat/messages:send", send.Request.RequestUri!.ToString());
        Assert.Equal("Bearer", send.Request.Headers.Authorization!.Scheme);
        Assert.StartsWith("at-", send.Request.Headers.Authorization.Parameter, StringComparison.Ordinal);
        var m = Parse(send.Body).GetProperty("message");
        Assert.Equal(token, m.GetProperty("token").GetString());
        Assert.Equal(Title, m.GetProperty("notification").GetProperty("title").GetString());
        Assert.Equal(Body, m.GetProperty("notification").GetProperty("body").GetString());
        Assert.Equal("pickup_status", m.GetProperty("data").GetProperty("type").GetString());
        Assert.Equal(RequestId.ToString(), m.GetProperty("data").GetProperty("pickupRequestId").GetString());
        Assert.Equal("pickup", m.GetProperty("android").GetProperty("notification").GetProperty("channel_id").GetString());
        Assert.Equal("HIGH", m.GetProperty("android").GetProperty("priority").GetString());
        Assert.Equal("1800s", m.GetProperty("android").GetProperty("ttl").GetString());
        // Every data value is a string (FCM refuses anything else).
        Assert.All(m.GetProperty("data").EnumerateObject(), p => Assert.Equal(JsonValueKind.String, p.Value.ValueKind));
    }

    [Fact]
    public async Task Fcm_reuses_the_access_token_until_it_is_near_expiry()
    {
        var (sender, http, clock, _) = Fcm(OAuth, FcmOk, FcmOk, OAuth, FcmOk);
        using var _s = sender;
        await sender.SendAsync(Message("fcm", "t1"), default);
        await sender.SendAsync(Message("fcm", "t2"), default);
        Assert.Equal(1, http.Requests.Count(r => r.Request.RequestUri!.Host == "oauth2.googleapis.com"));

        clock.UtcNow = clock.UtcNow.AddMinutes(56); // past expires_in minus the 5-minute margin
        await sender.SendAsync(Message("fcm", "t3"), default);
        Assert.Equal(2, http.Requests.Count(r => r.Request.RequestUri!.Host == "oauth2.googleapis.com"));
    }

    [Fact]
    public async Task Fcm_retries_once_with_a_fresh_access_token_after_401()
    {
        var (sender, http, _, _) = Fcm(OAuth, _ => new HttpResponseMessage(HttpStatusCode.Unauthorized), OAuth, FcmOk);
        using var _s = sender;
        Assert.Equal(new PushResult(true), await sender.SendAsync(Message("fcm", "t1"), default));
        Assert.Equal(4, http.Requests.Count);
        Assert.NotEqual(http.Requests[1].Request.Headers.Authorization!.Parameter, http.Requests[3].Request.Headers.Authorization!.Parameter);
    }

    public static TheoryData<int, string, string, string?, bool> FcmErrors => new()
    {
        { 404, "NOT_FOUND", "Requested entity was not found.", "UNREGISTERED", true },
        { 400, "INVALID_ARGUMENT", "The registration token is not a valid FCM registration token", "INVALID_ARGUMENT", true },
        // A payload mistake must never delete every registration.
        { 400, "INVALID_ARGUMENT", "Invalid value at 'message.android.ttl'", "INVALID_ARGUMENT", false },
        { 403, "PERMISSION_DENIED", "SenderId mismatch", "SENDER_ID_MISMATCH", false },
        { 429, "RESOURCE_EXHAUSTED", "Quota exceeded.", "QUOTA_EXCEEDED", false },
        { 503, "UNAVAILABLE", "The service is currently unavailable.", "UNAVAILABLE", false },
        { 500, "INTERNAL", "Internal error.", null, false },
    };

    [Theory]
    [MemberData(nameof(FcmErrors))]
    public async Task Fcm_marks_only_unregistered_or_bad_tokens_invalid(int status, string grpcStatus, string message, string? errorCode, bool invalid)
    {
        var (sender, _, _, log) = Fcm(OAuth, FcmError((HttpStatusCode)status, grpcStatus, message, errorCode));
        using var _s = sender;
        var token = $"fcm-{Guid.NewGuid():N}";
        Assert.Equal(new PushResult(false, invalid), await sender.SendAsync(Message("fcm", token), default));
        Assert.DoesNotContain(log.Lines, l => l.Contains(token, StringComparison.Ordinal) || l.Contains(Title, StringComparison.Ordinal) || l.Contains(Body, StringComparison.Ordinal));
    }

    [Fact]
    public void Fcm_service_account_errors_stop_startup()
    {
        Assert.Throws<InvalidOperationException>(() => FcmServiceAccount.Parse("not json"));
        Assert.Throws<InvalidOperationException>(() => FcmServiceAccount.Parse("""{"project_id":"p","client_email":"e"}"""));
        Assert.ThrowsAny<CryptographicException>(() => FcmServiceAccount.Parse("""{"project_id":"p","client_email":"e","private_key":"-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----\n"}"""));
        Assert.Equal("homebell-uat", FcmServiceAccount.Parse(ServiceAccountJson()).ProjectId);
    }

    // ---------- APNs ----------

    private static readonly ECDsa ApnsKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private const string DeviceToken = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

    private static HttpResponseMessage ApnsOk(HttpRequestMessage r) => new(HttpStatusCode.OK);

    private static (ApnsPushSender Sender, FakeHandler Http, Clock Clock, CapturingLogger<ApnsPushSender> Log) Apns(bool production = true, string? key = null, params Func<HttpRequestMessage, HttpResponseMessage>[] steps)
    {
        var http = new FakeHandler(steps.Length == 0 ? [ApnsOk] : steps);
        var clock = new Clock();
        var log = new CapturingLogger<ApnsPushSender>();
        var options = new PushOptions
        {
            Apns = new ApnsOptions { PrivateKey = key ?? ApnsKey.ExportPkcs8PrivateKeyPem().Replace("\n", "\\n", StringComparison.Ordinal), KeyId = "ABC123DEFG", TeamId = "TEAM123456", Production = production },
        };
        return (new ApnsPushSender(new HttpClient(http), options, clock, log), http, clock, log);
    }

    [Fact]
    public async Task Apns_sends_over_http2_with_an_es256_token_and_puts_the_data_under_body()
    {
        var (sender, http, clock, _) = Apns();
        using var _s = sender;
        var message = Message("apns", DeviceToken);

        Assert.Equal(new PushResult(true), await sender.SendAsync(message, default));

        var sent = Assert.Single(http.Requests);
        var r = sent.Request;
        Assert.Equal(HttpVersion.Version20, r.Version);
        Assert.Equal(HttpVersionPolicy.RequestVersionExact, r.VersionPolicy);
        Assert.Equal(HttpMethod.Post, r.Method);
        Assert.Equal($"https://api.push.apple.com/3/device/{DeviceToken}", r.RequestUri!.ToString());
        Assert.Equal("com.neuxplus.homebell.uat", r.Headers.GetValues("apns-topic").Single());
        Assert.Equal("alert", r.Headers.GetValues("apns-push-type").Single());
        Assert.Equal("10", r.Headers.GetValues("apns-priority").Single());
        Assert.Equal(message.NotificationId.ToString(), r.Headers.GetValues("apns-collapse-id").Single());
        Assert.Equal(clock.UtcNow.AddMinutes(30).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), r.Headers.GetValues("apns-expiration").Single());

        var auth = r.Headers.GetValues("authorization").Single();
        Assert.StartsWith("bearer ", auth, StringComparison.Ordinal);
        var (header, claims, signed, signature) = Jwt(auth["bearer ".Length..]);
        Assert.Equal("ES256", header.GetProperty("alg").GetString());
        Assert.Equal("ABC123DEFG", header.GetProperty("kid").GetString());
        Assert.Equal("TEAM123456", claims.GetProperty("iss").GetString());
        Assert.Equal(clock.UtcNow.ToUnixTimeSeconds(), claims.GetProperty("iat").GetInt64());
        Assert.Equal(64, signature.Length); // IEEE P1363 r||s, not DER
        Assert.True(ApnsKey.VerifyData(signed, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

        var body = Parse(sent.Body);
        Assert.Equal(Title, body.GetProperty("aps").GetProperty("alert").GetProperty("title").GetString());
        Assert.Equal(Body, body.GetProperty("aps").GetProperty("alert").GetProperty("body").GetString());
        // expo-notifications reads a remote notification's data from userInfo.body on iOS.
        Assert.Equal("pickup_status", body.GetProperty("body").GetProperty("type").GetString());
        Assert.Equal(RequestId.ToString(), body.GetProperty("body").GetProperty("pickupRequestId").GetString());
    }

    [Fact]
    public async Task Apns_sandbox_and_a_base64_p8_key_work()
    {
        var p8 = Convert.ToBase64String(Encoding.UTF8.GetBytes(ApnsKey.ExportPkcs8PrivateKeyPem()));
        var (sender, http, _, _) = Apns(production: false, key: p8);
        using var _s = sender;
        await sender.SendAsync(Message("apns", DeviceToken), default);
        Assert.Equal("api.sandbox.push.apple.com", http.Requests[0].Request.RequestUri!.Host);
    }

    [Fact]
    public async Task Apns_reuses_its_token_for_40_minutes_and_renews_an_expired_one()
    {
        var (sender, http, clock, _) = Apns(steps:
        [
            ApnsOk, ApnsOk, ApnsOk,
            _ => Json(HttpStatusCode.Forbidden, new { reason = "ExpiredProviderToken" }),
            ApnsOk,
        ]);
        using var _s = sender;
        string Auth(int i) => http.Requests[i].Request.Headers.GetValues("authorization").Single();

        await sender.SendAsync(Message("apns", DeviceToken), default);
        clock.UtcNow = clock.UtcNow.AddMinutes(39);
        await sender.SendAsync(Message("apns", DeviceToken), default);
        Assert.Equal(Auth(0), Auth(1));

        clock.UtcNow = clock.UtcNow.AddMinutes(2);
        await sender.SendAsync(Message("apns", DeviceToken), default);
        Assert.NotEqual(Auth(1), Auth(2));

        // Apple says the token expired: one retry with a new one.
        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        Assert.Equal(new PushResult(true), await sender.SendAsync(Message("apns", DeviceToken), default));
        Assert.Equal(5, http.Requests.Count);
        Assert.NotEqual(Auth(3), Auth(4));
    }

    public static TheoryData<int, string?, bool> ApnsErrors => new()
    {
        { 410, "Unregistered", true },
        { 400, "BadDeviceToken", true },
        { 400, "DeviceTokenNotForTopic", true },
        { 400, "BadTopic", false },
        { 400, "PayloadTooLarge", false },
        { 403, "InvalidProviderToken", false },
        { 429, "TooManyRequests", false },
        { 503, "ServiceUnavailable", false },
        { 500, null, false },
    };

    [Theory]
    [MemberData(nameof(ApnsErrors))]
    public async Task Apns_marks_only_unregistered_or_bad_tokens_invalid(int status, string? reason, bool invalid)
    {
        var (sender, _, _, log) = Apns(steps: _ => reason is null ? new HttpResponseMessage((HttpStatusCode)status) : Json((HttpStatusCode)status, new { reason }));
        using var _s = sender;
        Assert.Equal(new PushResult(false, invalid), await sender.SendAsync(Message("apns", DeviceToken), default));
        Assert.DoesNotContain(log.Lines, l => l.Contains(DeviceToken, StringComparison.Ordinal) || l.Contains(Title, StringComparison.Ordinal) || l.Contains(Body, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apns_refuses_a_token_that_is_not_hex_without_calling_apple()
    {
        var (sender, http, _, _) = Apns();
        using var _s = sender;
        Assert.Equal(new PushResult(false, true), await sender.SendAsync(Message("apns", "../../3/device/x?y"), default));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public void Apns_partial_configuration_stops_startup()
    {
        var options = new PushOptions { Apns = new ApnsOptions { KeyId = "ABC123DEFG" } };
        Assert.True(options.Apns.IsConfigured);
        Assert.Throws<InvalidOperationException>(() => new ApnsPushSender(new HttpClient(), options, new Clock(), new CapturingLogger<ApnsPushSender>()));
        options.Apns.TeamId = "TEAM123456";
        options.Apns.PrivateKey = "not a key";
        Assert.Throws<InvalidOperationException>(() => new ApnsPushSender(new HttpClient(), options, new Clock(), new CapturingLogger<ApnsPushSender>()));
    }

    // ---------- Timeouts ----------

    /// <summary>What HttpClient.Timeout throws: a cancellation the caller did not ask for.</summary>
    private static HttpResponseMessage TimedOut(HttpRequestMessage r) => throw new TaskCanceledException("timeout", new TimeoutException());

    [Fact]
    public async Task A_timeout_is_a_failed_send_not_a_cancellation()
    {
        var (apns, _, _, _) = Apns(steps: TimedOut);
        using var _a = apns;
        Assert.Equal(new PushResult(false, false), await apns.SendAsync(Message("apns", DeviceToken), default));

        var (fcm, _, _, _) = Fcm(OAuth, TimedOut);
        using var _f = fcm;
        Assert.Equal(new PushResult(false, false), await fcm.SendAsync(Message("fcm", "t1"), default));

        var (oauth, http, _, _) = Fcm(TimedOut, OAuth, FcmOk);
        using var _o = oauth;
        Assert.Equal(new PushResult(false, false), await oauth.SendAsync(Message("fcm", "t1"), default));
        Assert.Equal(new PushResult(true), await oauth.SendAsync(Message("fcm", "t2"), default)); // next push gets a token
        Assert.Equal(3, http.Requests.Count);
    }

    [Fact]
    public async Task Shutdown_still_cancels_a_send()
    {
        var (apns, _, _, _) = Apns(steps: r => throw new TaskCanceledException());
        using var _a = apns;
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => apns.SendAsync(Message("apns", DeviceToken), cts.Token));
    }

    // ---------- Routing ----------

    private sealed class Recording(string name, List<string> calls) : IPushSender
    {
        public Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
        {
            calls.Add(name + ":" + message.Provider);
            return Task.FromResult(new PushResult(true));
        }
    }

    [Fact]
    public async Task Router_picks_the_sender_by_provider_and_logs_the_rest()
    {
        var calls = new List<string>();
        var router = new PushSenderRouter(new Dictionary<string, IPushSender> { ["fcm"] = new Recording("fcm", calls) }, new Recording("logging", calls));
        await router.SendAsync(Message("fcm", "t"), default);
        await router.SendAsync(Message("apns", DeviceToken), default);
        Assert.Equal(["fcm:fcm", "logging:apns"], calls);
    }
}
