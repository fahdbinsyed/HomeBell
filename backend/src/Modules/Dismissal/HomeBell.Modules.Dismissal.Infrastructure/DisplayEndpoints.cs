using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Http;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Dismissal.Domain;
using HomeBell.Modules.Platform.Contracts;
using HomeBell.Modules.Schools.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using P = HomeBell.BuildingBlocks.Domain.Contract.Permission;

namespace HomeBell.Modules.Dismissal.Infrastructure;

public sealed record DisplayListDto(IReadOnlyList<DisplayDto> Items);

public sealed record PairDisplayBody(string? PairingCode, string? Name, string? Zone);

/// <summary>PATCH body; <c>zone: null</c> clears it, so presence is tracked with JsonElement.</summary>
public sealed record UpdateDisplayBody(string? Name, JsonElement? Zone);

public sealed record CreatePairingSessionBody(string? AppVersion);

public sealed record PairingSessionDto(Guid PairingSessionId, string PairingCode, string PollSecret, DateTimeOffset ExpiresAt, int PollIntervalSeconds);

public sealed record PairingSessionStatusDto(string Status, string? DisplayToken, Guid? DisplayId, Guid? TenantId);

public sealed record DisplayFeedSettingsDto(string SchoolName, int FollowUpAfterMinutes, string? LogoUrl, string? PrimaryColor, string Theme, string Language);

public sealed record DisplayFeedDto(Guid TenantId, Guid DisplayId, string DisplayName, DateOnly QueueDate, long Seq, IReadOnlyList<DisplayItemDto> Items,
    IReadOnlyList<string> ClassLabels, DisplayFeedSettingsDto Settings, DateTimeOffset GeneratedAt);

public sealed record DisplayEventDto(Guid EventId, string Type, long Seq, DateOnly QueueDate, DateTimeOffset OccurredAt, JsonElement? Item, Guid? ItemId);

public sealed record DisplayEventPageDto(IReadOnlyList<DisplayEventDto> Events, long LatestSeq, bool HasMore);

public sealed record DisplayHeartbeatBody(string? AppVersion, long? LastSeq);

public sealed record DisplayHeartbeatDto(DateTimeOffset ServerTime, string? RotatedToken);

/// <summary>
/// Display-token authentication for /v1/display/* and /hubs/display (ADR-0013). The token identifies the
/// tenant, so the lookup runs cross-tenant; the request is then scoped to that tenant.
/// </summary>
internal sealed class DisplayAuthenticator(DismissalDbContext db, ITenantContext tenant, ITenantDirectory tenants, IEntitlements entitlements, IClock clock)
{
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<Display> AuthenticateAsync(HttpRequest request, CancellationToken ct)
    {
        var auth = request.Headers.Authorization.ToString();
        var token = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth[7..].Trim() : null;
        var (display, code, meta) = await CheckAsync(token, ct);
        if (display is null)
        {
            throw Problem.Of(code!, meta: meta);
        }

        // Online status: record activity at most every 30 s.
        if (display.LastHeartbeatAt is not { } last || last < clock.UtcNow.AddSeconds(-30))
        {
            display.Heartbeat(clock.UtcNow, null);
            await db.SaveChangesAsync(ct);
        }

        return display;
    }

    public async Task<Display?> TryAuthenticateAsync(string? token, CancellationToken ct) => (await CheckAsync(token, ct)).Display;

    private async Task<(Display? Display, string? Code, Dictionary<string, object?>? Meta)> CheckAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return (null, ErrorCodes.Unauthenticated, null);
        }

        Display? d;
        var hash = Hash(token);
        using (tenant.CrossTenant("display token lookup (the token identifies the tenant)"))
        {
            d = await db.Displays.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        }

        if (d is null)
        {
            return (null, ErrorCodes.Unauthenticated, null);
        }

        if (d.State == DisplayState.Revoked)
        {
            return (null, ErrorCodes.DisplayRevoked, null);
        }

        var info = await tenants.FindAsync(d.TenantId, ct);
        if (info is null || info.OperationalMode != OperationalMode.Full)
        {
            return (null, ErrorCodes.TenantNotOperational, new() { ["state"] = info?.State, ["operationalMode"] = info?.OperationalMode });
        }

        if (!await entitlements.HasFeatureAsync(d.TenantId, FeatureKey.DismissalDisplay, ct))
        {
            return (null, ErrorCodes.FeatureNotEntitled, new() { ["feature"] = FeatureKey.DismissalDisplay });
        }

        tenant.SetTenant(d.TenantId);
        return (d, null, null);
    }
}

