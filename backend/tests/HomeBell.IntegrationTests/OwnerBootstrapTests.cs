using HomeBell.IntegrationTests.Infrastructure;
using HomeBell.Modules.Identity.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBell.IntegrationTests;

/// <summary><c>--invite-owner</c>: the first platform super admin of an empty deployment, and only the first.</summary>
public sealed class OwnerBootstrapTests(EmptyApiFactory factory) : IClassFixture<EmptyApiFactory>
{
    private async Task<bool> InviteAsync(string email, string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PlatformOwnerBootstrap>().InviteAsync(email, name, CancellationToken.None);
    }

    [Fact]
    public async Task Invites_the_first_owner_once_then_refuses()
    {
        Assert.True(await InviteAsync(" Owner@Example.test ", "First Owner"));

        var mail = Assert.Single(factory.Email.Sent, m => m.To == "owner@example.test");
        Assert.Contains("/reset-password?token=", mail.Body, StringComparison.Ordinal);
        var roles = await factory.ScalarAsAppAsync(
            "SELECT count(*) FROM identity.platform_role_assignment r JOIN identity.user_account u ON u.id = r.user_id " +
            "WHERE u.email = 'owner@example.test' AND r.role = 'platform.super_admin'", crossTenant: true);
        Assert.Equal(1L, roles);

        Assert.False(await InviteAsync("second@example.test", "Second Owner"));
        Assert.DoesNotContain(factory.Email.Sent, m => m.To == "second@example.test");

        // The link sets the first password (the invited account has none yet), then sign-in asks for the authenticator.
        var token = Uri.UnescapeDataString(System.Text.RegularExpressions.Regex.Match(mail.Body, @"token=(\S+)").Groups[1].Value);
        using var api = factory.Api();
        var reset = await api.PostAsync("/v1/auth/staff/password/reset", new { token, newPassword = "a-long-test-password" });
        Assert.Equal(204, reset.Status);
        var login = await api.PostAsync("/v1/auth/staff/login",
            new { email = "owner@example.test", password = "a-long-test-password", audience = "platform" });
        Assert.Equal(200, login.Status);
        Assert.Equal("mfa_enrollment_required", login["status"].GetString());
    }
}
