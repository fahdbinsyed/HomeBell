using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.Modules.Billing.Domain;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace HomeBell.Modules.Billing.Infrastructure;

public sealed class BillingOptions
{
    /// <summary>Store product for one additional-guardian seat per term (both stores, ADR-0005).</summary>
    public string ProductId { get; set; } = "guardian_seat_term";

    /// <summary>Informational price shown before the store sheet (minor units, USD). Unset: no price is shown; the store sheet is authoritative.</summary>
    public long? DisplayPriceMinor { get; set; }

    public GooglePlayOptions GooglePlay { get; set; } = new();

    public AppStoreOptions AppStore { get; set; } = new();
}

public sealed class GooglePlayOptions
{
    /// <summary>Android application id; notifications for other packages are ignored.</summary>
    public string? PackageName { get; set; }

    /// <summary>Audience configured on the Pub/Sub push subscription (OIDC token).</summary>
    public string? PubSubAudience { get; set; }

    /// <summary>Service account the Pub/Sub push subscription signs its OIDC token as.</summary>
    public string? PubSubServiceAccount { get; set; }
}

public sealed class AppStoreOptions
{
    public string? BundleId { get; set; }

    /// <summary>Apple Root CA - G3, base64 DER (download from apple.com/certificateauthority). Without it, Apple JWS is rejected.</summary>
    public string? RootCertificateBase64 { get; set; }
}

/// <summary>Result of verifying a store purchase with the store.</summary>
/// <param name="Status">verified, pending or failed.</param>
/// <param name="StoreKey">Unique per provider: one store purchase grants one seat.</param>
/// <param name="BoundIntentId">The intent the store says this purchase was made for (Play obfuscatedProfileId / Apple appAccountToken).</param>
public sealed record StoreVerification(string Status, string? StoreKey, string? OrderId, Guid? BoundIntentId, string RawStatus)
{
    public static StoreVerification Failed(string raw) => new("failed", null, null, null, raw);
}

/// <summary>Server-side purchase verification for one store (ADR-0005). Unverified purchases never grant access.</summary>
public interface IBillingProvider
{
    /// <summary>Contract BillingProvider.</summary>
    string Provider { get; }

    Task<StoreVerification> VerifyAsync(PurchaseIntent intent, string purchaseToken, string productId, CancellationToken cancellationToken);

    /// <summary>After the seat is committed: acknowledge/consume at the store (Play refunds unacknowledged purchases after 3 days).</summary>
    Task AcknowledgeAsync(PurchaseIntent intent, string purchaseToken, CancellationToken cancellationToken);
}

/// <summary>
/// Development and Testing only: a store simulator. Tokens starting with "invalid" fail, "pending" stay pending,
/// "foreign" are bound to another intent; anything else is a verified purchase keyed by the token.
/// </summary>
internal sealed class FakeBillingProvider(string provider) : IBillingProvider
{
    public string Provider => provider;

    public Task<StoreVerification> VerifyAsync(PurchaseIntent intent, string purchaseToken, string productId, CancellationToken cancellationToken)
    {
        if (purchaseToken.StartsWith("invalid", StringComparison.Ordinal))
        {
            return Task.FromResult(StoreVerification.Failed("fake:invalid"));
        }

        if (purchaseToken.StartsWith("pending", StringComparison.Ordinal))
        {
            return Task.FromResult(new StoreVerification("pending", null, null, intent.Id, "fake:pending"));
        }

        var bound = purchaseToken.StartsWith("foreign", StringComparison.Ordinal) ? Guid.NewGuid() : intent.Id;
        var key = StoreKeys.TokenHash(purchaseToken);
        return Task.FromResult(new StoreVerification("verified", key, $"FAKE-{key[..12]}", bound, "fake:purchased"));
    }

    public Task AcknowledgeAsync(PurchaseIntent intent, string purchaseToken, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Google Play: verification goes through the Play Developer API with a service account, which is not
/// configured yet (needs the Play Console account). Fails closed: no purchase is verified.
/// When built, it must return StoreKey = <see cref="StoreKeys.TokenHash"/> of the purchase token: the RTDN void handler looks purchases up by it.
/// </summary>
internal sealed class GooglePlayBillingProvider : IBillingProvider
{
    public string Provider => BillingProvider.GooglePlay;

    public Task<StoreVerification> VerifyAsync(PurchaseIntent intent, string purchaseToken, string productId, CancellationToken cancellationToken) =>
        throw Problem.Of(ErrorCodes.PurchaseVerificationFailed, "Google Play verification is not configured on this server.");

    public Task AcknowledgeAsync(PurchaseIntent intent, string purchaseToken, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Apple StoreKit 2: the client sends the signed transaction (JWS). It is verified against Apple Root CA - G3
/// and must name this app, this product and this intent (appAccountToken). Fails closed without configuration.
/// </summary>
internal sealed class AppStoreBillingProvider(BillingOptions options, AppleJws jws) : IBillingProvider
{
    public string Provider => BillingProvider.AppleAppStore;

    public Task<StoreVerification> VerifyAsync(PurchaseIntent intent, string purchaseToken, string productId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.AppStore.BundleId) || !jws.Configured)
        {
            throw Problem.Of(ErrorCodes.PurchaseVerificationFailed, "App Store verification is not configured on this server.");
        }

        if (jws.Verify(purchaseToken) is not { } tx)
        {
            return Task.FromResult(StoreVerification.Failed("apple:bad_signature"));
        }

        string? S(string name) => tx.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (S("bundleId") != options.AppStore.BundleId || S("productId") != intent.ProductId || tx.TryGetProperty("revocationDate", out _))
        {
            return Task.FromResult(StoreVerification.Failed("apple:mismatch_or_revoked"));
        }

        // StoreKey = transactionId: the App Store REFUND/REVOKE handler voids by data.signedTransactionInfo.transactionId.
        var transactionId = S("transactionId");
        return Task.FromResult(transactionId is null
            ? StoreVerification.Failed("apple:no_transaction")
            : new StoreVerification("verified", transactionId, transactionId, Guid.TryParse(S("appAccountToken"), out var t) ? t : null, "apple:verified"));
    }

    public Task AcknowledgeAsync(PurchaseIntent intent, string purchaseToken, CancellationToken cancellationToken) => Task.CompletedTask; // the client finishes the transaction
}

internal static class StoreKeys
{
    public static string TokenHash(string purchaseToken) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(purchaseToken)));
}

