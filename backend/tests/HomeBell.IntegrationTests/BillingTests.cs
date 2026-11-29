using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.IntegrationTests.Infrastructure;
using HomeBell.Modules.Billing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HomeBell.IntegrationTests;

/// <summary>Phase 5: store purchases of additional-guardian seats (fake store in Testing) and store refund webhooks (ADR-0005).</summary>
public sealed class BillingTests(ApiFactory factory)
{
    private const string Purchases = "/v1/me/license-purchases";
    private const string Complete = "/v1/me/license-purchases/{intentId}/complete";

    private async Task<(TestSchool School, ApiClient Primary, Guid StudentId, Guid ClassId)> SetupAsync()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        var phone = TestData.NewPhone();
        var classId = await SchoolTestData.ClassAsync(school);
        var student = (await SchoolTestData.StudentAsync(school, classId, "Amira", phone)).GetProperty("id").GetGuid();
        var (primary, verify) = await TestData.GuardianSignInAsync(factory, phone);
        Assert.Equal("authenticated", verify["outcome"].GetString());
        return (school, primary, student, classId);
    }

    private static Task<ApiResponse> IntentAsync(ApiClient api, TestSchool school, string provider) =>
        api.PostAsync(Purchases, new { tenantId = school.TenantId, provider }, headers: PlatformTestData.Idem());

    private static Task<ApiResponse> CompleteAsync(ApiClient api, Guid intentId, string token, string productId = "guardian_seat_term") =>
        api.PostAsync(Complete, new { purchaseToken = token, productId }, $"/v1/me/license-purchases/{intentId}/complete", PlatformTestData.Idem());

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string B64Url(object o) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(o)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Unsigned JWS-shaped string; the Testing verifier reads the payload without the signature check.</summary>
    private static string Jws(object payload) => $"{B64Url(new { alg = "ES256" })}.{B64Url(payload)}.c2ln";

    private async Task<string> SeatStateAsync(ApiClient api, TestSchool school, Guid seatId)
    {
        var seats = await api.GetAsync("/v1/me/license-seats", $"/v1/me/license-seats?tenantId={school.TenantId}");
        Assert.Equal(200, seats.Status);
        return seats["items"].EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == seatId).GetProperty("state").GetString()!;
    }

    [Fact]
    public async Task Google_purchase_pending_invalid_foreign_verified_replay_and_voided_webhook()
    {
        var (school, primary, studentId, classId) = await SetupAsync();
        using var admin = school.Admin;
        using var _ = primary;

        Assert.Equal(400, (await IntentAsync(primary, school, "paypal")).Status);
        var intent = await IntentAsync(primary, school, "google_play");
        Assert.Equal(201, intent.Status);
        var intentId = intent["intentId"].GetGuid();
        Assert.Equal("guardian_seat_term", intent["productId"].GetString());
        Assert.Equal(intentId.ToString("N"), intent["obfuscatedProfileId"].GetString());
        Assert.False(string.IsNullOrEmpty(intent["obfuscatedAccountId"].GetString()));

        // Store simulator outcomes.
        Assert.Equal(400, (await CompleteAsync(primary, intentId, "tok-ok", "other_product")).Status);
        var pending = await CompleteAsync(primary, intentId, "pending-1");
        Assert.Equal(200, pending.Status);
        Assert.Equal("pending", pending["state"].GetString());
        Assert.Equal("PURCHASE_VERIFICATION_FAILED", (await CompleteAsync(primary, intentId, "invalid-1")).Code);
        Assert.Equal("PURCHASE_VERIFICATION_FAILED", (await CompleteAsync(primary, intentId, "foreign-1")).Code);

        // A pending purchase outlives the 30-minute intent window.
        await using (var conn = new NpgsqlConnection(factory.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"UPDATE billing.purchase_intent SET expires_at = now() - interval '1 hour' WHERE id = '{intentId}'", conn);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        var token = $"play-{Guid.NewGuid():N}";
        var done = await CompleteAsync(primary, intentId, token);
        Assert.Equal(200, done.Status);
        Assert.Equal("verified", done["state"].GetString());
        var seatId = done["seat"].GetProperty("id").GetGuid();
        Assert.Equal("purchase", done["seat"].GetProperty("source").GetString());
        Assert.Equal("available", await SeatStateAsync(primary, school, seatId));

        // The intent is spent, and the same store purchase cannot be replayed on a new intent.
        var again = await CompleteAsync(primary, intentId, token);
        Assert.Equal("PURCHASE_ALREADY_PROCESSED", again.Code);
        var second = await IntentAsync(primary, school, "google_play");
        Assert.Equal("PURCHASE_ALREADY_PROCESSED", (await CompleteAsync(primary, second["intentId"].GetGuid(), token)).Code);

        // Other guardians cannot see the intent.
        var otherPhone = TestData.NewPhone();
        await SchoolTestData.StudentAsync(school, classId, "Basil", otherPhone);
        var (stranger, _) = await TestData.GuardianSignInAsync(factory, otherPhone);
        using (stranger)
        {
            Assert.Equal(404, (await CompleteAsync(stranger, intentId, $"x-{Guid.NewGuid():N}")).Status);
        }

        // Assign the purchased seat to an invited delegate.
        var invited = await primary.PostAsync("/v1/me/guardian-invitations", new
        {
            tenantId = school.TenantId, seatId, fullName = "Omar Driver", phone = TestData.NewPhone(), relationship = "driver", studentIds = new[] { studentId },
            validity = new { mode = "permanent" },
        }, headers: PlatformTestData.Idem());
        Assert.Equal(201, invited.Status);
        var delegateId = invited["guardian"].GetProperty("guardianId").GetGuid();

        // Play RTDN: unauthenticated pushes are refused; a voided purchase voids the seat and ends the delegate.
        using var store = factory.Api();
        var data = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new { version = "1.0", voidedPurchaseNotification = new { purchaseToken = token, orderId = "GPA.1", productType = 2 } }));
        var push = new { message = new { data, messageId = "m-1", publishTime = DateTimeOffset.UtcNow }, subscription = "projects/p/subscriptions/s" };
        Assert.Equal(401, (await store.PostAsync("/v1/webhooks/google-play", push)).Status);
        store.BearerToken = "test-pubsub-token";
        Assert.Equal(204, (await store.PostAsync("/v1/webhooks/google-play", push)).Status);
        Assert.Equal("voided", await SeatStateAsync(primary, school, seatId));
        var delegates = await primary.GetAsync("/v1/me/guardians", $"/v1/me/guardians?tenantId={school.TenantId}");
        Assert.Equal("expired", delegates["items"].EnumerateArray().Single(x => x.GetProperty("guardianId").GetGuid() == delegateId).GetProperty("state").GetString());

        // Replays and unrelated or unreadable messages are acknowledged no-ops.
        Assert.Equal(204, (await store.PostAsync("/v1/webhooks/google-play", push)).Status);
        Assert.Equal(204, (await store.PostAsync("/v1/webhooks/google-play", new { message = new { data = "not-base64!", messageId = "m-2" } })).Status);
        Assert.Equal("voided", await SeatStateAsync(primary, school, seatId));
    }

    [Fact]
    public async Task Primary_buys_a_seat_from_a_limited_device_conflict_session()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var admin = school.Admin;
        var phone = TestData.NewPhone();
        await SchoolTestData.StudentAsync(school, await SchoolTestData.ClassAsync(school), "Amira", phone);
        var (first, _) = await TestData.GuardianSignInAsync(factory, phone);
        using var a = first;

        // Same account on a second phone: device conflict, then a purchase-only session (ADR-0009).
        var (second, verify) = await TestData.GuardianSignInAsync(factory, phone);
        using var b = second;
        Assert.Equal("device_conflict", verify["outcome"].GetString());
        var limited = await second.PostAsync("/v1/auth/device-conflict/limited-session", new { conflictToken = verify["conflict"].GetProperty("conflictToken").GetString() });
        Assert.Equal(200, limited.Status);
        second.BearerToken = limited["accessToken"].GetString();
        Assert.Equal(403, (await second.GetAsync("/v1/me/children")).Status);

        var intent = await IntentAsync(second, school, "google_play");
        Assert.Equal(201, intent.Status);
        var done = await CompleteAsync(second, intent["intentId"].GetGuid(), $"play-{Guid.NewGuid():N}");
        Assert.Equal("verified", done["state"].GetString());
        var seatId = done["seat"].GetProperty("id").GetGuid();

        // The seat belongs to the account: the first (still active) device sees it.
        Assert.Equal("available", await SeatStateAsync(first, school, seatId));
    }

    [Fact]
    public async Task Expired_open_intent_is_refused_and_real_verifiers_fail_closed_without_configuration()
    {
        var (school, primary, _, _) = await SetupAsync();
        using var admin = school.Admin;
        using var __ = primary;
        var intentId = (await IntentAsync(primary, school, "google_play"))["intentId"].GetGuid();
        await using (var conn = new NpgsqlConnection(factory.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"UPDATE billing.purchase_intent SET expires_at = now() - interval '1 minute' WHERE id = '{intentId}'", conn);
            await cmd.ExecuteNonQueryAsync();
        }

        Assert.Equal(410, (await CompleteAsync(primary, intentId, $"play-{Guid.NewGuid():N}")).Status);

        // Unconfigured production verifiers accept nothing.
        var empty = new BillingOptions();
        var verifier = new StoreNotificationVerifier(empty, new AppleJws(empty, factory.Services.GetRequiredService<IClock>()));
        Assert.False(await verifier.VerifyGooglePushAsync("Bearer test-pubsub-token", default));
        Assert.Null(verifier.VerifyApple(Jws(new { notificationType = "REFUND" })));
    }

    [Fact]
    public async Task Apple_purchase_and_refund_notification()
    {
        var (school, primary, _, _) = await SetupAsync();
        using var admin = school.Admin;
        using var __ = primary;

        var intent = await IntentAsync(primary, school, "apple_app_store");
        Assert.Equal(201, intent.Status);
        var intentId = intent["intentId"].GetGuid();
        Assert.Equal(intentId, intent["appAccountToken"].GetGuid());
        var token = $"apple-{Guid.NewGuid():N}";
        var done = await CompleteAsync(primary, intentId, token);
        Assert.Equal("verified", done["state"].GetString());
        var seatId = done["seat"].GetProperty("id").GetGuid();

        using var store = factory.Api();
        Assert.Equal(400, (await store.PostAsync("/v1/webhooks/app-store", new { signedPayload = "garbage" })).Status);
        Assert.Equal(200, (await store.PostAsync("/v1/webhooks/app-store", new { signedPayload = Jws(new { notificationType = "DID_RENEW", data = new { } }) })).Status);
        Assert.Equal("available", await SeatStateAsync(primary, school, seatId));

        var refund = new { signedPayload = Jws(new { notificationType = "REFUND", data = new { signedTransactionInfo = Jws(new { transactionId = Hash(token) }) } }) };
        Assert.Equal(200, (await store.PostAsync("/v1/webhooks/app-store", refund)).Status);
        Assert.Equal("voided", await SeatStateAsync(primary, school, seatId));
        Assert.Equal(200, (await store.PostAsync("/v1/webhooks/app-store", refund)).Status);
    }
}
