using System.Text.Json;
using System.Text.Json.Nodes;
using HomeBell.IntegrationTests.Infrastructure;
using HomeBell.Modules.Guardians.Infrastructure;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HomeBell.IntegrationTests;

/// <summary>Phase 5: seats, school grants, additional-guardian invitations, redemption, validity modes (ADR-0005, ADR-0011).</summary>
public sealed class LicensingTests(ApiFactory factory)
{
    private const string Invite = "/v1/me/guardian-invitations";
    private const string Lookup = "/v1/invitations/lookup";

    private sealed record School(TestSchool Value, Guid StudentId, Guid OtherStudentId, Guid PrimaryGuardianId, ApiClient Primary, string PrimaryPhone);

    private async Task<School> SetupAsync()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using (var http = factory.CreateClient())
        {
            http.DefaultRequestHeaders.Authorization = new("Bearer", school.Admin.BearerToken);
            var s = JsonNode.Parse(await (await http.GetAsync(school.P("/settings"))).Content.ReadAsStringAsync())!;
            s["dismissal"]!["windows"] = new JsonArray(Enumerable.Range(1, 7).Select(d => (JsonNode)new JsonObject { ["dayOfWeek"] = d, ["opensAt"] = "00:00", ["closesAt"] = "23:59" }).ToArray());
            s["dismissal"]!["sentOutStepEnabled"] = false;
            s["dismissal"]!["timeouts"]!["endOfDayTime"] = "23:59";
            Assert.Equal(200, (await school.Admin.SendAsync(HttpMethod.Put, "/v1/t/{tenantId}/settings", school.P("/settings"), s, null)).Status);
        }

