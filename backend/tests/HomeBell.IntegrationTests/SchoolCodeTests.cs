using System.Text.Json;
using System.Text.RegularExpressions;
using HomeBell.IntegrationTests.Infrastructure;
using HomeBell.Modules.Guardians.Contracts;
using Microsoft.AspNetCore.Hosting;

namespace HomeBell.IntegrationTests;

/// <summary>Plan 14 (ADR-0021): guardian sign-in with school codes, on a deployment with <c>GuardianSignIn:Method=school_code</c>.</summary>
public sealed class SchoolCodeTests(SchoolCodeApiFactory factory) : IClassFixture<SchoolCodeApiFactory>
{
    private const string Codes = "/v1/t/{tenantId}/guardians/{guardianId}/sign-in-codes";
    private const string Preview = "/v1/auth/sign-in-codes/preview";
    private const string Redeem = "/v1/auth/sign-in-codes/redeem";
    private const string Add = "/v1/me/sign-in-codes/redeem";
    private const string Move = "/v1/me/device-move-codes";
    private const string Claim = "/v1/invitations/{invitationId}/claim";
    private const string ClaimStatus = "/v1/invitations/claims/status";
    private const string ClaimComplete = "/v1/invitations/claims/complete";
    private const string Approval = "/v1/me/guardians/{guardianId}/phone-approval";
    private const string Transfer = "/v1/auth/device-transfer";

    private sealed record Family(TestSchool School, Guid GuardianId, Guid StudentId, string Phone);

    private sealed record Invited(Guid InvitationId, Guid GuardianId, string Code, string Phone);

