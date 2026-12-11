using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HomeBell.BuildingBlocks.Application;
using Microsoft.Extensions.Logging;

namespace HomeBell.Modules.Notifications.Infrastructure;

/// <summary>"Notifications:Push:Fcm": Firebase Cloud Messaging HTTP v1 with a service account.</summary>
public sealed class FcmOptions
{
    /// <summary>The service account key file (JSON) as text, or base64 of it (easier in a .env file).</summary>
    public string? ServiceAccountJson { get; set; }

    /// <summary>Or a path to the service account key file (e.g. a mounted secret).</summary>
    public string? ServiceAccountFile { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ServiceAccountJson) || !string.IsNullOrWhiteSpace(ServiceAccountFile);
}

/// <summary>"Notifications:Push:Apns": Apple Push Notification service, token-based (.p8 key) over HTTP/2.</summary>
public sealed class ApnsOptions
{
    /// <summary>The .p8 key: its PEM text (newlines may be written as <c>\n</c>), or base64 of the file.</summary>
    public string? PrivateKey { get; set; }

    /// <summary>Or a path to the .p8 file.</summary>
    public string? PrivateKeyFile { get; set; }

    /// <summary>The key's 10-character Key ID.</summary>
    public string? KeyId { get; set; }

    /// <summary>The Apple developer Team ID.</summary>
    public string? TeamId { get; set; }

    /// <summary>The app's bundle id (the apns-topic).</summary>
    public string BundleId { get; set; } = "com.neuxplus.homebell.uat";

    /// <summary>
    /// Production APNs (api.push.apple.com): EAS internal, TestFlight and store builds. False = sandbox, only for
    /// development builds. A mismatch makes Apple answer BadDeviceToken, and those tokens are then deleted.
    /// </summary>
    public bool Production { get; set; } = true;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(PrivateKey) || !string.IsNullOrWhiteSpace(PrivateKeyFile) || !string.IsNullOrWhiteSpace(KeyId) || !string.IsNullOrWhiteSpace(TeamId);
}

/// <summary>Sends each push with the sender of its provider; providers without credentials fall back to logging.</summary>
public sealed class PushSenderRouter(IReadOnlyDictionary<string, IPushSender> senders, IPushSender fallback) : IPushSender
{
    public Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        return (senders.TryGetValue(message.Provider, out var sender) ? sender : fallback).SendAsync(message, cancellationToken);
    }
}

