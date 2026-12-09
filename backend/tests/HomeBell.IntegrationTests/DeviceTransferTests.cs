using System.Text.Json;
using HomeBell.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.SignalR.Client;

namespace HomeBell.IntegrationTests;

/// <summary>Phase 6: device transfer, 30-day cooldown, cooldown overrides, limited session (ADR-0009/0010).</summary>
public sealed class DeviceTransferTests(ApiFactory factory)
{
    private const string Transfer = "/v1/auth/device-transfer";
    private const string Limited = "/v1/auth/device-conflict/limited-session";

    private HubConnection Hub(string accessToken)
    {
        var server = factory.Server;
        return new HubConnectionBuilder()
            .WithUrl($"{server.BaseAddress}hubs/guardian?access_token={Uri.EscapeDataString(accessToken)}", o =>
            {
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.WebSocketFactory = async (ctx, ct) => await server.CreateWebSocketClient().ConnectAsync(ctx.Uri, ct);
            })
            .Build();
    }

    /// <summary>Signs in on a new install; expects a device conflict and returns the client and its conflict token.</summary>
    private async Task<(ApiClient Client, string Token, JsonElement Conflict)> ConflictAsync(string phone)
    {
        var (api, verify) = await TestData.GuardianSignInAsync(factory, phone);
        Assert.Equal("device_conflict", verify["outcome"].GetString());
        var c = verify["conflict"];
        return (api, c.GetProperty("conflictToken").GetString()!, c);
    }

    [Fact]
    public async Task Transfer_revokes_the_old_device_then_cooldown_override_report_and_platform_view()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var admin = school.Admin;
        var phone = TestData.NewPhone();
        var guardianId = await TestData.PendingGuardianAsync(factory, school.TenantId, phone, "Dana Parent");
        var (oldPhone, _) = await TestData.GuardianSignInAsync(factory, phone);
        using var a = oldPhone;

        // The old phone listens on the guardian hub; only it may get session.revoked.
        var revoked = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var oldHub = Hub(oldPhone.BearerToken!);
        oldHub.On<JsonElement>("event", e =>
        {
            if (e.GetProperty("type").GetString() == "session.revoked")
            {
                revoked.TrySetResult(e);
            }
        });
        await oldHub.StartAsync();

        // New phone: conflict, then transfer.
        var (b, token, conflict) = await ConflictAsync(phone);
        using var newPhone = b;
        Assert.True(conflict.GetProperty("transfer").GetProperty("allowed").GetBoolean());
        var moved = await newPhone.PostAsync(Transfer, new { conflictToken = token });
        Assert.Equal(200, moved.Status);
        Assert.False(moved["transfer"].GetProperty("viaOverride").GetBoolean());
        Assert.Equal("Pixel 9", moved["transfer"].GetProperty("fromDevice").GetProperty("model").GetString());
        newPhone.BearerToken = moved["tokens"].GetProperty("accessToken").GetString();

        var e = await revoked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("device_transfer", e.GetProperty("data").GetProperty("reason").GetString());
        Assert.Equal(401, (await oldPhone.GetAsync("/v1/auth/me")).Status);
        Assert.Equal(200, (await newPhone.GetAsync("/v1/auth/me")).Status);

        // The conflict token is single use.
        Assert.Equal("DEVICE_CONFLICT_TOKEN_INVALID", (await newPhone.PostAsync(Transfer, new { conflictToken = token })).Code);

        var status = await newPhone.GetAsync("/v1/me/device");
        Assert.Equal(1, status["transferHistory"].GetArrayLength());
        Assert.NotEqual(JsonValueKind.Null, status["nextTransferAllowedAt"].ValueKind);

        // A third phone within 30 days: cooldown.
        var (c, token2, conflict2) = await ConflictAsync(phone);
        using var third = c;
        Assert.False(conflict2.GetProperty("transfer").GetProperty("allowed").GetBoolean());
        var denied = await third.PostAsync(Transfer, new { conflictToken = token2 });
        Assert.Equal(409, denied.Status);
        Assert.Equal("DEVICE_TRANSFER_COOLDOWN", denied.Code);

