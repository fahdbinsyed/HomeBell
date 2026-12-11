using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace HomeBell.Api;

/// <summary>
/// OpenTelemetry traces and metrics over OTLP (Phase 7 observability). Off unless an endpoint is configured
/// (<c>Telemetry:OtlpEndpoint</c> or the standard <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>), so local runs and tests export nothing.
/// Spans carry routes, never phone numbers, tokens or query strings.
/// </summary>
internal static class Telemetry
{
    public const string ServiceName = "homebell-api";

    public static IServiceCollection AddHomeBellTelemetry(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        var endpoint = config["Telemetry:OtlpEndpoint"] ?? config["OTEL_EXPORTER_OTLP_ENDPOINT"];
        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            return services;
        }

        var region = config["Telemetry:Region"]; // e.g. ksa / india: each pilot is hosted and observed in its own region
        services.AddOpenTelemetry()
            .ConfigureResource(r =>
            {
                r.AddService(ServiceName, serviceVersion: typeof(Telemetry).Assembly.GetName().Version?.ToString());
                r.AddAttributes([new("deployment.environment.name", env.EnvironmentName), .. region is null ? [] : new[] { new KeyValuePair<string, object>("cloud.region", region) }]);
            })
            .WithTracing(t => t
                .AddAspNetCoreInstrumentation(o =>
                {
                    o.Filter = http => !http.Request.Path.StartsWithSegments("/health");
                    o.EnrichWithHttpRequest = (activity, _) => activity.SetTag("url.query", null);
                })
                // Not traced: the exporter itself, and APNs (the device token is in the URL path).
                .AddHttpClientInstrumentation(o => o.FilterHttpRequestMessage = r => r.RequestUri is { } u
                    && !u.AbsolutePath.Contains("/otlp", StringComparison.OrdinalIgnoreCase)
                    && !u.Host.EndsWith("push.apple.com", StringComparison.OrdinalIgnoreCase))
                .AddSource("Npgsql")
                .AddOtlpExporter(o => o.Endpoint = uri))
            .WithMetrics(m => m
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter("Npgsql")
                .AddOtlpExporter(o => o.Endpoint = uri));
        return services;
    }
}