/// <summary>Shared helpers of the push senders. Nothing here logs titles, bodies or device tokens.</summary>
internal static class PushHttp
{
    /// <summary>One long-lived client per sender: pooled connections, recycled so DNS changes are picked up.</summary>
    public static HttpClient NewClient() =>
        new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10), EnableMultipleHttp2Connections = true })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };

    /// <summary>Null on a timeout (HttpClient.Timeout surfaces as a cancellation); shutdown still cancels.</summary>
    public static async Task<HttpResponseMessage?> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await http.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public static string Base64Url(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Base64Url(JsonObject json) => Base64Url(Encoding.UTF8.GetBytes(json.ToJsonString()));

    /// <summary>Text or base64 of it (secrets in .env files are easier as one base64 line).</summary>
    public static string TextOrBase64(string value, string expectedStart)
    {
        var v = value.Trim();
        if (v.StartsWith(expectedStart, StringComparison.Ordinal))
        {
            return v;
        }

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(v)).Trim();
        }
        catch (FormatException)
        {
            return v;
        }
    }

    public static async Task<JsonElement?> JsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            return string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<JsonElement>(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? Str(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}

/// <summary>A Google service account key file (the fields FCM needs).</summary>
public sealed record FcmServiceAccount(string ProjectId, string ClientEmail, string PrivateKeyPem, string? PrivateKeyId, Uri TokenUri)
{
    public static FcmServiceAccount Load(FcmOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var json = !string.IsNullOrWhiteSpace(options.ServiceAccountJson)
            ? PushHttp.TextOrBase64(options.ServiceAccountJson, "{")
            : File.ReadAllText(options.ServiceAccountFile!);
        return Parse(json);
    }

    public static FcmServiceAccount Parse(string json)
    {
        JsonElement root;
        try
        {
            root = JsonSerializer.Deserialize<JsonElement>(json);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Notifications:Push:Fcm: the service account is not valid JSON (give the key file's JSON or base64 of it).");
        }

        string Need(string name) => PushHttp.Str(root, name) is { Length: > 0 } v
            ? v
            : throw new InvalidOperationException($"Notifications:Push:Fcm: the service account has no \"{name}\".");
        var key = Need("private_key");
        using (var rsa = RSA.Create())
        {
            rsa.ImportFromPem(key); // fails at startup, not on the first push
        }

        return new FcmServiceAccount(Need("project_id"), Need("client_email"), key, PushHttp.Str(root, "private_key_id"),
            new Uri(PushHttp.Str(root, "token_uri") ?? "https://oauth2.googleapis.com/token"));
    }
}

/// <summary>
/// FCM HTTP v1 (Android). OAuth access token from a service-account JWT, cached for its lifetime. Notification
/// on channel <c>pickup</c>; the deep-link data (type, pickupRequestId, guardianId…) goes in <c>data</c>, which
/// expo-notifications hands to the app as is.
/// </summary>
public sealed class FcmPushSender(HttpClient http, FcmServiceAccount account, PushOptions options, IClock clock, ILogger<FcmPushSender> logger) : IPushSender, IDisposable
{
    public const string Channel = "pickup";
    private const string Scope = "https://www.googleapis.com/auth/firebase.messaging";
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _accessTokenExpiresAt;

    public async Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var body = Payload(message).ToJsonString();
        for (var attempt = 0; ; attempt++)
        {
            if (await AccessTokenAsync(cancellationToken) is not { } token)
            {
                logger.LogWarning("FCM push for notification {NotificationId} not sent: no access token", message.NotificationId);
                return new PushResult(false);
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(account.ProjectId)}/messages:send"))
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await PushHttp.SendAsync(http, request, cancellationToken);
            if (response is null)
            {
                logger.LogWarning("FCM push for notification {NotificationId} timed out", message.NotificationId);
                return new PushResult(false);
            }

            if (response.IsSuccessStatusCode)
            {
                return new PushResult(true);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                _accessToken = null; // revoked or expired early: one fresh token, one retry
                continue;
            }

            var error = await PushHttp.JsonAsync(response, cancellationToken);
            var (status, code, text) = Error(error);
            var invalid = code == "UNREGISTERED"
                // INVALID_ARGUMENT also covers payload mistakes; only a bad token may delete the registration.
                || (code == "INVALID_ARGUMENT" && text?.Contains("registration token", StringComparison.OrdinalIgnoreCase) == true);
            logger.LogWarning("FCM push for notification {NotificationId} refused: {Status} {ErrorStatus} {ErrorCode}", message.NotificationId, (int)response.StatusCode, status, code);
            return new PushResult(false, invalid);
        }
    }

    internal JsonObject Payload(PushMessage m)
    {
        var data = new JsonObject();
        foreach (var (k, v) in m.Data)
        {
            data[k] = v;
        }

        data["type"] = m.Type;
        return new JsonObject
        {
            ["message"] = new JsonObject
            {
                ["token"] = m.Token,
                ["notification"] = new JsonObject { ["title"] = m.Title, ["body"] = m.Body },
                ["data"] = data,
                ["android"] = new JsonObject
                {
                    ["priority"] = "HIGH",
                    ["ttl"] = $"{Math.Max(1, options.MaxAgeMinutes) * 60}s", // a stale pickup alert is worse than none
                    ["notification"] = new JsonObject { ["channel_id"] = Channel },
                },
            },
        };
    }

    private static (string? Status, string? Code, string? Message) Error(JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } b || !b.TryGetProperty("error", out var e) || e.ValueKind != JsonValueKind.Object)
        {
            return (null, null, null);
        }

        var status = PushHttp.Str(e, "status");
        var code = status;
        if (e.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in details.EnumerateArray())
            {
                if (PushHttp.Str(d, "errorCode") is { } c)
                {
                    code = c;
                }
            }
        }

        return (status, code, PushHttp.Str(e, "message"));
    }

    /// <summary>Null when Google did not answer in time.</summary>
    private async Task<string?> AccessTokenAsync(CancellationToken cancellationToken)
    {
        if (_accessToken is { } cached && clock.UtcNow < _accessTokenExpiresAt)
        {
            return cached;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var now = clock.UtcNow;
            if (_accessToken is { } again && now < _accessTokenExpiresAt)
            {
                return again;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, account.TokenUri)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                    ["assertion"] = Assertion(now),
                }),
            };
            using var response = await PushHttp.SendAsync(http, request, cancellationToken);
            if (response is null)
            {
                return null;
            }

            var body = await PushHttp.JsonAsync(response, cancellationToken);
            if (!response.IsSuccessStatusCode || PushHttp.Str(body, "access_token") is not { Length: > 0 } token)
            {
                throw new InvalidOperationException($"FCM access token request failed ({(int)response.StatusCode} {PushHttp.Str(body, "error")}).");
            }

            var seconds = body!.Value.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            _accessToken = token;
            _accessTokenExpiresAt = now.AddSeconds(Math.Max(60, seconds - 300)); // renew 5 minutes early
            return token;
        }
        finally
        {
            _lock.Release();
        }
    }

    internal string Assertion(DateTimeOffset now)
    {
        var header = new JsonObject { ["alg"] = "RS256", ["typ"] = "JWT" };
        if (account.PrivateKeyId is { Length: > 0 } kid)
        {
            header["kid"] = kid;
        }

        var iat = now.ToUnixTimeSeconds();
        var claims = new JsonObject
        {
            ["iss"] = account.ClientEmail,
            ["scope"] = Scope,
            ["aud"] = account.TokenUri.ToString(),
            ["iat"] = iat,
            ["exp"] = iat + 3600,
        };
        var signingInput = PushHttp.Base64Url(header) + "." + PushHttp.Base64Url(claims);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(account.PrivateKeyPem);
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + PushHttp.Base64Url(signature);
    }

    public void Dispose() => _lock.Dispose();
}