    private async Task<Family> FamilyAsync(string? phone = null)
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        phone ??= TestData.NewPhone();
        var student = (await SchoolTestData.StudentAsync(school, await SchoolTestData.ClassAsync(school), "Amira", phone)).GetProperty("id").GetGuid();
        var guardians = await school.Admin.GetAsync("/v1/t/{tenantId}/guardians", school.P($"/guardians?studentId={student}"));
        return new Family(school, guardians["items"][0].GetProperty("id").GetGuid(), student, phone);
    }

    private static Task<ApiResponse> IssueAsync(Family f, string kind, ApiClient? by = null) =>
        (by ?? f.School.Admin).PostAsync(Codes, new { kind }, f.School.P($"/guardians/{f.GuardianId}/sign-in-codes"));

    private static async Task<string> LinkAsync(Family f)
    {
        var r = await IssueAsync(f, "link");
        Assert.Equal(201, r.Status);
        return r["code"].GetString()!;
    }

    private static async Task<(string Qr, string Number, Guid Id)> DeskAsync(Family f)
    {
        var r = await IssueAsync(f, "desk");
        Assert.Equal(201, r.Status);
        return (r["url"].GetString()!.Split("#q=")[1], r["number"].GetString()!, r["signInCode"].GetProperty("id").GetGuid());
    }

    private ApiClient Phone()
    {
        var api = factory.Api();
        api.DeviceId = Guid.NewGuid();
        return api;
    }

    private static Task<ApiResponse> RedeemAsync(ApiClient api, string proof, string secret, string? phone = null) =>
        api.PostAsync(Redeem, phone is null
            ? new { proof, secret, device = TestData.Device() }
            : (object)new { proof, secret, phone, device = TestData.Device() });

    private static object Proof(string proof, string secret, string? phone = null) =>
        phone is null ? new { proof, secret } : new { proof, secret, phone };

    private async Task<ApiClient> SignInAsync(Family f)
    {
        var api = Phone();
        var r = await RedeemAsync(api, "code", await LinkAsync(f), f.Phone);
        Assert.Equal(200, r.Status);
        Assert.Equal("authenticated", r["outcome"].GetString());
        api.BearerToken = r["tokens"].GetProperty("accessToken").GetString();
        return api;
    }

    private static string Wrong(string number) => number == "00000000" ? "00000001" : "00000000";

    private static async Task<JsonElement> CodeRowAsync(Family f, Guid id)
    {
        var list = await f.School.Admin.GetAsync(Codes, f.School.P($"/guardians/{f.GuardianId}/sign-in-codes"));
        Assert.Equal(200, list.Status);
        return list["items"].EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id);
    }

    private static async Task<string?> StateAsync(Family f) =>
        (await f.School.Admin.GetAsync("/v1/t/{tenantId}/guardians/{guardianId}", f.School.P($"/guardians/{f.GuardianId}")))["state"].GetString();

    private static async Task<Invited> InviteAsync(Family f, ApiClient primary, string? phone = null)
    {
        var granted = await f.School.Admin.PostAsync("/v1/t/{tenantId}/license-seats/grants", new { primaryGuardianId = f.GuardianId, count = 1, note = "Driver" },
            f.School.P("/license-seats/grants"), PlatformTestData.Idem());
        Assert.Equal(201, granted.Status);
        phone ??= TestData.NewPhone();
        var invited = await primary.PostAsync("/v1/me/guardian-invitations", new
        {
            tenantId = f.School.TenantId,
            seatId = granted["items"][0].GetProperty("id").GetGuid(),
            fullName = "Omar Driver",
            phone,
            relationship = "driver",
            studentIds = new[] { f.StudentId },
            validity = new { mode = "permanent" },
        }, headers: PlatformTestData.Idem());
        Assert.Equal(201, invited.Status);
        var code = invited["code"].GetString()!;
        var preview = await primary.PostAsync("/v1/invitations/lookup", new { code });
        return new Invited(preview["invitationId"].GetGuid(), invited["guardian"].GetProperty("guardianId").GetGuid(), code, phone);
    }

    private static Task<ApiResponse> ClaimAsync(ApiClient api, Invited i, string? phone = null, string? code = null) =>
        api.PostAsync(Claim, new { code = code ?? i.Code, phone = phone ?? i.Phone, device = TestData.Device(), fullName = "Omar D." }, $"/v1/invitations/{i.InvitationId}/claim");

    private static async Task<Guid> ClaimIdAsync(Family f, Guid guardianId) =>
        (await f.School.Admin.GetAsync(Codes, f.School.P($"/guardians/{guardianId}/sign-in-codes")))["claim"].GetProperty("claimId").GetGuid();

    private static Task<ApiResponse> DecideAsync(ApiClient primary, Guid guardianId, Guid claimId, string decision) =>
        primary.PostAsync(Approval, new { claimId, decision }, $"/v1/me/guardians/{guardianId}/phone-approval");

    [Fact]
    public async Task Method_is_public_and_otp_is_refused()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var api = Phone();
        Assert.Equal("school_code", (await api.GetAsync("/v1/auth/guardian-sign-in-options"))["method"].GetString());
        Assert.Equal("SIGN_IN_METHOD_DISABLED", (await api.PostAsync("/v1/auth/otp/send", new { phone = f.Phone, purpose = "login" })).Code);
        Assert.Equal("SIGN_IN_METHOD_DISABLED", (await api.PostAsync("/v1/auth/otp/verify", new { challengeId = Guid.NewGuid(), code = "000000", device = TestData.Device() })).Code);
        using var primary = await SignInAsync(f);
        var i = await InviteAsync(f, primary);
        Assert.Equal("SIGN_IN_METHOD_DISABLED", (await api.PostAsync("/v1/invitations/{invitationId}/otp", new { code = i.Code, phone = i.Phone }, $"/v1/invitations/{i.InvitationId}/otp")).Code);
        Assert.Equal("SIGN_IN_METHOD_DISABLED", (await api.PostAsync("/v1/invitations/{invitationId}/redeem",
            new { challengeId = Guid.NewGuid(), otpCode = "000000", device = TestData.Device(), fullName = "Omar" }, $"/v1/invitations/{i.InvitationId}/redeem", PlatformTestData.Idem())).Code);
        var other = await FamilyAsync();
        using var admin2 = other.School.Admin;
        var welcome = await admin2.PostAsync("/v1/t/{tenantId}/guardians/{guardianId}/send-welcome", null, other.School.P($"/guardians/{other.GuardianId}/send-welcome"));
        Assert.Equal("SIGN_IN_METHOD_DISABLED", welcome.Code);
        Assert.Empty(factory.Otp.Sent);
    }

    [Fact]
    public async Task Link_code_signs_in_once_activates_and_is_listed_as_used()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        Assert.Equal("pending_activation", await StateAsync(f));
        var issued = await IssueAsync(f, "link");
        var code = issued["code"].GetString()!;
        Assert.EndsWith("#c=" + code, issued["url"].GetString());

        using var api = Phone();
        for (var n = 0; n < 2; n++) // looking does not use it
        {
            var p = await api.PostAsync(Preview, Proof("code", code));
            Assert.Equal(200, p.Status);
            Assert.Equal("sign_in", p["purpose"].GetString());
            Assert.True(p["phoneRequired"].GetBoolean());
        }

        Assert.Equal(400, (await RedeemAsync(api, "code", code)).Status);
        Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(api, "code", code, TestData.NewPhone())).Code);
        var r = await RedeemAsync(api, "code", $"{code[..5].ToLowerInvariant()}-{code[5..]}", f.Phone);
        Assert.Equal(200, r.Status);
        Assert.Equal("authenticated", r["outcome"].GetString());
        Assert.Single(r["activatedProfiles"].EnumerateArray());
        api.BearerToken = r["tokens"].GetProperty("accessToken").GetString();
        Assert.Equal(200, (await api.GetAsync("/v1/me/children")).Status);
        Assert.Equal("active", await StateAsync(f));
        var row = await CodeRowAsync(f, issued["signInCode"].GetProperty("id").GetGuid());
        Assert.Equal("used", row.GetProperty("state").GetString());
        Assert.Equal("Pixel 9", row.GetProperty("usedOnModel").GetString());
        using var again = Phone();
        Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(again, "code", code, f.Phone)).Code);
        Assert.Equal("SIGN_IN_CODE_INVALID", (await again.PostAsync(Preview, Proof("code", code))).Code);
    }

    [Fact]
    public async Task Desk_codes_expire_after_15_minutes_and_links_after_72_hours()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var (_, number, _) = await DeskAsync(f);
        using var a = Phone();
        Assert.Equal(200, (await RedeemAsync(a, "number", number, f.Phone)).Status);

        var g = await FamilyAsync();
        using var admin2 = g.School.Admin;
        var (qr, _, _) = await DeskAsync(g);
        using var b = Phone();
        Assert.False((await b.PostAsync(Preview, Proof("qr", qr)))["phoneRequired"].GetBoolean());
        Assert.Equal(200, (await RedeemAsync(b, "qr", qr)).Status);

        var h = await FamilyAsync();
        using var admin3 = h.School.Admin;
        var (lateQr, lateNumber, lateId) = await DeskAsync(h);
        using var c = Phone();
        try
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(16));
            Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(c, "qr", lateQr)).Code);
            Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(c, "number", lateNumber, h.Phone)).Code);
        }
        finally
        {
            factory.Clock.Reset();
        }

        var link = await LinkAsync(h);
        Assert.Equal("revoked", (await CodeRowAsync(h, lateId)).GetProperty("state").GetString());
        try
        {
            factory.Clock.Advance(TimeSpan.FromHours(73));
            Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(c, "code", link, h.Phone)).Code);
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task A_new_code_replaces_the_old_one_and_revoke_blocks_it()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var old = await LinkAsync(f);
        var (qr, _, id) = await DeskAsync(f);
        using var api = Phone();
        Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(api, "code", old, f.Phone)).Code);
        const string revoke = "/v1/t/{tenantId}/guardians/{guardianId}/sign-in-codes/{codeId}/revoke";
        var path = f.School.P($"/guardians/{f.GuardianId}/sign-in-codes/{id}/revoke");
        Assert.Equal(200, (await admin.PostAsync(revoke, null, path)).Status);
        Assert.Equal("CONFLICT", (await admin.PostAsync(revoke, null, path)).Code);
        Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(api, "qr", qr)).Code);
    }

    [Fact]
    public async Task Parallel_issues_leave_one_open_code()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var all = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => IssueAsync(f, "link")));
        Assert.All(all, r => Assert.Equal(201, r.Status));
        Assert.Equal(1L, await factory.ScalarAsAppAsync($"SELECT count(*) FROM guardians.guardian_sign_in_code WHERE guardian_id = '{f.GuardianId}' AND state = 'open'", f.School.TenantId.ToString()));
    }

    [Theory]
    [InlineData("code")]
    [InlineData("qr")]
    public async Task Two_phones_at_once_only_one_gets_in(string proof)
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var secret = proof == "code" ? await LinkAsync(f) : (await DeskAsync(f)).Qr;
        var all = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var api = Phone();
            return await RedeemAsync(api, proof, secret, proof == "code" ? f.Phone : null);
        }));
        Assert.Single(all, r => r.Status == 200);
        Assert.All(all.Where(r => r.Status != 200), r => Assert.Equal("SIGN_IN_CODE_INVALID", r.Code));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Five_wrong_numbers_lock_the_code(bool parallel)
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var (_, number, id) = await DeskAsync(f);
        async Task<ApiResponse> Try()
        {
            using var api = Phone();
            return await RedeemAsync(api, "number", Wrong(number), f.Phone);
        }

        if (parallel)
        {
            await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Try()));
        }
        else
        {
            for (var n = 0; n < 5; n++)
            {
                Assert.Equal("SIGN_IN_CODE_INVALID", (await Try()).Code);
            }
        }

        Assert.Equal("locked", (await CodeRowAsync(f, id)).GetProperty("state").GetString());
        Assert.Equal(5, await factory.ScalarAsAppAsync($"SELECT tries FROM guardians.guardian_sign_in_code WHERE id = '{id}'", f.School.TenantId.ToString()));
        using var late = Phone();
        Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(late, "number", number, f.Phone)).Code);
    }

    [Fact]
    public async Task Preview_of_a_wrong_number_counts_too()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var (_, number, id) = await DeskAsync(f);
        using var api = Phone();
        for (var n = 0; n < 5; n++)
        {
            Assert.Equal("SIGN_IN_CODE_INVALID", (await api.PostAsync(Preview, Proof("number", Wrong(number), f.Phone))).Code);
        }

        Assert.Equal("locked", (await CodeRowAsync(f, id)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Arabic_keyboard_digits_work_and_are_not_stored_in_phones()
    {
        static string Arabic(string s) => string.Concat(s.Select(c => char.IsAsciiDigit(c) ? (char)('٠' + (c - '0')) : c));
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var (_, number, _) = await DeskAsync(f);
        using var api = Phone();
        Assert.Equal(400, (await RedeemAsync(api, "number", number, Arabic(f.Phone))).Status); // phones are 0–9 only
        var r = await RedeemAsync(api, "number", Arabic(number), f.Phone);
        Assert.Equal("authenticated", r["outcome"].GetString());
        Assert.Equal("ABCDE12345", IGuardianInvitations.Normalize("abcde-١٢٣٤٥"));
    }

    [Fact]
    public async Task Unknown_number_and_wrong_code_get_the_same_answer()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var (_, number, _) = await DeskAsync(f);
        using var api = Phone();
        static string Text(ApiResponse r) => $"{r.Status} {r.Code} {r["title"].GetString()} {(r.Body.TryGetProperty("detail", out var d) ? d.ToString() : null)}";
        var known = Text(await RedeemAsync(api, "number", Wrong(number), f.Phone));
        Assert.Equal(known, Text(await RedeemAsync(api, "number", Wrong(number), TestData.NewPhone())));
        Assert.Equal(known, Text(await RedeemAsync(api, "code", "ZZZZZZZZZZ", f.Phone)));
    }

    [Fact]
    public async Task Only_school_admins_issue_and_codes_stay_in_their_school()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        foreach (var role in new[] { "school.front_desk", "school.dispatcher", "school.reporting" })
        {
            using var staff = await SchoolTestData.StaffAsync(factory, f.School, role);
            Assert.Equal(403, (await IssueAsync(f, "link", staff)).Status);
            Assert.Equal(403, (await staff.GetAsync(Codes, f.School.P($"/guardians/{f.GuardianId}/sign-in-codes"))).Status);
        }

        var other = await FamilyAsync();
        using var admin2 = other.School.Admin;
        await LinkAsync(f);
        Assert.Contains((await IssueAsync(f, "link", admin2)).Status, new[] { 403, 404 });
        Assert.Equal(404, (await admin2.PostAsync(Codes, new { kind = "link" }, other.School.P($"/guardians/{f.GuardianId}/sign-in-codes"))).Status);
        var sql = $"SELECT count(*) FROM guardians.guardian_sign_in_code WHERE tenant_id = '{f.School.TenantId}'";
        Assert.Equal(1L, await factory.ScalarAsAppAsync(sql, f.School.TenantId.ToString()));
        Assert.Equal(0L, await factory.ScalarAsAppAsync(sql, other.School.TenantId.ToString()));
    }

    [Fact]
    public async Task School_b_cannot_open_an_account_that_school_a_uses()
    {
        var a = await FamilyAsync();
        using var adminA = a.School.Admin;
        using var parent = await SignInAsync(a);
        var b = await FamilyAsync(a.Phone);
        using var adminB = b.School.Admin;
        using var thief = Phone();
        Assert.Equal("SIGN_IN_CODE_NEEDS_SUPPORT", (await RedeemAsync(thief, "code", await LinkAsync(b), b.Phone)).Code);
        Assert.Equal("pending_activation", await StateAsync(b));
        var (qr, _, _) = await DeskAsync(b);
        Assert.Equal("SIGN_IN_CODE_NEEDS_SUPPORT", (await RedeemAsync(thief, "qr", qr)).Code);

        // The signed-in phone adds the school itself; the refused code is still open for that.
        var stranger = await FamilyAsync();
        using var adminC = stranger.School.Admin;
        using var strangerPhone = await SignInAsync(stranger);
        Assert.Equal("SIGN_IN_CODE_INVALID", (await strangerPhone.PostAsync(Add, Proof("qr", qr))).Code);
        var added = await parent.PostAsync(Add, Proof("qr", qr));
        Assert.Equal(200, added.Status);
        Assert.Single(added["activatedProfiles"].EnumerateArray());
        Assert.Equal("active", await StateAsync(b));
        Assert.Equal("SIGN_IN_CODE_INVALID", (await parent.PostAsync(Add, Proof("qr", qr))).Code);
    }

    [Fact]
    public async Task Conflict_token_dies_when_another_school_joins_the_account()
    {
        var a = await FamilyAsync();
        using var adminA = a.School.Admin;
        using var parent = await SignInAsync(a);
        using var second = Phone();
        var r = await RedeemAsync(second, "code", await LinkAsync(a), a.Phone);
        Assert.Equal("device_conflict", r["outcome"].GetString());
        var token = r["conflict"].GetProperty("conflictToken").GetString();
        Assert.Contains("A sign-in code was used", (await parent.GetAsync("/v1/me/notifications")).Raw);

        var b = await FamilyAsync(a.Phone);
        using var adminB = b.School.Admin;
        Assert.Equal(200, (await parent.PostAsync(Add, Proof("code", await LinkAsync(b)))).Status);
        Assert.Equal("DEVICE_CONFLICT_TOKEN_INVALID", (await second.PostAsync(Transfer, new { conflictToken = token })).Code);
        Assert.Equal("DEVICE_CONFLICT_TOKEN_INVALID", (await second.PostAsync("/v1/auth/device-conflict/limited-session", new { conflictToken = token })).Code);
        Assert.Equal(200, (await parent.GetAsync("/v1/me/children")).Status);
    }

    [Fact]
    public async Task Second_phone_transfers_then_waits_30_days_unless_the_school_allows_it()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var first = await SignInAsync(f);
        using var second = Phone();
        var r = await RedeemAsync(second, "code", await LinkAsync(f), f.Phone);
        var moved = await second.PostAsync(Transfer, new { conflictToken = r["conflict"].GetProperty("conflictToken").GetString() });
        Assert.Equal(200, moved.Status);
        second.BearerToken = moved["tokens"].GetProperty("accessToken").GetString();
        Assert.Equal(401, (await first.GetAsync("/v1/me/children")).Status);

        var issued = await IssueAsync(f, "link");
        Assert.NotEqual(JsonValueKind.Null, issued["cooldownEndsAt"].ValueKind); // staff see the wait
        using var third = Phone();
        var r3 = await RedeemAsync(third, "code", issued["code"].GetString()!, f.Phone);
        var t3 = r3["conflict"].GetProperty("conflictToken").GetString();
        Assert.Equal("DEVICE_TRANSFER_COOLDOWN", (await third.PostAsync(Transfer, new { conflictToken = t3 })).Code);
        Assert.Equal("DEVICE_TRANSFER_COOLDOWN", (await second.PostAsync(Move)).Code); // the move QR does not skip it

        Assert.Equal(201, (await admin.PostAsync("/v1/t/{tenantId}/guardians/{guardianId}/cooldown-overrides", new { reasonCode = "lost_device", note = "Lost" },
            f.School.P($"/guardians/{f.GuardianId}/cooldown-overrides"))).Status);
        Assert.Equal(201, (await second.PostAsync(Move)).Status);
        Assert.Equal(200, (await third.PostAsync(Transfer, new { conflictToken = t3 })).Status);
    }

    [Fact]
    public async Task Move_qr_works_once_for_ten_minutes_while_the_old_phone_is_signed_in()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var old = await SignInAsync(f);
        async Task<string> New()
        {
            var r = await old.PostAsync(Move);
            Assert.Equal(201, r.Status);
            return r["url"].GetString()!.Split("#q=")[1];
        }

        var replaced = await New();
        var qr = await New();
        using var phone = Phone();
        Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(phone, "qr", replaced)).Code);
        Assert.Equal("device_move", (await phone.PostAsync(Preview, Proof("qr", qr)))["purpose"].GetString());
        Assert.Equal("SIGN_IN_CODE_INVALID", (await old.PostAsync(Add, Proof("qr", qr))).Code);
        try
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(11));
            Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(phone, "qr", qr)).Code);
        }
        finally
        {
            factory.Clock.Reset();
        }

        var race = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var api = Phone();
            return await RedeemAsync(api, "qr", qr);
        }));
        Assert.Equal("device_conflict", Assert.Single(race, r => r.Status == 200)["outcome"].GetString());

        var dead = await New();
        Assert.Equal(204, (await old.PostAsync("/v1/auth/logout")).Status);
        Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(phone, "qr", dead)).Code);
    }

    [Fact]
    public async Task Extra_phone_needs_approval_before_it_gets_a_session()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var primary = await SignInAsync(f);
        var i = await InviteAsync(f, primary);
        using var phone = Phone();
        Assert.Equal(404, (await ClaimAsync(phone, i, code: "ZZZZZZZZZZ")).Status);
        Assert.Equal("INVITATION_PHONE_MISMATCH", (await ClaimAsync(phone, i, TestData.NewPhone())).Code);
        var claimed = await ClaimAsync(phone, i);
        Assert.Equal(202, claimed.Status);
        Assert.False(claimed.Body.TryGetProperty("tokens", out _));
        var token = claimed["claimToken"].GetString();
        using var late = Phone();
        Assert.Equal("INVITATION_ALREADY_USED", (await ClaimAsync(late, i)).Code); // forwarded code

        Assert.Equal("awaiting_approval", (await phone.PostAsync(ClaimStatus, new { claimToken = token }))["state"].GetString());
        Assert.Equal("INVITATION_NOT_APPROVED", (await phone.PostAsync(ClaimComplete, new { claimToken = token })).Code);
        Assert.Equal("INVITATION_REVOKED", (await late.PostAsync(ClaimStatus, new { claimToken = token })).Code); // bound to the install
        Assert.Contains("phone_approval_needed", (await primary.GetAsync("/v1/me/notifications")).Raw);

        var claimId = await ClaimIdAsync(f, i.GuardianId);
        Assert.Equal("CONFLICT", (await DecideAsync(primary, i.GuardianId, Guid.NewGuid(), "approve")).Code);
        var other = await FamilyAsync();
        using var admin2 = other.School.Admin;
        using var stranger = await SignInAsync(other);
        Assert.Contains((await DecideAsync(stranger, i.GuardianId, claimId, "approve")).Status, new[] { 403, 404 });
        Assert.Equal(200, (await DecideAsync(primary, i.GuardianId, claimId, "approve")).Status);
        Assert.Equal("CONFLICT", (await DecideAsync(primary, i.GuardianId, claimId, "approve")).Code);
        Assert.Equal("approved", (await phone.PostAsync(ClaimStatus, new { claimToken = token }))["state"].GetString());
        var helper = f.School.P($"/guardians/{i.GuardianId}");
        Assert.Equal(JsonValueKind.Null, (await admin.GetAsync("/v1/t/{tenantId}/guardians/{guardianId}", helper))["lastActiveAt"].ValueKind); // approval is not the helper's activity

        var done = await phone.PostAsync(ClaimComplete, new { claimToken = token });
        Assert.Equal(200, done.Status);
        Assert.Equal("authenticated", done["outcome"].GetString());
        Assert.Equal(JsonValueKind.String, (await admin.GetAsync("/v1/t/{tenantId}/guardians/{guardianId}", helper))["lastActiveAt"].ValueKind); // their sign-in is
        phone.BearerToken = done["tokens"].GetProperty("accessToken").GetString();
        Assert.Single((await phone.GetAsync("/v1/me/children"))["items"].EnumerateArray());
        Assert.Equal("INVITATION_ALREADY_USED", (await phone.PostAsync(ClaimComplete, new { claimToken = token })).Code);

        // Lost phone later: the school issues a code for the approved guardian.
        Assert.Equal(201, (await IssueAsync(f with { GuardianId = i.GuardianId }, "link")).Status);
    }

    [Fact]
    public async Task Refused_phone_stays_out_and_the_seat_comes_back()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var primary = await SignInAsync(f);
        var i = await InviteAsync(f, primary);
        using var phone = Phone();
        var token = (await ClaimAsync(phone, i))["claimToken"].GetString();
        Assert.Equal("CONFLICT", (await IssueAsync(f with { GuardianId = i.GuardianId }, "link")).Code); // no school code round the approval
        Assert.Equal(200, (await DecideAsync(primary, i.GuardianId, await ClaimIdAsync(f, i.GuardianId), "refuse")).Status);
        Assert.Equal("INVITATION_REVOKED", (await phone.PostAsync(ClaimStatus, new { claimToken = token })).Code);
        Assert.Equal("INVITATION_REVOKED", (await phone.PostAsync(ClaimComplete, new { claimToken = token })).Code);
        var seats = await primary.GetAsync("/v1/me/license-seats", $"/v1/me/license-seats?tenantId={f.School.TenantId}");
        Assert.Equal("available", seats["items"][0].GetProperty("state").GetString());
    }

    [Fact]
    public async Task School_admin_can_approve_and_resend_kills_the_old_claim()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var primary = await SignInAsync(f);
        var i = await InviteAsync(f, primary);
        using var first = Phone();
        var oldToken = (await ClaimAsync(first, i))["claimToken"].GetString();
        var oldClaim = await ClaimIdAsync(f, i.GuardianId);
        var resent = await primary.PostAsync("/v1/me/guardians/{guardianId}/invitation/resend", null, $"/v1/me/guardians/{i.GuardianId}/invitation/resend");
        Assert.Equal(200, resent.Status);
        Assert.Equal("CONFLICT", (await DecideAsync(primary, i.GuardianId, oldClaim, "approve")).Code);
        Assert.Equal("INVITATION_REVOKED", (await first.PostAsync(ClaimStatus, new { claimToken = oldToken })).Code);

        using var phone = Phone();
        var token = (await ClaimAsync(phone, i, code: resent["code"].GetString()))["claimToken"].GetString();
        var approve = await admin.PostAsync("/v1/t/{tenantId}/guardians/{guardianId}/phone-approval", new { claimId = await ClaimIdAsync(f, i.GuardianId), decision = "approve" },
            f.School.P($"/guardians/{i.GuardianId}/phone-approval"));
        Assert.Equal(204, approve.Status);
        Assert.Equal("authenticated", (await phone.PostAsync(ClaimComplete, new { claimToken = token }))["outcome"].GetString());
    }

    [Fact]
    public async Task Five_wrong_phone_numbers_kill_the_invitation()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var primary = await SignInAsync(f);
        var i = await InviteAsync(f, primary);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var api = Phone();
            return await ClaimAsync(api, i, TestData.NewPhone());
        }));
        using var phone = Phone();
        Assert.Equal("INVITATION_REVOKED", (await ClaimAsync(phone, i)).Code);
    }

    [Fact]
    public async Task Invitation_never_opens_an_existing_account_from_outside()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var primary = await SignInAsync(f);
        var victim = await FamilyAsync();
        using var admin2 = victim.School.Admin;
        using var victimPhone = await SignInAsync(victim);
        var i = await InviteAsync(f, primary, victim.Phone);
        using var inviter = Phone();
        Assert.Equal("INVITATION_ACCOUNT_EXISTS", (await ClaimAsync(inviter, i)).Code);

        // From inside the account it works, and still waits for approval.
        Assert.Equal(202, (await victimPhone.PostAsync("/v1/me/invitation-claims", new { code = i.Code })).Status);
        Assert.Single((await victimPhone.GetAsync("/v1/me/children"))["items"].EnumerateArray());
        Assert.Equal(200, (await DecideAsync(primary, i.GuardianId, await ClaimIdAsync(f, i.GuardianId), "approve")).Status);
        Assert.Equal(2, (await victimPhone.GetAsync("/v1/me/children"))["items"].GetArrayLength());

        var j = await InviteAsync(f, primary);
        Assert.Equal("INVITATION_NOT_FOUND", (await victimPhone.PostAsync("/v1/me/invitation-claims", new { code = j.Code })).Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Account_that_joins_another_school_meanwhile_stops_the_claim(bool afterApproval)
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var primary = await SignInAsync(f);
        var i = await InviteAsync(f, primary);
        using var phone = Phone();
        var token = (await ClaimAsync(phone, i))["claimToken"].GetString();
        var claimId = await ClaimIdAsync(f, i.GuardianId);
        if (afterApproval)
        {
            Assert.Equal(200, (await DecideAsync(primary, i.GuardianId, claimId, "approve")).Status);
        }

        var other = await FamilyAsync(i.Phone);
        using var admin2 = other.School.Admin;
        Assert.Equal("INVITATION_ACCOUNT_EXISTS", afterApproval
            ? (await phone.PostAsync(ClaimComplete, new { claimToken = token })).Code
            : (await DecideAsync(primary, i.GuardianId, claimId, "approve")).Code);
    }

    [Fact]
    public async Task Pending_schools_stay_hidden_and_are_not_activated_by_another_sign_in()
    {
        var a = await FamilyAsync();
        using var adminA = a.School.Admin;
        var b = await FamilyAsync(a.Phone);
        using var adminB = b.School.Admin;
        // Both pending on one number: neither school alone may open the account.
        using var api = Phone();
        Assert.Equal("SIGN_IN_CODE_NEEDS_SUPPORT", (await RedeemAsync(api, "code", await LinkAsync(a), a.Phone)).Code);

        var c = await FamilyAsync();
        using var adminC = c.School.Admin;
        using var parent = await SignInAsync(c);
        var d = await FamilyAsync(c.Phone); // school D adds the number: not active by itself, not visible
        using var adminD = d.School.Admin;
        Assert.Equal("pending_activation", await StateAsync(d));
        Assert.Single((await parent.GetAsync("/v1/me/children"))["items"].EnumerateArray());
        Assert.DoesNotContain(d.School.TenantId.ToString(), (await parent.GetAsync("/v1/me/profile")).Raw);
        Assert.DoesNotContain(d.School.TenantId.ToString(), (await parent.GetAsync("/v1/auth/me")).Raw);
    }

    [Fact]
    public async Task Block_then_unblock_never_activates_a_guardian_who_did_not_sign_in()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        foreach (var verb in new[] { "block", "unblock" })
        {
            Assert.Equal(200, (await admin.PostAsync($"/v1/t/{{tenantId}}/guardians/{{guardianId}}/{verb}", new { reason = "test" }, f.School.P($"/guardians/{f.GuardianId}/{verb}"))).Status);
        }

        Assert.Equal("pending_activation", await StateAsync(f));
    }

    [Fact]
    public async Task Changed_number_needs_a_new_code_and_blocking_cancels_open_codes()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        using var parent = await SignInAsync(f);
        var (_, _, oldId) = await DeskAsync(f);
        var newPhone = TestData.NewPhone();
        var changed = await admin.SendAsync(HttpMethod.Patch, "/v1/t/{tenantId}/guardians/{guardianId}", f.School.P($"/guardians/{f.GuardianId}"), new { phone = newPhone }, null);
        Assert.Equal(200, changed.Status);
        Assert.Equal("pending_activation", changed["state"].GetString());
        Assert.Equal("revoked", (await CodeRowAsync(f, oldId)).GetProperty("state").GetString());
        var g = f with { Phone = newPhone };
        using var next = await SignInAsync(g);

        var (qr, _, _) = await DeskAsync(g);
        Assert.Equal(200, (await admin.PostAsync("/v1/t/{tenantId}/guardians/{guardianId}/block", new { reason = "test" }, f.School.P($"/guardians/{f.GuardianId}/block"))).Status);
        using var api = Phone();
        Assert.Equal("SIGN_IN_CODE_INVALID", (await RedeemAsync(api, "qr", qr)).Code);
        Assert.Equal("GUARDIAN_BLOCKED", (await IssueAsync(g, "link")).Code);
    }

    [Fact]
    public async Task Batch_prints_letters_and_skips_what_it_cannot()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var unknown = Guid.NewGuid();
        var r = await admin.PostAsync("/v1/t/{tenantId}/sign-in-codes/batch", new { guardianIds = new[] { f.GuardianId, unknown } }, f.School.P("/sign-in-codes/batch"));
        Assert.Equal(201, r.Status);
        var item = Assert.Single(r["items"].EnumerateArray());
        Assert.Equal(unknown, Assert.Single(r["skipped"].EnumerateArray()).GetGuid());
        using var api = Phone();
        Assert.Equal(200, (await RedeemAsync(api, "code", item.GetProperty("created").GetProperty("code").GetString()!, f.Phone)).Status);
    }

    [Fact]
    public async Task Secrets_are_not_stored_or_audited()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var link = await LinkAsync(f);
        var (qr, number, _) = await DeskAsync(f);
        using var api = Phone();
        await RedeemAsync(api, "number", Wrong(number), f.Phone);
        Assert.Equal(200, (await RedeemAsync(api, "qr", qr)).Status);
        var t = f.School.TenantId.ToString();
        var audit = (string)(await factory.ScalarAsAppAsync("SELECT string_agg(a::text, ' ') FROM audit.audit_log a", t))!;
        var rows = (string)(await factory.ScalarAsAppAsync("SELECT string_agg(c::text, ' ') FROM guardians.guardian_sign_in_code c", t))!;
        Assert.Contains("sign_in_code", audit);
        await using var file = new FileStream(Path.Combine(Path.GetTempPath(), "homebell-test-logs", "HomeBell.Api.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        var log = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(log);
        Assert.All(new[] { link, qr, number }, s =>
        {
            Assert.DoesNotMatch($"(?<![0-9a-zA-Z_-]){Regex.Escape(s)}(?![0-9a-zA-Z_-])", audit);
            Assert.DoesNotMatch($"(?<![0-9a-zA-Z_-]){Regex.Escape(s)}(?![0-9a-zA-Z_-])", rows);
            Assert.DoesNotMatch($"(?<![0-9a-zA-Z_-]){Regex.Escape(s)}(?![0-9a-zA-Z_-])", log);
        });
    }

    [Fact]
    public async Task Sessions_last_120_idle_days_and_renew_past_a_year_on_the_same_phone()
    {
        var f = await FamilyAsync();
        using var admin = f.School.Admin;
        var code = await LinkAsync(f);
        using var api = Phone();
        var refresh = (await RedeemAsync(api, "code", code, f.Phone))["tokens"].GetProperty("refreshToken").GetString();
        try
        {
            for (var n = 0; n < 5; n++) // 500 days in use
            {
                factory.Clock.Advance(TimeSpan.FromDays(100));
                var r = await api.PostAsync("/v1/auth/refresh", new { refreshToken = refresh });
                Assert.Equal(200, r.Status);
                refresh = r["refreshToken"].GetString();
            }

            factory.Clock.Advance(TimeSpan.FromDays(121));
            Assert.Equal(401, (await api.PostAsync("/v1/auth/refresh", new { refreshToken = refresh })).Status);
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task Rate_limits_count_per_phone_and_per_address()
    {
        await using var host = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimits:SignInCodePer10Minutes", "2");
            b.UseSetting("RateLimits:SignInCodePerIpPer10Minutes", "5");
        });
        async Task<int> Try(Guid device)
        {
            using var api = new ApiClient(host.CreateClient()) { DeviceId = device };
            return (await RedeemAsync(api, "code", "ZZZZZZZZZZ", "+15550009999")).Status;
        }

        var one = Guid.NewGuid();
        Assert.NotEqual(429, await Try(one));
        Assert.NotEqual(429, await Try(one));
        Assert.Equal(429, await Try(one)); // third from this phone
        Assert.NotEqual(429, await Try(Guid.NewGuid()));
        await Try(Guid.NewGuid());
        Assert.Equal(429, await Try(Guid.NewGuid())); // a new device id each time does not help
    }

    /// <summary>This deployment offers reviewed languages only (ADR-0022): draft Arabic and Tamil are refused.</summary>
    [Fact]
    public async Task Draft_languages_are_refused_where_drafts_are_off()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var _ = school.Admin;
        Assert.Equal("VALIDATION_FAILED", (await school.Admin.SendAsync(HttpMethod.Patch, "/v1/auth/me/language", null, new { locale = "ar" }, null)).Code);
        Assert.Equal(200, (await school.Admin.SendAsync(HttpMethod.Patch, "/v1/auth/me/language", null, new { locale = "en" }, null)).Status);

        using var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", school.Admin.BearerToken);
        var s = System.Text.Json.Nodes.JsonNode.Parse(await (await http.GetAsync(school.P("/settings"))).Content.ReadAsStringAsync())!;
        s["languages"] = new System.Text.Json.Nodes.JsonArray("en", "ta");
        Assert.Equal("VALIDATION_FAILED", (await school.Admin.SendAsync(HttpMethod.Put, "/v1/t/{tenantId}/settings", school.P("/settings"), s, null)).Code);
    }
}