internal static class DisplayEndpoints
{
    public const string CorsPolicy = "display-app";

    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        MapSchoolSide(endpoints.MapGroup("/v1/t/{tenantId:guid}/displays"));
        MapDisplaySide(endpoints.MapGroup("/v1/display").RequireCors(CorsPolicy));
    }

    private static void MapSchoolSide(RouteGroupBuilder g)
    {
        g.MapGet("", async (DismissalDbContext db, PickupViews views, CancellationToken ct) =>
        {
            var rows = await db.Displays.AsNoTracking().OrderBy(d => d.State).ThenBy(d => d.Name).ToListAsync(ct);
            return new DisplayListDto(rows.Select(views.Display).ToList());
        }).RequireTenantPermission(P.SchoolDisplaysManage);

        g.MapPost("/pair", async (Guid tenantId, PairDisplayBody b, ICurrentActor actor, DismissalDbContext db, PickupViews views, IEntitlements entitlements,
            IAuditWriter audit, IClock clock, CancellationToken ct) =>
        {
            new Validator().Required("pairingCode", b.PairingCode).Required("name", b.Name).ThrowIfInvalid();
            var name = b.Name!.Trim();
            if (name.Length is 0 or > 60 || b.Zone is { Length: > 40 })
            {
                throw Problem.Of(ErrorCodes.ValidationFailed, "Name must be 1–60 characters and zone at most 40.");
            }

            var code = new string(b.PairingCode!.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
            var now = clock.UtcNow;
            var session = await db.PairingSessions.Where(x => x.Code == code).OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct)
                ?? throw Problem.Of(ErrorCodes.PairingCodeInvalid);
            if (session.Status != PairingSessionStatus.Pending || session.ExpiresAt < now)
            {
                throw Problem.Of(ErrorCodes.PairingCodeExpired);
            }

            var ent = await entitlements.ResolveAsync(tenantId, ct);
            if (!ent.Features.Any(f => f.Key == FeatureKey.DismissalDisplay && f.Enabled))
            {
                throw Problem.Of(ErrorCodes.FeatureNotEntitled, meta: new Dictionary<string, object?> { ["feature"] = FeatureKey.DismissalDisplay });
            }

            var limit = ent.Limits.FirstOrDefault(l => l.Key == LimitKey.DisplaysMax);
            if (limit?.Value is { } max && (limit.Used ?? 0) >= max)
            {
                throw Problem.Of(ErrorCodes.DisplayLimitReached, meta: new Dictionary<string, object?> { ["limit"] = max });
            }

            var token = "hbd_" + Base64Url(RandomNumberGenerator.GetBytes(32));
            var actorType = actor.Type == ActorType.Support ? AuditActorType.Support : AuditActorType.User;
            var display = new Display(Guid.CreateVersion7(), tenantId, name, string.IsNullOrWhiteSpace(b.Zone) ? null : b.Zone.Trim(),
                DisplayAuthenticator.Hash(token), actorType, actor.Id, actor.DisplayName, session.AppVersion, now);
            db.Displays.Add(display);
            session.Pair(tenantId, display.Id, token);
            audit.Write(new AuditEntry(AuditAction.DisplayPaired, AuditOutcome.Success, "display", display.Id.ToString(),
                Data: new Dictionary<string, object?> { ["name"] = name }, TenantId: tenantId));
            await db.SaveChangesAsync(ct);
            return Results.Json(views.Display(display), JsonDefaults.Options, statusCode: StatusCodes.Status201Created);
        }).RequireTenantPermission(P.SchoolDisplaysManage, isWrite: true);

        g.MapPatch("/{displayId:guid}", async (Guid displayId, UpdateDisplayBody b, DismissalDbContext db, PickupViews views, CancellationToken ct) =>
        {
            var d = await db.Displays.FirstOrDefaultAsync(x => x.Id == displayId, ct) ?? throw Problem.NotFound();
            if (b.Name is not null)
            {
                var name = b.Name.Trim();
                if (name.Length is 0 or > 60)
                {
                    throw Problem.Of(ErrorCodes.ValidationFailed, "Name must be 1–60 characters.");
                }

                d.Rename(name);
            }

            if (b.Zone is { } z)
            {
                var zone = z.ValueKind == JsonValueKind.String ? z.GetString()?.Trim() : null;
                if (zone is { Length: > 40 })
                {
                    throw Problem.Of(ErrorCodes.ValidationFailed, "Zone can be at most 40 characters.");
                }

                d.SetZone(string.IsNullOrEmpty(zone) ? null : zone);
            }

            await db.SaveChangesAsync(ct);
            return views.Display(d);
        }).RequireTenantPermission(P.SchoolDisplaysManage, isWrite: true);

        g.MapPost("/{displayId:guid}/revoke", async (Guid tenantId, Guid displayId, DismissalDbContext db, PickupViews views, RealtimeOutbox outbox,
            IAuditWriter audit, IClock clock, CancellationToken ct) =>
        {
            var d = await db.Displays.FirstOrDefaultAsync(x => x.Id == displayId, ct) ?? throw Problem.NotFound();
            if (d.State != DisplayState.Revoked)
            {
                d.Revoke(clock.UtcNow);
                audit.Write(new AuditEntry(AuditAction.DisplayRevoked, AuditOutcome.Success, "display", d.Id.ToString(),
                    Data: new Dictionary<string, object?> { ["name"] = d.Name }, TenantId: tenantId));
                await db.SaveChangesAsync(ct);
                outbox.ToDisplays(tenantId, new EventEnvelope(Guid.CreateVersion7(), "display.revoked", tenantId, null, null, clock.UtcNow, new { displayId = d.Id }));
            }

            return views.Display(d);
        }).RequireTenantPermission(P.SchoolDisplaysManage, isWrite: true).FlushRealtime();
    }

    private static void MapDisplaySide(RouteGroupBuilder g)
    {
        g.MapPost("/pairing-sessions", async (HttpRequest req, DismissalDbContext db, IClock clock, CancellationToken ct) =>
        {
            var b = await GuardianPickupEndpoints.OptionalBodyAsync<CreatePairingSessionBody>(req, ct);
            var now = clock.UtcNow;
            string code;
            do
            {
                code = new string(RandomNumberGenerator.GetItems<char>(Crockford, 8));
            }
            while (await db.PairingSessions.AnyAsync(x => x.Code == code && x.Status == PairingSessionStatus.Pending && x.ExpiresAt > now, ct));

            var secret = Base64Url(RandomNumberGenerator.GetBytes(24));
            var appVersion = b?.AppVersion is { Length: > 0 } v ? v[..Math.Min(v.Length, 50)] : null;
            var s = new PairingSession(Guid.CreateVersion7(), code, DisplayAuthenticator.Hash(secret), appVersion, now.AddMinutes(10), now);
            db.PairingSessions.Add(s);
            await db.SaveChangesAsync(ct);
            return Results.Json(new PairingSessionDto(s.Id, code, secret, s.ExpiresAt, 3), JsonDefaults.Options, statusCode: StatusCodes.Status201Created);
        }).RequireRateLimiting("auth");

        g.MapGet("/pairing-sessions/{pairingSessionId:guid}", async (Guid pairingSessionId, HttpRequest req, DismissalDbContext db, IClock clock, CancellationToken ct) =>
        {
            var secret = req.Headers["X-Pairing-Secret"].ToString();
            var hash = DisplayAuthenticator.Hash(secret);
            var s = await db.PairingSessions.FirstOrDefaultAsync(x => x.Id == pairingSessionId, ct);
            if (s is null || string.IsNullOrEmpty(secret) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(s.PollSecretHash), Encoding.UTF8.GetBytes(hash)))
            {
                throw Problem.NotFound();
            }

            if (s.Status == PairingSessionStatus.Pending && s.ExpiresAt < clock.UtcNow)
            {
                s.Expire();
                await db.SaveChangesAsync(ct);
            }

            if (s.Status != PairingSessionStatus.Paired)
            {
                return new PairingSessionStatusDto(s.Status, null, null, null);
            }

            var token = s.TakeToken(); // handed over once
            await db.SaveChangesAsync(ct);
            return new PairingSessionStatusDto(PairingSessionStatus.Paired, token, s.DisplayId, s.TenantId);
        });

        g.MapGet("/feed", async (HttpRequest req, DisplayAuthenticator auth, DismissalDbContext db, ITenantDirectory tenants, ISchoolClassDirectory classes,
            PickupViews views, IClock clock, CancellationToken ct) =>
        {
            var d = await auth.AuthenticateAsync(req, ct);
            var date = await QueueEndpoints.TodayAsync(tenants, d.TenantId, clock, ct);
            var s = await views.SettingsAsync(d.TenantId, ct);
            var rows = await db.Pickups.AsNoTracking()
                .Where(p => p.QueueDate == date && (p.State == PickupRequestState.Requested || p.State == PickupRequestState.SentOut))
                .OrderBy(p => p.RequestedAt).ThenBy(p => p.Id)
                .ToListAsync(ct);
            return new DisplayFeedDto(d.TenantId, d.Id, d.Name, date, await db.LatestSeqAsync(d.TenantId, date, ct),
                rows.Select(p => PickupViews.DisplayItem(p, s)).ToList(),
                PickupViews.ClassLabels(s, await classes.ListAsync(d.TenantId, ct)),
                new DisplayFeedSettingsDto(s.SchoolName, s.RequestedStaleMinutes, s.LogoUrl, s.PrimaryColor, s.DisplayTheme, s.DefaultLanguage),
                clock.UtcNow);
        });

        g.MapGet("/feed/events", async (DateOnly? queueDate, long? afterSeq, HttpRequest req, DisplayAuthenticator auth, DismissalDbContext db,
            ITenantDirectory tenants, IClock clock, CancellationToken ct) =>
        {
            var d = await auth.AuthenticateAsync(req, ct);
            var date = queueDate ?? await QueueEndpoints.TodayAsync(tenants, d.TenantId, clock, ct);
            var (events, latest) = await QueueEndpoints.CatchUpAsync(db, d.TenantId, date, Math.Max(0, afterSeq ?? 0), ct);
            return new DisplayEventPageDto(events.Select(e => e.DisplayItemJson is { } json
                    ? new DisplayEventDto(e.Id, "display.item.upserted", e.Seq, date, e.OccurredAt, JsonDocument.Parse(json).RootElement, null)
                    : new DisplayEventDto(e.Id, "display.item.removed", e.Seq, date, e.OccurredAt, null, e.PickupRequestId)).ToList(),
                latest, false);
        });

        g.MapPost("/heartbeat", async (HttpRequest req, DisplayAuthenticator auth, DismissalDbContext db, IClock clock, CancellationToken ct) =>
        {
            var b = await GuardianPickupEndpoints.OptionalBodyAsync<DisplayHeartbeatBody>(req, ct);
            var d = await auth.AuthenticateAsync(req, ct);
            var appVersion = b?.AppVersion is { Length: > 0 } v ? v[..Math.Min(v.Length, 50)] : null;
            d.Heartbeat(clock.UtcNow, appVersion);
            await db.SaveChangesAsync(ct);
            return new DisplayHeartbeatDto(clock.UtcNow, null);
        });
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
