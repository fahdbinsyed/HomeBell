using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using HomeBell.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HomeBell.IntegrationTests;

/// <summary>
/// Outside Development the Data Protection key ring lives in Postgres, so staff TOTP secrets and conflict tokens
/// survive a redeploy and work across instances.
/// </summary>
public sealed class DataProtectionKeyTests(ApiFactory factory)
{
    [Fact]
    public async Task A_new_instance_reads_secrets_protected_by_the_running_one()
    {
        const string purpose = "hb.tests.key-ring";
        var protectedValue = factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(purpose).Protect("totp-secret");

        var repository = factory.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository;
        Assert.NotNull(repository);
        Assert.Equal("DataProtectionKeyStore", repository.GetType().Name);

        // A fresh provider with no in-memory state, reading the same table: what a restarted or second API sees.
        var other = new ServiceCollection();
        other.AddDataProtection().SetApplicationName("HomeBell");
        other.Configure<KeyManagementOptions>(o => o.XmlRepository = repository);
        await using var sp = other.BuildServiceProvider();
        Assert.Equal("totp-secret", sp.GetRequiredService<IDataProtectionProvider>().CreateProtector(purpose).Unprotect(protectedValue));

        // The keys are rows, not files.
        await using var cmd = factory.Services.GetRequiredService<HomeBellDataSources>().App.CreateCommand("SELECT count(*) FROM identity.data_protection_key");
        Assert.True((long)(await cmd.ExecuteScalarAsync())! >= 1);
    }
}