/// <summary>
/// APNs (iOS), token-based authentication: an ES256 JWT from the .p8 key, reused for 40 minutes (Apple refuses
/// tokens older than an hour and throttles fresher ones than 20 minutes). HTTP/2 only. The deep-link data goes
/// under <c>body</c>: expo-notifications reads a remote notification's data from <c>userInfo.body</c>.
/// </summary>
public sealed partial class ApnsPushSender : IPushSender, IDisposable
{
    private static readonly TimeSpan JwtLifetime = TimeSpan.FromMinutes(40);
    private readonly HttpClient _http;
    private readonly ApnsOptions _apns;
    private readonly PushOptions _options;
    private readonly IClock _clock;
    private readonly ILogger<ApnsPushSender> _logger;
    private readonly ECDsa _key;
    private readonly Uri _host;
    private readonly Lock _jwtLock = new();
    private (string Jwt, DateTimeOffset IssuedAt)? _jwt;

    public ApnsPushSender(HttpClient http, PushOptions options, IClock clock, ILogger<ApnsPushSender> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _http = http;
        _options = options;
        _apns = options.Apns;
        _clock = clock;
        _logger = logger;
        if (string.IsNullOrWhiteSpace(_apns.KeyId) || string.IsNullOrWhiteSpace(_apns.TeamId) || string.IsNullOrWhiteSpace(_apns.BundleId))
        {
            throw new InvalidOperationException("Notifications:Push:Apns needs KeyId, TeamId and BundleId with the key.");
        }

        _key = LoadKey(_apns);
        _host = new Uri(_apns.Production ? "https://api.push.apple.com" : "https://api.sandbox.push.apple.com");
    }

