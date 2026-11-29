using System.Xml.Linq;
using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace HomeBell.Modules.Identity.Infrastructure;

/// <summary>
/// Data Protection key ring in <c>identity.data_protection_key</c>, so every API instance and every restart share one
/// ring. Staff TOTP secrets, staff sign-in step tokens and device conflict tokens are protected with it; a key ring kept
/// inside a container would be lost on each deploy. Insert only: old keys must stay to decrypt older secrets.
/// </summary>
internal sealed class DataProtectionKeyStore(HomeBellDataSources sources) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var cmd = sources.App.CreateCommand("SELECT xml FROM identity.data_protection_key ORDER BY id");
        using var reader = cmd.ExecuteReader();
        var keys = new List<XElement>();
        while (reader.Read())
        {
            keys.Add(XElement.Parse(reader.GetString(0)));
        }

        return keys;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        using var cmd = sources.App.CreateCommand("INSERT INTO identity.data_protection_key (friendly_name, xml) VALUES ($1, $2)");
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter { Value = friendlyName ?? string.Empty });
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter { Value = element.ToString(SaveOptions.DisableFormatting) });
        cmd.ExecuteNonQuery();
    }
}