        var phone = TestData.NewPhone();
        var classId = await SchoolTestData.ClassAsync(school);
        var student = (await SchoolTestData.StudentAsync(school, classId, "Amira", phone)).GetProperty("id").GetGuid();
        var other = (await SchoolTestData.StudentAsync(school, classId, "Basil", TestData.NewPhone())).GetProperty("id").GetGuid();
        var guardians = await school.Admin.GetAsync("/v1/t/{tenantId}/guardians", school.P($"/guardians?studentId={student}"));
        var primaryId = guardians["items"][0].GetProperty("id").GetGuid();
        var (primary, verify) = await TestData.GuardianSignInAsync(factory, phone);
        Assert.Equal("authenticated", verify["outcome"].GetString());
        return new School(school, student, other, primaryId, primary, phone);
    }

    private static Task<ApiResponse> InviteAsync(School s, Guid seatId, string phone, object validity, Guid? student = null, string name = "Omar Driver") =>
        s.Primary.PostAsync(Invite, new { tenantId = s.Value.TenantId, seatId, fullName = name, phone, relationship = "driver", studentIds = new[] { student ?? s.StudentId }, validity },
            headers: PlatformTestData.Idem());

    /// <summary>Delegate side: lookup, OTP to the invited number, redeem. Returns the signed-in delegate client.</summary>
    private async Task<(ApiClient Client, ApiResponse Redeemed)> RedeemAsync(string code, string phone)
    {
        var api = factory.Api();
        api.DeviceId = Guid.NewGuid();
        var preview = await api.PostAsync(Lookup, new { code });
        Assert.Equal(200, preview.Status);
        var id = preview["invitationId"].GetGuid();
        var ch = await api.PostAsync("/v1/invitations/{invitationId}/otp", new { code, phone }, $"/v1/invitations/{id}/otp");
        Assert.Equal(202, ch.Status);
        var redeemed = await api.PostAsync("/v1/invitations/{invitationId}/redeem",
            new { challengeId = ch["challengeId"].GetGuid(), otpCode = "000000", device = TestData.Device(), fullName = "Omar Driver" }, $"/v1/invitations/{id}/redeem",
            headers: PlatformTestData.Idem());
        Assert.Equal(200, redeemed.Status);
        Assert.Equal("authenticated", redeemed["outcome"].GetString());
        api.BearerToken = redeemed["tokens"].GetProperty("accessToken").GetString();
        return (api, redeemed);
    }

    /// <summary>Guardian hub connection that collects guardian.access.changed events.</summary>
    private async Task<(HubConnection Hub, TaskCompletionSource<JsonElement> Changed)> AccessEventsAsync(string accessToken)
    {
        var server = factory.Server;
        var hub = new HubConnectionBuilder()
            .WithUrl($"{server.BaseAddress}hubs/guardian?access_token={Uri.EscapeDataString(accessToken)}", o =>
            {
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.WebSocketFactory = async (ctx, ct) => await server.CreateWebSocketClient().ConnectAsync(ctx.Uri, ct);
            })
            .Build();
        var changed = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("event", e =>
        {
            if (e.GetProperty("type").GetString() == "guardian.access.changed")
            {
                changed.TrySetResult(e);
            }
        });
        await hub.StartAsync();
        return (hub, changed);
    }

    private async Task<JsonElement> DelegateAsync(School s, Guid guardianId)
    {
        var list = await s.Primary.GetAsync("/v1/me/guardians", $"/v1/me/guardians?tenantId={s.Value.TenantId}");
        Assert.Equal(200, list.Status);
        return list["items"].EnumerateArray().Single(x => x.GetProperty("guardianId").GetGuid() == guardianId);
    }

    private async Task<JsonElement> SeatAsync(School s, Guid seatId)
    {
        var seats = await s.Primary.GetAsync("/v1/me/license-seats", $"/v1/me/license-seats?tenantId={s.Value.TenantId}");
        Assert.Equal(200, seats.Status);
        return seats["items"].EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == seatId);
    }

    [Fact]
    public async Task Limited_session_on_a_second_phone_can_choose_a_child_and_invite()
    {
        var s = await SetupAsync();
        using var admin = s.Value.Admin;
        using var primary = s.Primary;
        var granted = await admin.PostAsync("/v1/t/{tenantId}/license-seats/grants", new { primaryGuardianId = s.PrimaryGuardianId, count = 1, note = "Driver" },
            s.Value.P("/license-seats/grants"), PlatformTestData.Idem());
        var seatId = granted["items"][0].GetProperty("id").GetGuid();

        var (second, verify) = await TestData.GuardianSignInAsync(factory, s.PrimaryPhone);
        using var b = second;
        Assert.Equal("device_conflict", verify["outcome"].GetString());
        var tokens = await second.PostAsync("/v1/auth/device-conflict/limited-session", new { conflictToken = verify["conflict"].GetProperty("conflictToken").GetString() });
        Assert.Equal(200, tokens.Status);
        second.BearerToken = tokens["accessToken"].GetString();

        var options = await second.GetAsync("/v1/me/invitation-options");
        Assert.Equal(200, options.Status);
        var mine = options["schools"].EnumerateArray().Single();
        Assert.Equal(s.Value.TenantId, mine.GetProperty("tenantId").GetGuid());
        Assert.True(mine.GetProperty("canPurchaseSeats").GetBoolean());
        var child = mine.GetProperty("children").EnumerateArray().Single(); // never another family's child
        Assert.Equal(s.StudentId, child.GetProperty("studentId").GetGuid());

        // The invitation still names its children explicitly.
        var body = new { tenantId = s.Value.TenantId, seatId, fullName = "Omar Driver", phone = TestData.NewPhone(), relationship = "driver", studentIds = Array.Empty<Guid>(), validity = new { mode = "permanent" } };
        Assert.Equal(400, (await second.PostAsync(Invite, body, headers: PlatformTestData.Idem())).Status);
        var invited = await InviteAsync(s with { Primary = second }, seatId, TestData.NewPhone(), new { mode = "permanent" });
        Assert.Equal(201, invited.Status);
        // Blocked owners have no school to invite for.
        Assert.Equal(200, (await admin.PostAsync("/v1/t/{tenantId}/guardians/{guardianId}/block", new { reason = "test" }, s.Value.P($"/guardians/{s.PrimaryGuardianId}/block"))).Status);
        var after = await second.GetAsync("/v1/me/invitation-options");
        Assert.True(after.Status != 200 || after["schools"].GetArrayLength() == 0);
    }

    [Fact]
    public async Task Revoking_a_delegate_sends_access_changed_to_their_device()
    {
        var s = await SetupAsync();
        using var admin = s.Value.Admin;
        using var primary = s.Primary;
        var granted = await admin.PostAsync("/v1/t/{tenantId}/license-seats/grants", new { primaryGuardianId = s.PrimaryGuardianId, count = 1, note = "Driver" },
            s.Value.P("/license-seats/grants"), PlatformTestData.Idem());
        var seatId = granted["items"][0].GetProperty("id").GetGuid();
        var phone = TestData.NewPhone();
        var invited = await InviteAsync(s, seatId, phone, new { mode = "permanent" });
        var delegateId = invited["guardian"].GetProperty("guardianId").GetGuid();
        var (delegateClient, _) = await RedeemAsync(invited["code"].GetString()!, phone);
        using var d = delegateClient;

        var (events, accessChanged) = await AccessEventsAsync(delegateClient.BearerToken!);
        await using var _hub = events;
        Assert.Equal(200, (await primary.PostAsync("/v1/me/guardians/{guardianId}/revoke", null, $"/v1/me/guardians/{delegateId}/revoke")).Status);

        var e = await accessChanged.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(s.Value.TenantId, e.GetProperty("tenantId").GetGuid());
        var data = e.GetProperty("data");
        Assert.Equal(delegateId, data.GetProperty("guardianId").GetGuid());
        Assert.Equal("revoked", data.GetProperty("state").GetString());
        Assert.Equal("revoked_by_primary", data.GetProperty("reasonCode").GetString());
    }

    [Fact]
    public async Task School_grant_invite_redeem_one_time_expiry_reassign_revoke_and_resend()
    {
        var s = await SetupAsync();
        using var admin = s.Value.Admin;
        using var primary = s.Primary;

        // School grants two seats to the primary guardian.
        const string grants = "/v1/t/{tenantId}/license-seats/grants";
        Assert.Equal(400, (await admin.PostAsync(grants, new { primaryGuardianId = s.PrimaryGuardianId, count = 2 }, s.Value.P("/license-seats/grants"), PlatformTestData.Idem())).Status);
        var granted = await admin.PostAsync(grants, new { primaryGuardianId = s.PrimaryGuardianId, count = 2, note = "Bus driver programme" }, s.Value.P("/license-seats/grants"), PlatformTestData.Idem());
        Assert.Equal(201, granted.Status);
        var seats = granted["items"].EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(2, seats.Count);
        Assert.All(granted["items"].EnumerateArray(), x => Assert.Equal("school_grant", x.GetProperty("source").GetString()));
        Assert.Equal("available", (await SeatAsync(s, seats[0])).GetProperty("state").GetString());
        var (platform, _) = await PlatformTestData.SuperAdminAsync(factory);
        using (platform)
        {
            var gu = (await platform.GetAsync("/v1/platform/tenants/{tenantId}/usage", $"/v1/platform/tenants/{s.Value.TenantId}/usage"))["guardians"];
            Assert.Equal(2, gu.GetProperty("seatsAvailable").GetInt32());
            Assert.Equal(0, gu.GetProperty("seatsAssigned").GetInt32());
        }

        // Invitation rules.
        var driverPhone = TestData.NewPhone();
        Assert.Equal("GUARDIAN_PHONE_IN_USE", (await InviteAsync(s, seats[0], s.PrimaryPhone, new { mode = "permanent" })).Code);
        Assert.Equal("GUARDIAN_NOT_LINKED", (await InviteAsync(s, seats[0], driverPhone, new { mode = "permanent" }, s.OtherStudentId)).Code);
        Assert.Equal("INVALID_VALIDITY_WINDOW", (await InviteAsync(s, seats[0], driverPhone, new { mode = "temporary" })).Code);
        Assert.Equal("INVALID_VALIDITY_WINDOW", (await InviteAsync(s, seats[0], driverPhone, new { mode = "valid_until_date", validUntil = "2020-01-01" })).Code);

        var invited = await InviteAsync(s, seats[0], driverPhone, new { mode = "one_time" });
        Assert.Equal(201, invited.Status);
        var code = invited["code"].GetString()!;
        Assert.Equal(10, code.Length);
        Assert.EndsWith(code, invited["deepLink"].GetString());
        var delegateId = invited["guardian"].GetProperty("guardianId").GetGuid();
        Assert.Equal("pending_activation", invited["guardian"].GetProperty("state").GetString());
        Assert.Equal("NO_AVAILABLE_SEAT", (await InviteAsync(s, seats[0], TestData.NewPhone(), new { mode = "permanent" })).Code);
        var stored = (string?)await factory.ScalarAsAppAsync($"SELECT code_hash FROM guardians.guardian_invitation WHERE guardian_id = '{delegateId}'", s.Value.TenantId.ToString());
        Assert.NotNull(stored);
        Assert.DoesNotContain(code, stored);

        // Delegate: lookup is case-insensitive and accepts a hyphen; OTP only to the invited number.
        using var probe = factory.Api();
        probe.DeviceId = Guid.NewGuid();
        Assert.Equal("INVITATION_NOT_FOUND", (await probe.PostAsync(Lookup, new { code = "0000000000" })).Code);
        var preview = await probe.PostAsync(Lookup, new { code = $"{code[..5].ToLowerInvariant()}-{code[5..]}" });
        Assert.Equal(200, preview.Status);
        Assert.Equal("Amira", Assert.Single(preview["studentFirstNames"].EnumerateArray()).GetString());
        Assert.Equal("one_time", preview["validity"].GetProperty("mode").GetString());
        var invitationId = preview["invitationId"].GetGuid();
        Assert.Equal("INVITATION_PHONE_MISMATCH", (await probe.PostAsync("/v1/invitations/{invitationId}/otp", new { code, phone = TestData.NewPhone() }, $"/v1/invitations/{invitationId}/otp")).Code);
        var ch = await probe.PostAsync("/v1/invitations/{invitationId}/otp", new { code, phone = driverPhone }, $"/v1/invitations/{invitationId}/otp");
        Assert.Equal("invitation_redeem", ch["purpose"].GetString());
        // An invitation OTP is not a login OTP.
        Assert.Equal("OTP_CHALLENGE_NOT_FOUND", (await probe.PostAsync("/v1/auth/otp/verify", new { challengeId = ch["challengeId"].GetGuid(), code = "000000", device = TestData.Device() })).Code);
        Assert.Equal("OTP_INVALID", (await probe.PostAsync("/v1/invitations/{invitationId}/redeem",
            new { challengeId = ch["challengeId"].GetGuid(), otpCode = "123123", device = TestData.Device() }, $"/v1/invitations/{invitationId}/redeem")).Code);
        var redeemed = await probe.PostAsync("/v1/invitations/{invitationId}/redeem",
            new { challengeId = ch["challengeId"].GetGuid(), otpCode = "000000", device = TestData.Device(), fullName = "Omar Driver" }, $"/v1/invitations/{invitationId}/redeem");
        Assert.Equal(200, redeemed.Status);
        Assert.Equal("authenticated", redeemed["outcome"].GetString());
        Assert.Equal(delegateId, Assert.Single(redeemed["activatedProfiles"].EnumerateArray()).GetProperty("guardianId").GetGuid());
        probe.BearerToken = redeemed["tokens"].GetProperty("accessToken").GetString();
        Assert.Equal("INVITATION_ALREADY_USED", (await probe.PostAsync("/v1/invitations/{invitationId}/redeem",
            new { challengeId = ch["challengeId"].GetGuid(), otpCode = "000000", device = TestData.Device() }, $"/v1/invitations/{invitationId}/redeem")).Code);

        var view = await DelegateAsync(s, delegateId);
        Assert.Equal("active", view.GetProperty("state").GetString());
        Assert.Equal("redeemed", view.GetProperty("invitation").GetProperty("state").GetString());
        Assert.NotEqual(JsonValueKind.Null, view.GetProperty("validity").GetProperty("validUntil").ValueKind);

        // one_time: the first acknowledged pickup ends access and returns the seat.
        Assert.Equal(JsonValueKind.Null, view.GetProperty("lastPickupAt").ValueKind);
        var (events, accessChanged) = await AccessEventsAsync(probe.BearerToken!);
        await using var _hub = events;
        var created = await probe.PostAsync("/v1/me/pickup-requests", new { tenantId = s.Value.TenantId, studentIds = new[] { s.StudentId } }, headers: PlatformTestData.Idem());
        Assert.Equal(201, created.Status);
        var requestId = created["created"][0].GetProperty("id").GetGuid();
        var ack = await probe.PostAsync("/v1/me/pickup-requests/{requestId}/acknowledge", null, $"/v1/me/pickup-requests/{requestId}/acknowledge", PlatformTestData.Idem());
        Assert.Equal(200, ack.Status);
        var expired = await DelegateAsync(s, delegateId);
        Assert.Equal("expired", expired.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.String, expired.GetProperty("lastPickupAt").ValueKind);
        var pushed = (await accessChanged.Task.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("data");
        Assert.Equal(delegateId, pushed.GetProperty("guardianId").GetGuid());
        Assert.Equal("expired", pushed.GetProperty("state").GetString());
        Assert.Equal("one_time_used", pushed.GetProperty("reasonCode").GetString());
        var seat = await SeatAsync(s, seats[0]);
        Assert.Equal("available", seat.GetProperty("state").GetString());
        Assert.Equal(1, seat.GetProperty("reassignmentsUsed").GetInt32());

        // The seat is reused for a new delegate; revoking returns it again.
        var second = await InviteAsync(s, seats[0], TestData.NewPhone(), new { mode = "temporary", durationDays = 7 }, name: "Nadia Nanny");
        Assert.Equal(201, second.Status);
        var secondId = second["guardian"].GetProperty("guardianId").GetGuid();
        Assert.Equal(2, (await SeatAsync(s, seats[0])).GetProperty("reassignmentsUsed").GetInt32());
        var revoked = await primary.PostAsync("/v1/me/guardians/{guardianId}/revoke", null, $"/v1/me/guardians/{secondId}/revoke");
        Assert.Equal("revoked", revoked["state"].GetString());
        Assert.Equal("revoked", revoked["invitation"].GetProperty("state").GetString());
        Assert.Equal("available", (await SeatAsync(s, seats[0])).GetProperty("state").GetString());
        Assert.Equal(409, (await primary.PostAsync("/v1/me/guardians/{guardianId}/revoke", null, $"/v1/me/guardians/{secondId}/revoke")).Status);
        Assert.Equal(409, (await primary.PostAsync("/v1/me/guardians/{guardianId}/invitation/resend", null, $"/v1/me/guardians/{secondId}/invitation/resend")).Status);
        Assert.Equal(404, (await probe.PostAsync("/v1/me/guardians/{guardianId}/revoke", null, $"/v1/me/guardians/{secondId}/revoke")).Status);

        // PATCH and resend on a pending delegate (second seat).
        var thirdPhone = TestData.NewPhone();
        var third = await InviteAsync(s, seats[1], thirdPhone, new { mode = "permanent" }, name: "Gran Ola");
        var thirdId = third["guardian"].GetProperty("guardianId").GetGuid();
        const string patch = "/v1/me/guardians/{guardianId}";
        var patched = await primary.SendAsync(HttpMethod.Patch, patch, $"/v1/me/guardians/{thirdId}", new { validity = new { mode = "temporary", durationDays = 3 } }, null);
        Assert.Equal(200, patched.Status);
        Assert.Equal("temporary", patched["validity"].GetProperty("mode").GetString());
        Assert.Equal("GUARDIAN_NOT_LINKED", (await primary.SendAsync(HttpMethod.Patch, patch, $"/v1/me/guardians/{thirdId}", new { studentIds = new[] { s.OtherStudentId } }, null)).Code);
        var resent = await primary.PostAsync("/v1/me/guardians/{guardianId}/invitation/resend", null, $"/v1/me/guardians/{thirdId}/invitation/resend");
        Assert.Equal(200, resent.Status);
        Assert.NotEqual(third["code"].GetString(), resent["code"].GetString());
        Assert.Equal("INVITATION_NOT_FOUND", (await probe.PostAsync(Lookup, new { code = third["code"].GetString() })).Code);

        // Time-based expiry: redeem, move the end into the past, sweep.
        var (gran, _) = await RedeemAsync(resent["code"].GetString()!, thirdPhone);
        using var g = gran;
        Assert.Equal("active", (await DelegateAsync(s, thirdId)).GetProperty("state").GetString());
        await using (var conn = new NpgsqlConnection(factory.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"UPDATE guardians.guardian SET valid_until = now() - interval '1 minute' WHERE id = '{thirdId}'", conn);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        // Before the sweep the access check already treats it as expired.
        var children = await gran.GetAsync("/v1/me/children");
        Assert.Equal("GUARDIAN_ACCESS_EXPIRED", children["items"][0].GetProperty("pickup").GetProperty("reasonCode").GetString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IGuardianExpirySweep>().SweepAsync(CancellationToken.None) >= 1);
        }

        Assert.Equal("expired", (await DelegateAsync(s, thirdId)).GetProperty("state").GetString());
        Assert.Equal("available", (await SeatAsync(s, seats[1])).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Only_primary_guardians_manage_seats_and_grants_need_a_primary()
    {
        var s = await SetupAsync();
        using var admin = s.Value.Admin;
        using var primary = s.Primary;
        var granted = await admin.PostAsync("/v1/t/{tenantId}/license-seats/grants", new { primaryGuardianId = s.PrimaryGuardianId, count = 1, note = "Pilot" },
            s.Value.P("/license-seats/grants"), PlatformTestData.Idem());
        var seatId = granted["items"][0].GetProperty("id").GetGuid();
        var phone = TestData.NewPhone();
        var invited = await InviteAsync(s, seatId, phone, new { mode = "permanent" });
        var (delegateClient, _) = await RedeemAsync(invited["code"].GetString()!, phone);
        using var d = delegateClient;
        var delegateId = invited["guardian"].GetProperty("guardianId").GetGuid();

        // A delegate is not a primary: cannot invite, and the school cannot grant seats to it.
        Assert.Equal(403, (await d.PostAsync(Invite, new { tenantId = s.Value.TenantId, seatId, fullName = "X", phone = TestData.NewPhone(), relationship = "other",
            studentIds = new[] { s.StudentId }, validity = new { mode = "permanent" } }, headers: PlatformTestData.Idem())).Status);
        Assert.Empty((await d.GetAsync("/v1/me/license-seats"))["items"].EnumerateArray());
        Assert.Equal(403, (await admin.PostAsync("/v1/t/{tenantId}/license-seats/grants", new { primaryGuardianId = delegateId, count = 1, note = "x" },
            s.Value.P("/license-seats/grants"), PlatformTestData.Idem())).Status);

        // Login never activates delegates; the delegate's own profile list shows the additional profile.
        var me = await d.GetAsync("/v1/auth/me");
        Assert.Contains(me["guardianProfiles"].EnumerateArray(), p => p.GetProperty("kind").GetString() == "additional" && p.GetProperty("state").GetString() == "active");
    }
}