    public async Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!DeviceToken().IsMatch(message.Token))
        {
            // APNs device tokens are hex; anything else can never be delivered (and must not reach the URL path).
            return new PushResult(false, TokenInvalid: true);
        }

        var body = Payload(message).ToJsonString();
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_host, "/3/device/" + message.Token))
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            var now = _clock.UtcNow;
            request.Headers.TryAddWithoutValidation("authorization", "bearer " + Jwt(now));
            request.Headers.TryAddWithoutValidation("apns-topic", _apns.BundleId);
            request.Headers.TryAddWithoutValidation("apns-push-type", "alert");
            request.Headers.TryAddWithoutValidation("apns-priority", "10");
            request.Headers.TryAddWithoutValidation("apns-expiration", now.AddMinutes(Math.Max(1, _options.MaxAgeMinutes)).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            request.Headers.TryAddWithoutValidation("apns-collapse-id", message.NotificationId.ToString());
            using var response = await PushHttp.SendAsync(_http, request, cancellationToken);
            if (response is null)
            {
                _logger.LogWarning("APNs push for notification {NotificationId} timed out", message.NotificationId);
                return new PushResult(false);
            }

            if (response.IsSuccessStatusCode)
            {
                return new PushResult(true);
            }

            var reason = PushHttp.Str(await PushHttp.JsonAsync(response, cancellationToken), "reason");
            if (response.StatusCode == HttpStatusCode.Forbidden && reason == "ExpiredProviderToken" && attempt == 0)
            {
                lock (_jwtLock)
                {
                    _jwt = null;
                }

                continue;
            }

            var invalid = response.StatusCode == HttpStatusCode.Gone
                || reason is "Unregistered" or "BadDeviceToken" or "DeviceTokenNotForTopic";
            _logger.LogWarning("APNs push for notification {NotificationId} refused: {Status} {Reason}", message.NotificationId, (int)response.StatusCode, reason);
            return new PushResult(false, invalid);
        }
    }

    internal static JsonObject Payload(PushMessage m)
    {
        var data = new JsonObject();
        foreach (var (k, v) in m.Data)
        {
            data[k] = v;
        }

        data["type"] = m.Type;
        return new JsonObject
        {
            ["aps"] = new JsonObject
            {
                ["alert"] = new JsonObject { ["title"] = m.Title, ["body"] = m.Body },
                ["sound"] = "default",
            },
            ["body"] = data,
        };
    }

    internal string Jwt(DateTimeOffset now)
    {
        lock (_jwtLock)
        {
            if (_jwt is { } j && now - j.IssuedAt < JwtLifetime && now >= j.IssuedAt)
            {
                return j.Jwt;
            }

            var header = new JsonObject { ["alg"] = "ES256", ["kid"] = _apns.KeyId };
            var claims = new JsonObject { ["iss"] = _apns.TeamId, ["iat"] = now.ToUnixTimeSeconds() };
            var signingInput = PushHttp.Base64Url(header) + "." + PushHttp.Base64Url(claims);
            // IEEE P1363 (r || s), as JWS requires; not DER.
            var signature = _key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            var jwt = signingInput + "." + PushHttp.Base64Url(signature);
            _jwt = (jwt, now);
            return jwt;
        }
    }

    private static ECDsa LoadKey(ApnsOptions o)
    {
        var text = !string.IsNullOrWhiteSpace(o.PrivateKey)
            ? PushHttp.TextOrBase64(o.PrivateKey.Replace("\\n", "\n", StringComparison.Ordinal), "-----BEGIN")
            : File.ReadAllText(o.PrivateKeyFile ?? throw new InvalidOperationException("Notifications:Push:Apns needs PrivateKey or PrivateKeyFile."));
        var key = ECDsa.Create();
        try
        {
            if (text.Contains("-----BEGIN", StringComparison.Ordinal))
            {
                key.ImportFromPem(text);
            }
            else
            {
                key.ImportPkcs8PrivateKey(Convert.FromBase64String(text), out _);
            }

            return key;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            key.Dispose();
            throw new InvalidOperationException("Notifications:Push:Apns: the private key is not a readable .p8 key.", ex);
        }
    }

    [GeneratedRegex("^[0-9a-fA-F]{32,200}$")]
    private static partial Regex DeviceToken();

    public void Dispose() => _key.Dispose();
}