/// <summary>Verifies Apple JWS (x5c chain to Apple Root CA - G3, ES256). Returns the payload, or null when it cannot be trusted.</summary>
public sealed class AppleJws(BillingOptions options, IClock clock)
{
    private const string LeafOid = "1.2.840.113635.100.6.11.1";
    private const string IntermediateOid = "1.2.840.113635.100.6.2.1";

    public bool Configured => !string.IsNullOrWhiteSpace(options.AppStore.RootCertificateBase64);

    public JsonElement? Verify(string? token)
    {
        if (!Configured || string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return null;
            }

            using var header = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(parts[0]));
            if (header.RootElement.GetProperty("alg").GetString() != "ES256")
            {
                return null;
            }

            var certs = header.RootElement.GetProperty("x5c").EnumerateArray().Select(c => X509CertificateLoader.LoadCertificate(Convert.FromBase64String(c.GetString()!))).ToList();
            if (certs.Count < 2 || certs[0].Extensions[LeafOid] is null || certs[1].Extensions[IntermediateOid] is null)
            {
                return null;
            }

            using var root = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(options.AppStore.RootCertificateBase64!));
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(root);
            chain.ChainPolicy.ExtraStore.AddRange(certs.Skip(1).ToArray());
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationTime = clock.UtcNow.UtcDateTime;
            if (!chain.Build(certs[0]))
            {
                return null;
            }

            using var key = certs[0].GetECDsaPublicKey();
            var signed = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
            if (key is null || !key.VerifyData(signed, Base64UrlEncoder.DecodeBytes(parts[2]), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            {
                return null;
            }

            using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(parts[1]));
            return payload.RootElement.Clone();
        }
        catch (Exception ex) when (ex is FormatException or JsonException or CryptographicException or KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>Authenticity of store notifications. Real: Pub/Sub OIDC for Google, Apple JWS for the App Store. Both fail closed.</summary>
public interface IStoreNotificationVerifier
{
    Task<bool> VerifyGooglePushAsync(string? authorizationHeader, CancellationToken cancellationToken);

    JsonElement? VerifyApple(string? jws);
}

public sealed class StoreNotificationVerifier(BillingOptions options, AppleJws apple) : IStoreNotificationVerifier
{
    private static readonly ConfigurationManager<OpenIdConnectConfiguration> Google = new(
        "https://accounts.google.com/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = true });

    public async Task<bool> VerifyGooglePushAsync(string? authorizationHeader, CancellationToken cancellationToken)
    {
        var g = options.GooglePlay;
        if (string.IsNullOrWhiteSpace(g.PubSubAudience) || string.IsNullOrWhiteSpace(g.PubSubServiceAccount)
            || authorizationHeader is null || !authorizationHeader.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            return false;
        }

        var config = await Google.GetConfigurationAsync(cancellationToken);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(authorizationHeader["Bearer ".Length..], new TokenValidationParameters
        {
            ValidIssuers = ["https://accounts.google.com", "accounts.google.com"],
            ValidAudience = g.PubSubAudience,
            IssuerSigningKeys = config.SigningKeys,
            ValidateLifetime = true,
        });
        return result.IsValid
            && result.Claims.TryGetValue("email", out var email) && Equals(email, g.PubSubServiceAccount)
            && result.Claims.TryGetValue("email_verified", out var verified) && verified is true or "true";
    }

    public JsonElement? VerifyApple(string? jws) => apple.Verify(jws);
}

/// <summary>Testing only: accepts a fixed Pub/Sub bearer and reads Apple JWS payloads without checking the signature.</summary>
internal sealed class TestStoreNotificationVerifier : IStoreNotificationVerifier
{
    public const string GoogleBearer = "test-pubsub-token";

    public Task<bool> VerifyGooglePushAsync(string? authorizationHeader, CancellationToken cancellationToken) =>
        Task.FromResult(authorizationHeader == $"Bearer {GoogleBearer}");

    public JsonElement? VerifyApple(string? jws)
    {
        var parts = jws?.Split('.');
        if (parts is not { Length: 3 })
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(parts[1]));
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return null;
        }
    }
}
