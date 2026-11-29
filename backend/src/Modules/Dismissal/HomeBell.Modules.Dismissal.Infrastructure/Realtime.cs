using System.Security.Cryptography;
using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Dismissal.Domain;
using HomeBell.Modules.Identity.Contracts;
using HomeBell.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace HomeBell.Modules.Dismissal.Infrastructure;

/// <summary>Realtime envelope (realtime.asyncapi.yaml EventEnvelope). Delivered through the client method <c>event</c>.</summary>
public sealed record EventEnvelope(Guid EventId, string Type, Guid? TenantId, DateOnly? QueueDate, long? Seq, DateTimeOffset OccurredAt, object Data)
{
    public int Version => 1;
}

public sealed record JoinTenantQueueArgs(Guid TenantId, DateOnly? QueueDate, long? LastSeq);

public sealed record JoinTenantQueueResult(DateOnly QueueDate, long LatestSeq, string CatchUp);

public sealed record SubscribeClassesArgs(Guid TenantId, IReadOnlyList<Guid> ClassIds);

public sealed record DisplayHelloArgs(long? LastSeq, string? AppVersion);

public static class RealtimeGroups
{
    public static string Queue(Guid tenantId) => $"t:{tenantId}:queue";

    public static string Display(Guid tenantId) => $"t:{tenantId}:display";

    public static string User(Guid userId) => $"u:{userId}";

    /// <summary>One guardian session (one device): <c>session.revoked</c> must not reach the other device.</summary>
    public static string Session(Guid sessionId) => $"s:{sessionId}";
}

/// <summary>
/// Realtime messages produced inside a unit of work, sent only after it commits (a rolled-back change must
/// not reach screens). The database stays the source of truth: anything lost is recovered by catch-up.
/// </summary>
internal sealed class RealtimeOutbox(
    IHubContext<QueueHub> queue,
    IHubContext<DisplayHub> display,
    IHubContext<GuardianHub> guardian,
    ILogger<RealtimeOutbox> logger)
{
    private readonly List<(string Hub, string Group, EventEnvelope Envelope)> _pending = [];

    public void ToQueue(Guid tenantId, EventEnvelope e) => _pending.Add(("queue", RealtimeGroups.Queue(tenantId), e));

    public void ToDisplays(Guid tenantId, EventEnvelope e) => _pending.Add(("display", RealtimeGroups.Display(tenantId), e));

    public void ToUser(Guid userId, EventEnvelope e) => _pending.Add(("guardian", RealtimeGroups.User(userId), e));

    public void Discard() => _pending.Clear();

    public async Task FlushAsync(CancellationToken ct)
    {
        var batch = _pending.ToList();
        _pending.Clear();
        foreach (var (hub, group, envelope) in batch)
        {
            try
            {
                var clients = hub switch
                {
                    "queue" => queue.Clients.Group(group),
                    "display" => display.Clients.Group(group),
                    _ => guardian.Clients.Group(group),
                };
                await clients.SendAsync("event", envelope, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Delivery is best effort; clients catch up over HTTP.
                logger.LogWarning(ex, "Realtime publish failed for {Type} to {Group}", envelope.Type, group);
            }
        }
    }
}

internal sealed record TicketClaims(Guid UserId, Guid SessionId, string Kind, string Scope, string Name, Guid? SupportTenantId, string Hub);

/// <summary>Single-use, 60-second realtime tickets for web staff (the browser never holds the access token).</summary>
internal sealed class RealtimeTickets(IConnectionMultiplexer redis)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private static RedisKey Key(string ticket) => $"hb:rt-ticket:{Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ticket)))}";

    public async Task<string> IssueAsync(TicketClaims claims)
    {
        var ticket = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        await redis.GetDatabase().StringSetAsync(Key(ticket), JsonSerializer.Serialize(claims, JsonDefaults.Options), Lifetime);
        return ticket;
    }

    /// <summary>Returns the claims once; the ticket is deleted on first use.</summary>
    public async Task<TicketClaims?> RedeemAsync(string? ticket, string hub)
    {
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return null;
        }

        var raw = await redis.GetDatabase().StringGetDeleteAsync(Key(ticket));
        if (raw.IsNullOrEmpty)
        {
            return null;
        }

        var claims = JsonSerializer.Deserialize<TicketClaims>(raw.ToString(), JsonDefaults.Options);
        return claims?.Hub == hub ? claims : null;
    }
}

/// <summary>ICurrentActor for a hub connection opened with a realtime ticket.</summary>
internal sealed class TicketActor(TicketClaims c) : ICurrentActor
{
    public bool IsAuthenticated => true;

    public ActorType Type => c.Kind == HomeBell.BuildingBlocks.Domain.Contract.SessionKind.Support ? ActorType.Support : ActorType.User;

    public Guid? Id => c.UserId;

    public string DisplayName => c.Name;

    public Guid? SessionId => c.SessionId;