/// <summary>The other way round: an OTP deployment refuses school codes.</summary>
public sealed class SchoolCodesOffTests(ApiFactory factory)
{
    [Fact]
    public async Task Otp_deployment_refuses_school_codes()
    {
        using var api = factory.Api();
        api.DeviceId = Guid.NewGuid();
        Assert.Equal("otp", (await api.GetAsync("/v1/auth/guardian-sign-in-options"))["method"].GetString());
        Assert.Equal("SIGN_IN_METHOD_DISABLED", (await api.PostAsync("/v1/auth/sign-in-codes/preview", new { proof = "code", secret = "ZZZZZZZZZZ" })).Code);
        Assert.Equal("SIGN_IN_METHOD_DISABLED", (await api.PostAsync("/v1/auth/sign-in-codes/redeem",
            new { proof = "code", secret = "ZZZZZZZZZZ", phone = TestData.NewPhone(), device = TestData.Device() })).Code);
        Assert.Equal("SIGN_IN_METHOD_DISABLED", (await api.PostAsync("/v1/invitations/{invitationId}/claim",
            new { code = "ZZZZZZZZZZ", phone = TestData.NewPhone(), device = TestData.Device() }, $"/v1/invitations/{Guid.NewGuid()}/claim")).Code);
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var admin = school.Admin;
        var id = await TestData.PendingGuardianAsync(factory, school.TenantId, TestData.NewPhone());
        Assert.Equal("SIGN_IN_METHOD_DISABLED", (await admin.PostAsync("/v1/t/{tenantId}/guardians/{guardianId}/sign-in-codes", new { kind = "desk" },
            school.P($"/guardians/{id}/sign-in-codes"))).Code);
    }
}