        // The school sees the transfer and grants an override (lost phone); the transfer then goes through, flagged suspicious.
        var devices = await admin.GetAsync("/v1/t/{tenantId}/guardians/{guardianId}/devices", school.P($"/guardians/{guardianId}/devices"));
        Assert.Equal(200, devices.Status);
        Assert.Equal(1, devices["transfers"].GetArrayLength());
        Assert.Equal(2, devices["remainingSchoolOverridesThisTerm"].GetInt32());
        const string overrides = "/v1/t/{tenantId}/guardians/{guardianId}/cooldown-overrides";
        Assert.Equal(400, (await admin.PostAsync(overrides, new { reasonCode = "nope", note = "x" }, school.P($"/guardians/{guardianId}/cooldown-overrides"))).Status);
        var granted = await admin.PostAsync(overrides, new { reasonCode = "lost_device", note = "Phone lost on a trip" }, school.P($"/guardians/{guardianId}/cooldown-overrides"));
        Assert.Equal(201, granted.Status);
        Assert.Equal(1, granted["remainingSchoolOverridesThisTerm"].GetInt32());

        // The denied attempt rolled back, so the third phone's token is still unspent (and the OTP send limit is 3 per 15 minutes).
        var overridden = await third.PostAsync(Transfer, new { conflictToken = token2 });
        Assert.Equal(200, overridden.Status);
        Assert.True(overridden["transfer"].GetProperty("suspicious").GetBoolean());

        // Two school overrides per guardian per term.
        Assert.Equal(201, (await admin.PostAsync(overrides, new { reasonCode = "stolen_device", note = "Second" }, school.P($"/guardians/{guardianId}/cooldown-overrides"))).Status);
        Assert.Equal("COOLDOWN_OVERRIDE_LIMIT_REACHED", (await admin.PostAsync(overrides, new { reasonCode = "lost_device", note = "Third" }, school.P($"/guardians/{guardianId}/cooldown-overrides"))).Code);

        // School report, JSON and CSV.
        const string report = "/v1/t/{tenantId}/reports/device-transfers";
        var all = await admin.GetAsync(report, school.P("/reports/device-transfers"));
        Assert.Equal(2, all["items"].GetArrayLength());
        Assert.Equal("Dana Parent", all["items"][0].GetProperty("guardianName").GetString());
        Assert.Equal(1, (await admin.GetAsync(report, school.P("/reports/device-transfers?suspiciousOnly=true")))["items"].GetArrayLength());
        var page1 = await admin.GetAsync(report, school.P("/reports/device-transfers?limit=1"));
        Assert.Equal(1, page1["items"].GetArrayLength());
        var page2 = await admin.GetAsync(report, school.P($"/reports/device-transfers?limit=1&cursor={page1["nextCursor"].GetString()}"));
        Assert.Equal(1, page2["items"].GetArrayLength());
        Assert.Equal(JsonValueKind.Null, page2["nextCursor"].ValueKind);
        Assert.NotEqual(page1["items"][0].GetProperty("transfer").GetProperty("id").GetGuid(), page2["items"][0].GetProperty("transfer").GetProperty("id").GetGuid());
        using var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", admin.BearerToken);
        using var csv = await http.GetAsync(school.P("/reports/device-transfers?format=csv"));
        Assert.Equal(200, (int)csv.StatusCode);
        var lines = (await csv.Content.ReadAsStringAsync()).Split([(char)13, (char)10], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("guardianName,at,fromDevice,toDevice,viaOverride,suspicious", lines[0]);
        Assert.Equal(3, lines.Length);

        // The school list shows the cooldown.
        var guardian = await admin.GetAsync("/v1/t/{tenantId}/guardians/{guardianId}", school.P($"/guardians/{guardianId}"));
        Assert.NotEqual(JsonValueKind.Null, guardian["nextTransferAllowedAt"].ValueKind);
        Assert.Equal(1, guardian["suspiciousTransfersLast30Days"].GetInt32());

        // Platform: cross-tenant view and an override without the per-term limit.
        var (platform, _) = await PlatformTestData.SuperAdminAsync(factory);
        using var p = platform;
        var list = await platform.GetAsync("/v1/platform/device-transfers", $"/v1/platform/device-transfers?suspiciousOnly=true&tenantId={school.TenantId}");
        Assert.Equal(200, list.Status);
        var row = Assert.Single(list["items"].EnumerateArray());
        Assert.Equal(school.TenantId, Assert.Single(row.GetProperty("tenants").EnumerateArray()).GetProperty("tenantId").GetGuid());
        var userId = row.GetProperty("userId").GetGuid();

        // Platform paging is done in the database: two transfers, one per page.
        var p1 = await platform.GetAsync("/v1/platform/device-transfers", $"/v1/platform/device-transfers?tenantId={school.TenantId}&limit=1");
        Assert.Equal(1, p1["items"].GetArrayLength());
        var p2 = await platform.GetAsync("/v1/platform/device-transfers", $"/v1/platform/device-transfers?tenantId={school.TenantId}&limit=1&cursor={p1["nextCursor"].GetString()}");
        Assert.Equal(1, p2["items"].GetArrayLength());
        Assert.Equal(JsonValueKind.Null, p2["nextCursor"].ValueKind);
        var tu = (await platform.GetAsync("/v1/platform/tenants/{tenantId}/usage", $"/v1/platform/tenants/{school.TenantId}/usage"))["deviceTransfers"];
        Assert.Equal(2, tu.GetProperty("last30Days").GetInt32());
        Assert.Equal(1, tu.GetProperty("suspiciousLast30Days").GetInt32());
        var support = await platform.PostAsync("/v1/platform/accounts/{userId}/cooldown-overrides", new { reasonCode = "lost_device", note = "Ticket 42" },
            $"/v1/platform/accounts/{userId}/cooldown-overrides");
        Assert.Equal(201, support.Status);
        Assert.Equal("support", support["grantedBy"].GetProperty("type").GetString());
    }