    public Guid? DeviceId => null;

    public string? SessionKind => c.Kind;

    public string? Scope => c.Scope;

    public IReadOnlyCollection<string> PlatformRoles => [];

    public Guid? SupportTenantId => c.SupportTenantId;

    public string? IpAddress => null;

    public string? UserAgent => null;

    public string RequestId => "realtime";
}

/// <summary>Staff live queue (/hubs/queue). Connect with <c>?access_token=&lt;realtime ticket&gt;</c>.</summary>
public sealed class QueueHub(IServiceProvider services) : Hub
{
    private const string ClaimsKey = "hb.claims";

    public override async Task OnConnectedAsync()
    {
        var ticket = Context.GetHttpContext()!.Request.Query["access_token"].ToString();
        var claims = await services.GetRequiredService<RealtimeTickets>().RedeemAsync(ticket, "queue");
        if (claims is null || await services.GetRequiredService<ISessionRevocationList>().IsRevokedAsync(claims.SessionId, Context.ConnectionAborted))
        {
            Context.Abort();
            return;
        }

        Context.Items[ClaimsKey] = claims;
        await base.OnConnectedAsync();
    }

    /// <summary>Re-validates staff access to the tenant, then joins its queue group.</summary>
    public async Task<JoinTenantQueueResult> JoinTenantQueue(JoinTenantQueueArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (Context.Items[ClaimsKey] is not TicketClaims claims)
        {
            throw new HubException(ErrorCodes.Unauthenticated);
        }

        var access = await services.GetRequiredService<ITenantAccessResolver>().ResolveAsync(new TicketActor(claims), args.TenantId, Context.ConnectionAborted);
        if (access is null || !access.Permissions.Contains(Permission.SchoolQueueRead, StringComparer.Ordinal))
        {
            throw new HubException(ErrorCodes.NotFound);
        }

        var today = await TodayAsync(services, args.TenantId, Context.ConnectionAborted);
        var db = services.GetRequiredService<DismissalDbContext>();
        long latest;
        using (services.GetRequiredService<ITenantContext>().Scope(args.TenantId))
        {
            latest = await db.LatestSeqAsync(args.TenantId, today, Context.ConnectionAborted);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Queue(args.TenantId));
        return new JoinTenantQueueResult(today, latest, CatchUp(args.QueueDate, args.LastSeq, today, latest));
    }

    /// <summary>Class narrowing is applied client-side for now; the call validates access and succeeds.</summary>
    public Task SubscribeClasses(SubscribeClassesArgs args) => Task.CompletedTask;

    internal static string CatchUp(DateOnly? clientDate, long? lastSeq, DateOnly today, long latest)
    {
        if (lastSeq is null || (clientDate is { } d && d != today) || lastSeq > latest)
        {
            return "snapshot";
        }

        if (lastSeq == latest)
        {
            return "none";
        }

        return latest - lastSeq <= QueueEndpoints.MaxCatchUp ? "events" : "snapshot";
    }

    internal static async Task<DateOnly> TodayAsync(IServiceProvider services, Guid tenantId, CancellationToken ct)
    {
        var info = await services.GetRequiredService<ITenantDirectory>().FindAsync(tenantId, ct);
        return TenantTime.Local(info?.Timezone ?? "UTC", services.GetRequiredService<IClock>().UtcNow).Date;
    }
}

/// <summary>TV display board (/hubs/display). Connect with <c>?access_token=&lt;display token&gt;</c>.</summary>
public sealed class DisplayHub(IServiceProvider services) : Hub
{
    private const string DisplayKey = "hb.display";

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext()!;
        var token = http.Request.Query["access_token"].ToString();
        var display = await services.GetRequiredService<DisplayAuthenticator>().TryAuthenticateAsync(token, Context.ConnectionAborted);
        if (display is null)
        {
            Context.Abort();
            return;
        }

        Context.Items[DisplayKey] = (display.Id, display.TenantId);
        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Display(display.TenantId));
        await base.OnConnectedAsync();
    }

    public async Task<JoinTenantQueueResult> Hello(DisplayHelloArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (Context.Items[DisplayKey] is not (Guid _, Guid tenantId))
        {
            throw new HubException(ErrorCodes.Unauthenticated);
        }

        var today = await QueueHub.TodayAsync(services, tenantId, Context.ConnectionAborted);
        long latest;
        using (services.GetRequiredService<ITenantContext>().Scope(tenantId))
        {
            latest = await services.GetRequiredService<DismissalDbContext>().LatestSeqAsync(tenantId, today, Context.ConnectionAborted);
        }

        return new JoinTenantQueueResult(today, latest, QueueHub.CatchUp(today, args.LastSeq, today, latest));
    }
}

