using HomeBell.IntegrationTests.Infrastructure;
using Npgsql;

namespace HomeBell.IntegrationTests;

/// <summary>
/// UAT phase 3: a phone's push registration belongs to the account signed in on it now. A forced sign-out cannot
/// send DELETE /v1/me/push-tokens/current, so registration and revocation clean up on the server.
/// </summary>
public sealed class PushTokenOwnershipTests(ApiFactory factory)
{
    private const string Tokens = "/v1/me/push-tokens";

    /// <summary>(user id, token) of every row for this install or this token value.</summary>
    private async Task<List<(Guid User, Guid Install, string Token)>> RowsAsync(Guid? install = null, params string[] tokens)
    {
        await using var conn = new NpgsqlConnection(factory.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT user_id, device_install_id, token FROM notifications.push_token WHERE device_install_id = @i OR token = ANY(@t)", conn);
        cmd.Parameters.AddWithValue("i", install ?? Guid.Empty);
        cmd.Parameters.AddWithValue("t", tokens);
        var rows = new List<(Guid, Guid, string)>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add((r.GetGuid(0), r.GetGuid(1), r.GetString(2)));
        }

        return rows;
    }

    private static string NewToken() => $"fcm-{Guid.NewGuid():N}";

    /// <summary>Two guardians of one school, both signed in on the same phone (install <paramref name="install"/>).</summary>
    private async Task<(ApiClient A, Guid UserA, ApiClient B, Guid UserB)> TwoGuardiansOnOnePhoneAsync(Guid install)
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var admin = school.Admin;
        var classId = await SchoolTestData.ClassAsync(school);
        var (phoneA, phoneB) = (TestData.NewPhone(), TestData.NewPhone());
        await SchoolTestData.StudentAsync(school, classId, "Amira", phoneA);
        await SchoolTestData.StudentAsync(school, classId, "Bilal", phoneB);
        var (a, verifyA) = await TestData.GuardianSignInAsync(factory, phoneA, install);
        Assert.Equal("authenticated", verifyA["outcome"].GetString());
        var (b, verifyB) = await TestData.GuardianSignInAsync(factory, phoneB, install);
        Assert.Equal("authenticated", verifyB["outcome"].GetString());
        return (a, verifyA["me"].GetProperty("userId").GetGuid(), b, verifyB["me"].GetProperty("userId").GetGuid());
    }

    [Fact]
    public async Task Registering_on_a_phone_takes_the_install_and_the_token_from_the_previous_account()
    {
        // A was force-signed-out (no DELETE sent); B signs in on the same phone and gets the same device token.
        var install = Guid.NewGuid();
        var (a, userA, b, userB) = await TwoGuardiansOnOnePhoneAsync(install);
        using var _a = a;
        using var _b = b;
        var token = NewToken();
        Assert.Equal(204, (await a.PostAsync(Tokens, new { provider = "fcm", token })).Status);
        Assert.Equal(204, (await b.PostAsync(Tokens, new { provider = "fcm", token })).Status);

        var rows = await RowsAsync(install, token);
        var only = Assert.Single(rows);
        Assert.Equal(userB, only.User);
        Assert.NotEqual(userA, only.User);

        // The phone came back with a new token for A: B's row for this install goes, whatever its token.
        var next = NewToken();
        Assert.Equal(204, (await a.PostAsync(Tokens, new { provider = "fcm", token = next })).Status);
        only = Assert.Single(await RowsAsync(install, token, next));
        Assert.Equal((userA, install, next), only);
    }

    [Fact]
    public async Task Registering_again_keeps_one_row()
    {
        var install = Guid.NewGuid();
        var (a, userA, b, _) = await TwoGuardiansOnOnePhoneAsync(install);
        using var _a = a;
        using var _b = b;
        var token = NewToken();
        Assert.Equal(204, (await a.PostAsync(Tokens, new { provider = "apns", token })).Status);
        Assert.Equal(204, (await a.PostAsync(Tokens, new { provider = "apns", token })).Status); // idempotent

        var only = Assert.Single(await RowsAsync(install, token));
        Assert.Equal(userA, only.User);
    }

    [Fact]
    public async Task Logout_without_the_delete_removes_the_phone_registration()
    {
        var install = Guid.NewGuid();
        var (a, _, b, userB) = await TwoGuardiansOnOnePhoneAsync(install);
        using var _a = a;
        using var _b = b;
        var tokenB = NewToken();
        Assert.Equal(204, (await b.PostAsync(Tokens, new { provider = "fcm", token = tokenB })).Status);
        Assert.Single(await RowsAsync(install, tokenB));

        // A late revoke of A's session on this phone leaves B's registration alone.
        Assert.Equal(204, (await a.PostAsync("/v1/auth/logout")).Status);
        Assert.Equal(userB, Assert.Single(await RowsAsync(install, tokenB)).User);

        Assert.Equal(204, (await b.PostAsync("/v1/auth/logout")).Status);
        Assert.Empty(await RowsAsync(install, tokenB));
    }

    [Fact]
    public async Task Device_transfer_removes_the_old_phone_registration()
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using var admin = school.Admin;
        var phone = TestData.NewPhone();
        await SchoolTestData.StudentAsync(school, await SchoolTestData.ClassAsync(school), "Amira", phone);
        var oldInstall = Guid.NewGuid();
        var (oldPhone, _) = await TestData.GuardianSignInAsync(factory, phone, oldInstall);
        using var _old = oldPhone;
        var oldToken = NewToken();
        Assert.Equal(204, (await oldPhone.PostAsync(Tokens, new { provider = "fcm", token = oldToken })).Status);

        var newInstall = Guid.NewGuid();
        var (newPhone, verify) = await TestData.GuardianSignInAsync(factory, phone, newInstall);
        using var _new = newPhone;
        Assert.Equal("device_conflict", verify["outcome"].GetString());
        var moved = await newPhone.PostAsync("/v1/auth/device-transfer", new { conflictToken = verify["conflict"].GetProperty("conflictToken").GetString() });
        Assert.Equal(200, moved.Status);
        newPhone.BearerToken = moved["tokens"].GetProperty("accessToken").GetString();

        Assert.Empty(await RowsAsync(oldInstall, oldToken));
        var newToken = NewToken();
        Assert.Equal(204, (await newPhone.PostAsync(Tokens, new { provider = "fcm", token = newToken })).Status);
        Assert.Single(await RowsAsync(newInstall, newToken));
    }
}