    [Fact]
    public async Task Concurrent_school_overrides_never_exceed_the_term_limit()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var admin = school.Admin;
        var guardianId = await TestData.PendingGuardianAsync(factory, school.TenantId, TestData.NewPhone(), "Race Parent");
        var path = school.P($"/guardians/{guardianId}/cooldown-overrides");
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            admin.PostAsync("/v1/t/{tenantId}/guardians/{guardianId}/cooldown-overrides", new { reasonCode = "lost_device", note = $"Race {i}" }, path)));
        Assert.Equal(2, results.Count(r => r.Status == 201));
        Assert.All(results.Where(r => r.Status != 201), r => Assert.Equal("COOLDOWN_OVERRIDE_LIMIT_REACHED", r.Code));
    }

    [Fact]
    public async Task Limited_session_is_purchase_only_and_keeps_the_old_device()
    {
        var phone = TestData.NewPhone();
        await TestData.PendingGuardianAsync(factory, TestData.Greenfield, phone);
        var (first, _) = await TestData.GuardianSignInAsync(factory, phone);
        using var a = first;

        var (b, token, _) = await ConflictAsync(phone);
        using var second = b;
        // Bound to the install that received it.
        using var other = factory.Api();
        other.DeviceId = Guid.NewGuid();
        Assert.Equal("DEVICE_CONFLICT_TOKEN_INVALID", (await other.PostAsync(Limited, new { conflictToken = token })).Code);

        var tokens = await second.PostAsync(Limited, new { conflictToken = token });
        Assert.Equal(200, tokens.Status);
        second.BearerToken = tokens["accessToken"].GetString();
        var me = await second.GetAsync("/v1/auth/me");
        Assert.Equal("guardian.license_purchase", me["session"].GetProperty("scope").GetString());
        Assert.Equal(200, (await second.GetAsync("/v1/me/profile")).Status);
        Assert.Equal(403, (await second.SendAsync(HttpMethod.Patch, "/v1/me/profile", "/v1/me/profile", new { fullName = "Someone Else" }, null)).Status);
        // Purchase-only: the full guardian APIs are closed.
        Assert.Equal(403, (await second.GetAsync("/v1/me/children")).Status);
        Assert.Equal(200, (await first.GetAsync("/v1/me/children")).Status);
        Assert.Equal("DEVICE_CONFLICT_TOKEN_INVALID", (await second.PostAsync(Limited, new { conflictToken = token })).Code);
    }
}