/// <summary>
/// Guardian app (/hubs/guardian). Connect with <c>?access_token=&lt;guardian access token&gt;</c>. The device
/// binding is the token's <c>did</c> claim: a WebSocket upgrade cannot carry <c>X-Device-Id</c>, and the
/// token was issued to that install.
/// </summary>
[Microsoft.AspNetCore.Authorization.Authorize] // a missing or invalid guardian JWT is refused before the WebSocket upgrade
public sealed class GuardianHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        // Authenticated by the JWT handler from the access_token query value (/hubs/* only).
        var user = Context.User;
        if (user?.Identity?.IsAuthenticated != true
            || user.FindFirst(HomeBellClaims.Kind)?.Value != SessionKind.Guardian
            || !Guid.TryParse(user.FindFirst(HomeBellClaims.Subject)?.Value, out var userId))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.User(userId));
        if (Guid.TryParse(user.FindFirst(HomeBellClaims.Session)?.Value, out var sessionId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Session(sessionId));
        }

        await base.OnConnectedAsync();
    }
}

/// <summary>Sends <c>session.revoked</c> to the device of each revoked guardian session (device transfer, ADR-0009).</summary>
internal sealed class SessionRevocationNotifier(IHubContext<GuardianHub> guardian, IClock clock, ILogger<SessionRevocationNotifier> logger) : ISessionRevocationNotifier
{
    public async Task SessionsRevokedAsync(IReadOnlyList<Guid> sessionIds, string reason, CancellationToken cancellationToken)
    {
        foreach (var id in sessionIds)
        {
            try
            {
                var e = new EventEnvelope(Guid.CreateVersion7(), "session.revoked", null, null, null, clock.UtcNow, new { sessionId = id, reason });
                await guardian.Clients.Group(RealtimeGroups.Session(id)).SendAsync("event", e, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best effort: the revoked session's next API call gets 401 anyway.
                logger.LogWarning(ex, "session.revoked publish failed");
            }
        }
    }
}

/// <summary><c>guardian.access.changed</c> to every device of that user (the app refreshes /me/children).</summary>
internal sealed class GuardianAccessNotifier(IHubContext<GuardianHub> guardian, IClock clock, ILogger<GuardianAccessNotifier> logger) : HomeBell.Modules.Guardians.Contracts.IGuardianAccessNotifier
{
    public async Task AccessChangedAsync(HomeBell.Modules.Guardians.Contracts.GuardianAccessChange change, CancellationToken cancellationToken)
    {
        try
        {
            var e = new EventEnvelope(Guid.CreateVersion7(), "guardian.access.changed", change.TenantId, null, null, clock.UtcNow,
                new { tenantId = change.TenantId, guardianId = change.GuardianId, state = change.State, reasonCode = change.ReasonCode });
            await guardian.Clients.Group(RealtimeGroups.User(change.UserId)).SendAsync("event", e, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best effort: the app sees the new state on its next /me/children call.
            logger.LogWarning(ex, "guardian.access.changed publish failed");
        }
    }
}

public sealed record RealtimeTicketRequest(string? Hub);

public sealed record RealtimeTicketDto(string Ticket, DateTimeOffset ExpiresAt, string HubUrl);

internal static class RealtimeEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/v1/auth/realtime-tickets", async (RealtimeTicketRequest b, HttpRequest req, ICurrentActor actor, RealtimeTickets tickets, DismissalOptions options, IClock clock) =>
        {
            new Validator().Required("hub", b.Hub).ThrowIfInvalid();
            if (b.Hub is not ("queue" or "guardian"))
            {
                throw Problem.Of(ErrorCodes.ValidationFailed, "Unknown hub.");
            }

            var expected = b.Hub == "queue" ? new[] { SessionKind.Staff, SessionKind.Support } : [SessionKind.Guardian];
            if (!expected.Contains(actor.SessionKind, StringComparer.Ordinal))
            {
                throw Problem.Forbidden("This session cannot open that hub.");
            }

            var ticket = await tickets.IssueAsync(new TicketClaims(actor.Id!.Value, actor.SessionId!.Value, actor.SessionKind!, actor.Scope!, actor.DisplayName, actor.SupportTenantId, b.Hub));
            var baseUrl = (options.PublicApiBaseUrl ?? $"{req.Scheme}://{req.Host}").TrimEnd('/');
            return new RealtimeTicketDto(ticket, clock.UtcNow.Add(RealtimeTickets.Lifetime), $"{baseUrl}/hubs/{b.Hub}");
        }).RequireSession([SessionKind.Staff, SessionKind.Support, SessionKind.Guardian], [SessionScope.Full, SessionScope.SupportReadOnly]);

        endpoints.MapHub<QueueHub>("/hubs/queue", o => o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets);
        endpoints.MapHub<DisplayHub>("/hubs/display", o => o.Transports =
            Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets | Microsoft.AspNetCore.Http.Connections.HttpTransportType.ServerSentEvents)
            .RequireCors(DisplayEndpoints.CorsPolicy);
        endpoints.MapHub<GuardianHub>("/hubs/guardian", o => o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets);
    }
}
