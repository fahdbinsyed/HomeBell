using System.Threading.RateLimiting;
using HomeBell.Api;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Http;
using HomeBell.BuildingBlocks.Infrastructure.Logging;
using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.Services.AddHomeBellLogging(config, builder.Environment);
builder.Services.AddHomeBellTelemetry(config, builder.Environment);
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddHomeBellPersistence(
    config.GetConnectionString("Database") ?? throw new InvalidOperationException("ConnectionStrings:Database is required."),
    config.GetConnectionString("DatabaseOwner"));
builder.Services.AddHomeBellAuth(config, config.GetConnectionString("Redis") ?? "localhost:6379");
builder.Services.ConfigureHttpJsonOptions(o => JsonDefaults.Configure(o.SerializerOptions));
builder.Services.AddRateLimiter(o =>
{
    var perMinute = config.GetValue("RateLimits:AuthPerMinute", 20);
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // School codes (ADR-0021): per phone and IP, plus a cap per IP so a made-up device id does not help. A school's
    // guardians share one IP, so the cap is high.
    var codePer10 = config.GetValue("RateLimits:SignInCodePer10Minutes", 10);
    var codeIpPer10 = config.GetValue("RateLimits:SignInCodePerIpPer10Minutes", 300);
    var claimPerMinute = config.GetValue("RateLimits:ClaimStatusPerMinute", 6);
    static string Ip(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    static string IpAndDevice(HttpContext http) => $"{Ip(http)}|{(Guid.TryParse(http.Request.Headers["X-Device-Id"].ToString(), out var d) ? d : Guid.Empty)}";
    o.AddPolicy("sign-in-code", http => RateLimitPartition.GetFixedWindowLimiter(IpAndDevice(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = codePer10, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
    o.AddPolicy("claim-status", http => RateLimitPartition.GetFixedWindowLimiter(IpAndDevice(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = claimPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName is "sign-in-code" or "claim-status"
            ? RateLimitPartition.GetFixedWindowLimiter(Ip(http), _ => new FixedWindowRateLimiterOptions { PermitLimit = codeIpPer10, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 })
            : RateLimitPartition.GetNoLimiter(string.Empty));
    o.OnRejected = (ctx, ct) => new ValueTask(ProblemWriter.WriteAsync(ctx.HttpContext, ErrorCodes.RateLimited,
        meta: new Dictionary<string, object?> { ["retryAfterSeconds"] = 60 }));
});
// Rate limits and OTP per-IP limits key on the client IP. Behind a load balancer or the web BFF the API
// must trust that hop's X-Forwarded-For, or every request looks like it comes from the proxy.
var trustedProxies = config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
var trustedNetworks = config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = config.GetValue("ForwardedHeaders:ForwardLimit", 1);
    foreach (var ip in trustedProxies)
    {
        o.KnownProxies.Add(System.Net.IPAddress.Parse(ip));
    }

    foreach (var cidr in trustedNetworks)
    {
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
    }
});
builder.Services.AddModules(config, Modules.All);
builder.Services.AddScoped<DevSeeder>();

var app = builder.Build();

// Fail at startup, not on the first sign-in, when Sms:Provider names a gateway that is not registered.
_ = app.Services.GetRequiredService<HomeBell.Modules.Identity.Contracts.IOtpSender>();

app.UseForwardedHeaders();
app.UseSerilogRequestLogging();
app.UseContractProblems();
app.UseCors(); // the TV display app calls /v1/display/* cross-origin (policy on those endpoints only)
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseIdempotency();
app.Use(async (http, next) =>
{
    await next(http);
    // Audit rows written by handlers that did not SaveChanges afterwards.
    await http.RequestServices.GetRequiredService<AuditWriter>().FlushAsync(http.RequestAborted);
});

app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
// Readiness for the load balancer: the database (application role) and Redis answer. No details on failure.
app.MapGet("/health/ready", async (HomeBellDataSources db, StackExchange.Redis.IConnectionMultiplexer redis, CancellationToken ct) =>
{
    try
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        await using (var cmd = db.App.CreateCommand("SELECT 1"))
        {
            await cmd.ExecuteScalarAsync(timeout.Token);
        }

        await redis.GetDatabase().PingAsync().WaitAsync(timeout.Token);
        return Results.Ok(new { status = "ready" });
    }
    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
    {
        LogHelper.WriteLine(AppLogLevel.Warning, Guid.CreateVersion7(), $"Readiness check failed: {ex.GetType().Name}");
        return Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});
app.MapModules(Modules.All);

if (config.GetValue("Database:MigrateOnStartup", app.Environment.IsDevelopment()) || args.Contains("--migrate"))
{
    await app.Services.GetRequiredService<DatabaseMigrator>().MigrateAsync(CancellationToken.None);
    if (config.GetValue("Seed:Demo", false))
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DevSeeder>().SeedAsync(CancellationToken.None);
    }

    if (args.Contains("--migrate"))
    {
        return 0;
    }
}

// One-off on a new deployment: `--invite-owner <email> <full name>` emails the first platform super admin an
// invitation, then exits. It refuses (exit 1) once any super admin exists.
var ownerArg = Array.IndexOf(args, "--invite-owner");
if (ownerArg >= 0)
{
    if (args.Length < ownerArg + 3)
    {
        Console.Error.WriteLine("Usage: --invite-owner <email> <full name>");
        return 2;
    }

    await using var scope = app.Services.CreateAsyncScope();
    var invited = await scope.ServiceProvider.GetRequiredService<HomeBell.Modules.Identity.Infrastructure.PlatformOwnerBootstrap>()
        .InviteAsync(args[ownerArg + 1], string.Join(' ', args[(ownerArg + 2)..]), CancellationToken.None);
    LogHelper.WriteLine(invited ? AppLogLevel.Info : AppLogLevel.Warning, Guid.CreateVersion7(),
        invited ? "First platform owner invited; the invitation email has been sent" : "Not invited: a platform super admin already exists");
    return invited ? 0 : 1;
}

if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing") && trustedProxies.Length == 0 && trustedNetworks.Length == 0)
{
    LogHelper.WriteLine(AppLogLevel.Warning, Guid.CreateVersion7(),
        "ForwardedHeaders:KnownProxies/KnownNetworks are empty: behind a proxy every client shares the proxy IP for rate limits");
}

LogHelper.WriteLine(AppLogLevel.Info, Guid.CreateVersion7(), $"HomeBell API starting ({app.Environment.EnvironmentName})");
await app.RunAsync();
return 0;

/// <summary>Entry point marker for WebApplicationFactory in integration tests.</summary>
public partial class Program;
