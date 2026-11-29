using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HomeBell.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.Serialization;

namespace HomeBell.IntegrationTests;

/// <summary>
/// Every operation in packages/contracts/bundled/openapi.v1.yaml is served by the API, except the ones in
/// <see cref="KnownMissing"/> (the backend backlog, tagged by delivery phase). The test fails when an
/// operation is added to the contract without an endpoint, and when a backlog entry gets implemented
/// (remove it from the list), so the list stays accurate.
/// </summary>
public sealed partial class ContractCoverageTests(ApiFactory factory)
{
    /// <summary>"METHOD /path" in contract spelling. Keep sorted; the comment says which phase delivers it.</summary>
    private static readonly HashSet<string> KnownMissing =
    [
    ];

    [Fact]
    public void Every_contract_operation_has_an_endpoint_or_is_a_known_gap()
    {
        var served = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(m => Key(m, e.RoutePattern.RawText ?? "")))
            .ToHashSet();

        var contract = ContractOperations().ToDictionary(Key, c => c);
        var missing = contract.Keys.Where(k => !served.Contains(k)).Select(k => contract[k]).Order().ToList();

        var unexpected = missing.Where(m => !KnownMissing.Contains(m)).ToList();
        var implemented = KnownMissing.Where(k => !missing.Contains(k)).Order().ToList();

        Assert.True(unexpected.Count == 0 && implemented.Count == 0,
            $"Contract operations without an endpoint (add an endpoint or list them in KnownMissing):\n  {string.Join("\n  ", unexpected)}\n" +
            $"KnownMissing entries that are now served (remove them):\n  {string.Join("\n  ", implemented)}");
    }

    private static IEnumerable<string> ContractOperations()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "contract", "openapi.v1.yaml");
        var yaml = new DeserializerBuilder().Build().Deserialize<object>(File.ReadAllText(path));
        var spec = JsonNode.Parse(new SerializerBuilder().JsonCompatible().Build().Serialize(yaml))!.AsObject();
        foreach (var (route, item) in spec["paths"]!.AsObject())
        {
            foreach (var (method, _) in item!.AsObject())
            {
                if (method is "get" or "post" or "put" or "patch" or "delete")
                {
                    yield return $"{method.ToUpperInvariant()} {route}";
                }
            }
        }
    }

    private static string Key(string op)
    {
        var space = op.IndexOf(' ', StringComparison.Ordinal);
        return Key(op[..space], op[(space + 1)..]);
    }

    /// <summary>Route parameters and constraints are compared by position only: /v1/t/{tenantId:guid} == /v1/t/{tenantId}.</summary>
    private static string Key(string method, string route) =>
        $"{method.ToUpperInvariant()} {Parameter().Replace("/" + route.Trim('/'), "{}")}";

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();
}
