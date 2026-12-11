using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Http;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Dismissal.Contracts;
using HomeBell.Modules.Dismissal.Domain;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Platform.Contracts;
using HomeBell.Modules.Schools.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBell.Modules.Dismissal.Infrastructure;

public sealed record DeviceLocationDto(double Lat, double Lng, double AccuracyMeters, DateTimeOffset? CapturedAt);

public sealed record CreatePickupRequestBody(Guid? TenantId, List<Guid>? StudentIds, string? Note, DeviceLocationDto? Location);

public sealed record PickupRejectionDto(Guid StudentId, string Code, Guid? ExistingRequestId, string? Detail = null);

public sealed record CreatePickupResultDto(IReadOnlyList<GuardianPickupRequestDto> Created, IReadOnlyList<PickupRejectionDto> Rejected);

public sealed record GuardianCancelBody(string? Reason);

/// <summary>Guardian app pickup requests (/v1/me/pickup-requests, 06-state-machines §1).</summary>
internal static class GuardianPickupEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var me = endpoints.MapGroup("/v1/me/pickup-requests");

        me.MapGet("", async (Guid? tenantId, Guid? studentId, DateTimeOffset? from, DateTimeOffset? to, int? limit, string? cursor,
            ICurrentActor actor, IGuardianProfileDirectory profiles, IGuardianLinks links, DismissalDbContext db, ITenantContext tenant, PickupViews views, CancellationToken ct) =>
        {
            var userId = actor.Id!.Value;
            var mine = await profiles.ForUserAsync(userId, ct);
            var linked = await links.StudentsOfGuardiansAsync(mine.Select(p => p.GuardianId).ToList(), ct);
            var tenantIds = linked.Select(l => l.TenantId).Distinct().ToList();
            var studentIds = linked.Select(l => l.StudentId).Distinct().ToList();
            var take = Paging.Limit(limit);
            var offset = Paging.Offset(cursor);
            List<PickupRequest> rows;
            using (tenant.CrossTenant("guardian's own pickup history across their schools"))
            {
                var q = db.Pickups.AsNoTracking().Where(p => tenantIds.Contains(p.TenantId) && studentIds.Contains(p.StudentId));
                if (tenantId is { } t)
                {
                    q = q.Where(p => p.TenantId == t);
                }

                if (studentId is { } s)
                {
                    q = q.Where(p => p.StudentId == s);
                }

                if (from is { } f)
                {
                    q = q.Where(p => p.RequestedAt >= f);
                }

                if (to is { } u)
                {
                    q = q.Where(p => p.RequestedAt <= u);
                }

                rows = await q.OrderByDescending(p => p.RequestedAt).Skip(offset).Take(take + 1).ToListAsync(ct);
            }

            var items = await GuardianViewsAsync(rows.Take(take).ToList(), userId, db, tenant, views, ct);
            return new Page<GuardianPickupRequestDto>(items, Paging.Next(offset, take, rows.Count), take);
        }).RequireGuardian();

        me.MapPost("", async (CreatePickupRequestBody b, ICurrentActor actor, IGuardianProfileDirectory profiles, IGuardianLinks links, IStudentDirectory students,
            ITenantDirectory tenants, IEntitlements entitlements, PickupViews views, PickupEngine engine, DismissalDbContext db, ITenantContext tenant,
            IUnitOfWork uow, IAuditWriter audit, IClock clock, CancellationToken ct) =>
        {
            var v = new Validator().Required("tenantId", b.TenantId).Required("studentIds", b.StudentIds);
            v.ThrowIfInvalid();
            if (b.StudentIds!.Count is 0 or > 10)
            {
                throw Problem.Of(ErrorCodes.ValidationFailed, "Choose between 1 and 10 children.");
            }

            if (b.Note is { Length: > 200 })
            {
                throw Problem.Of(ErrorCodes.ValidationFailed, "The note can be at most 200 characters.");
            }

            var tenantId = b.TenantId!.Value;
            var userId = actor.Id!.Value;
            var now = clock.UtcNow;
            var profile = (await profiles.ForUserAsync(userId, ct)).FirstOrDefault(p => p.TenantId == tenantId) ?? throw Problem.NotFound();
            var info = await tenants.FindAsync(tenantId, ct) ?? throw Problem.NotFound();
            var ent = await entitlements.ResolveAsync(tenantId, ct);
            bool Has(string key) => ent.Features.Any(f => f.Key == key && f.Enabled);
            var settings = await views.SettingsAsync(tenantId, ct);
            var guardianState = EffectiveState(profile.State, profile.ValidUntil, now);

            // Request-level checks: the school, the feature, this guardian.
            var gate = PickupEligibilityRules.Rejection(info.OperationalMode, Has(FeatureKey.DismissalQueue), guardianState, StudentStatus.Active, DismissalEligibility.Eligible, OpenAllDay(now), now);
            if (gate is not null)
            {
                throw Problem.Of(gate);
            }

            if (settings.LocationRuleEnabled && Has(FeatureKey.DismissalLocationRule))
            {
                CheckLocation(b.Location, settings);
            }

            var (date, _, dow) = TenantTime.Local(info.Timezone, now);
            var w = settings.Windows.FirstOrDefault(x => x.IsoDayOfWeek == dow);
            var window = w is null ? null : new PickupEligibilityRules.Window(TenantTime.ToInstant(info.Timezone, date, w.OpensAt), TenantTime.ToInstant(info.Timezone, date, w.ClosesAt));
            var wanted = b.StudentIds.Distinct().ToList();
            var refs = await students.GetManyAsync(tenantId, wanted, ct);

            var result = await uow.ExecuteAsync(async ct2 =>
            {
                using var _ = tenant.Scope(tenantId);
                var created = new List<PickupRequest>();
                var rejected = new List<PickupRejectionDto>();
                foreach (var studentId in wanted)
                {
                    var link = refs.ContainsKey(studentId)
                        ? (await links.LinkedGuardiansAsync(tenantId, studentId, ct2)).FirstOrDefault(l => l.GuardianId == profile.GuardianId)
                        : null;
                    if (link is null)
                    {
                        rejected.Add(new PickupRejectionDto(studentId, ErrorCodes.GuardianNotLinked, null));
                        continue;
                    }

                    var open = await db.Pickups.AsNoTracking()
                        .Where(p => p.StudentId == studentId && p.QueueDate == date && PickupRequest.OpenStates.Contains(p.State))
                        .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct2);
                    if (open is not null)
                    {
                        rejected.Add(new PickupRejectionDto(studentId, ErrorCodes.DuplicateActiveRequest, open, "An open request already exists for today"));
                        continue;
                    }

                    var s = refs[studentId];
                    var code = PickupEligibilityRules.Rejection(info.OperationalMode, true, guardianState, s.Status, s.DismissalEligibility, window, now);
                    if (code is not null)
                    {
                        await audit.WriteImmediatelyAsync(new AuditEntry(AuditAction.PickupRequestRejected, AuditOutcome.Denied, "student", s.Id.ToString(), ReasonCode: code, TenantId: tenantId), ct2);
                        rejected.Add(new PickupRejectionDto(studentId, code, null));
                        continue;
                    }

                    var p = new PickupRequest(Guid.CreateVersion7(), tenantId, date,
                        new StudentSnapshot(s.Id, s.FirstName, s.LastName, s.PreferredName, s.ClassId, s.ClassName, s.SectionName),
                        new GuardianSnapshot(link.GuardianId, userId, link.FullName, link.Kind, link.Relationship),
                        string.IsNullOrWhiteSpace(b.Note) ? null : b.Note.Trim(), now);
                    await engine.CreateAsync(p, PickupActor.Guardian(actor), ct2);
                    created.Add(p);
                }

                if (created.Count == 0 && rejected.Count > 0)
                {
                    var first = rejected[0].Code;
                    throw Problem.Of(rejected.All(r => r.Code == first) ? first : ErrorCodes.StudentNotEligible, "No request could be created.",
                        new Dictionary<string, object?> { ["rejected"] = rejected, ["existingRequestId"] = rejected[0].ExistingRequestId });
                }

                var positions = await views.PositionsAsync(tenantId, date, ct2);
                return new CreatePickupResultDto(created.Select(p => views.GuardianView(p, info.Name, userId, positions)).ToList(), rejected);
            }, ct);
            return Results.Json(result, JsonDefaults.Options, statusCode: StatusCodes.Status201Created);
        }).RequireGuardian().RequireIdempotency("dismissal.pickup.create").FlushRealtime();

        me.MapGet("/{requestId:guid}", async (Guid requestId, ICurrentActor actor, IGuardianProfileDirectory profiles, IGuardianLinks links, DismissalDbContext db,
            ITenantContext tenant, PickupViews views, CancellationToken ct) =>
        {
            var (p, _) = await MineAsync(requestId, actor.Id!.Value, profiles, links, db, tenant, ct);
            return (await GuardianViewsAsync([p], actor.Id!.Value, db, tenant, views, ct))[0];
        }).RequireGuardian();

        me.MapPost("/{requestId:guid}/acknowledge", async (Guid requestId, ICurrentActor actor, IGuardianProfileDirectory profiles, IGuardianLinks links, DismissalDbContext db,
            ITenantContext tenant, PickupViews views, PickupEngine engine, IGuardianAccessEvents access, IUnitOfWork uow, IClock clock, CancellationToken ct) =>
        {
            var userId = actor.Id!.Value;
            var (p, profile) = await MineAsync(requestId, userId, profiles, links, db, tenant, ct, track: true);
            if (p.State != PickupRequestState.Acknowledged)
            {
                if (p.State is PickupRequestState.Cancelled or PickupRequestState.Resolved)
                {
                    throw Problem.Of(ErrorCodes.PickupRequestClosed, meta: new Dictionary<string, object?> { ["currentState"] = p.State });
                }

                // A guardian may confirm even when the school has stopped taking new requests.
                var code = GuardianStateCode(EffectiveState(profile.State, profile.ValidUntil, clock.UtcNow));
                if (code is not null)
                {
                    throw Problem.Of(code);
                }

                await uow.ExecuteAsync(async ct2 =>
                {
                    using var _ = tenant.Scope(p.TenantId);
                    var name = (await links.LinkedGuardiansAsync(p.TenantId, p.StudentId, ct2)).FirstOrDefault(l => l.GuardianId == profile.GuardianId)?.FullName ?? actor.DisplayName;
                    await engine.TransitionAsync(p, PickupRequestState.Acknowledged, PickupActor.Guardian(actor), null, ct2,
                        before: (x, now) => x.MarkAcknowledged(now, profile.GuardianId, name));
                    // one_time delegates (ADR-0011) lose access with their first acknowledged pickup, in the same transaction.
                    await access.PickupAcknowledgedAsync(p.TenantId, profile.GuardianId, ct2);
                }, ct);
            }

            return (await GuardianViewsAsync([p], userId, db, tenant, views, ct))[0];
        }).RequireGuardian().RequireIdempotency("dismissal.pickup.acknowledge").FlushRealtime();

        me.MapPost("/{requestId:guid}/cancel", async (Guid requestId, HttpRequest req, ICurrentActor actor, IGuardianProfileDirectory profiles, IGuardianLinks links,
            DismissalDbContext db, ITenantContext tenant, PickupViews views, PickupEngine engine, IUnitOfWork uow, CancellationToken ct) =>
        {
            var userId = actor.Id!.Value;
            var b = await OptionalBodyAsync<GuardianCancelBody>(req, ct) ?? new GuardianCancelBody(null);
            if (b.Reason is { Length: > 200 })
            {
                throw Problem.Of(ErrorCodes.ValidationFailed, "The reason can be at most 200 characters.");
            }

            var (p, _) = await MineAsync(requestId, userId, profiles, links, db, tenant, ct, track: true);
            if (p.State != PickupRequestState.Requested)
            {
                throw Problem.Of(ErrorCodes.InvalidPickupTransition,
                    p.State == PickupRequestState.SentOut ? "Your child has already been sent out — confirm pickup instead" : null,
                    new Dictionary<string, object?> { ["currentState"] = p.State });
            }

            if (p.GuardianUserId != userId)
            {
                throw Problem.Forbidden("Only the guardian who requested pickup can cancel it");
            }

            await uow.ExecuteAsync(async ct2 =>
            {
                using var _ = tenant.Scope(p.TenantId);
                await engine.TransitionAsync(p, PickupRequestState.Cancelled, PickupActor.Guardian(actor), string.IsNullOrWhiteSpace(b.Reason) ? null : b.Reason.Trim(), ct2);
            }, ct);
            return (await GuardianViewsAsync([p], userId, db, tenant, views, ct))[0];
        }).RequireGuardian().FlushRealtime();
    }

    /// <summary>Sends buffered realtime messages after the handler (and its unit of work) completed.</summary>
    public static TBuilder FlushRealtime<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var outbox = ctx.HttpContext.RequestServices.GetRequiredService<RealtimeOutbox>();
            try
            {
                var result = await next(ctx);
                await outbox.FlushAsync(ctx.HttpContext.RequestAborted);
                return result;
            }
            catch
            {
                outbox.Discard();
                throw;
            }
        });
        return builder;
    }

    internal static async Task<T?> OptionalBodyAsync<T>(HttpRequest req, CancellationToken ct)
        where T : class
    {
        if (req.ContentLength is null or 0 && !req.Headers.ContentType.ToString().Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return await req.ReadFromJsonAsync<T>(JsonDefaults.Options, ct);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The pickup, when its child is linked to one of the caller's guardian profiles (else 404).</summary>
    private static async Task<(PickupRequest Pickup, GuardianProfileInfo Profile)> MineAsync(Guid requestId, Guid userId, IGuardianProfileDirectory profiles, IGuardianLinks links,
        DismissalDbContext db, ITenantContext tenant, CancellationToken ct, bool track = false)
    {
        PickupRequest? p;
        using (tenant.CrossTenant("guardian reads one of their own pickups by id"))
        {
            var q = track ? db.Pickups : db.Pickups.AsNoTracking();
            p = await q.FirstOrDefaultAsync(x => x.Id == requestId, ct);
        }

        if (p is null)
        {
            throw Problem.NotFound();
        }

        var mine = (await profiles.ForUserAsync(userId, ct)).Where(x => x.TenantId == p.TenantId).ToList();
        var linked = await links.LinkedGuardiansAsync(p.TenantId, p.StudentId, ct);
        var profile = mine.FirstOrDefault(m => linked.Any(l => l.GuardianId == m.GuardianId));
        return profile is null ? throw Problem.NotFound() : (p, profile);
    }

    internal static async Task<List<GuardianPickupRequestDto>> GuardianViewsAsync(IReadOnlyList<PickupRequest> rows, Guid userId, DismissalDbContext db, ITenantContext tenant, PickupViews views, CancellationToken ct)
    {
        var positions = new Dictionary<(Guid, DateOnly), Dictionary<Guid, int>>();
        foreach (var key in rows.Where(r => r.IsOpen).Select(r => (r.TenantId, r.QueueDate)).Distinct())
        {
            using var _ = tenant.Scope(key.TenantId);
            positions[key] = await views.PositionsAsync(key.TenantId, key.QueueDate, ct);
        }

        var result = new List<GuardianPickupRequestDto>();
        foreach (var p in rows)
        {
            result.Add(views.GuardianView(p, await views.TenantNameAsync(p.TenantId, ct), userId, positions.GetValueOrDefault((p.TenantId, p.QueueDate))));
        }

        return result;
    }

    internal static string EffectiveState(string state, DateTimeOffset? validUntil, DateTimeOffset now) =>
        state == GuardianState.Active && validUntil is { } until && until < now ? GuardianState.Expired : state;

    private static string? GuardianStateCode(string state) => state switch
    {
        GuardianState.Blocked => ErrorCodes.GuardianBlocked,
        GuardianState.Deactivated => ErrorCodes.GuardianDeactivated,
        GuardianState.Revoked => ErrorCodes.GuardianRevoked,
        GuardianState.Expired => ErrorCodes.GuardianAccessExpired,
        GuardianState.PendingActivation => ErrorCodes.Forbidden,
        _ => null,
    };

    /// <summary>A window covering "now" so the request-level gate skips the per-child dismissal window check.</summary>
    private static PickupEligibilityRules.Window OpenAllDay(DateTimeOffset now) => new(now.AddDays(-1), now.AddDays(1));

    private static void CheckLocation(DeviceLocationDto? location, SchoolSettingsInfo s)
    {
        if (location is null)
        {
            throw Problem.Of(ErrorCodes.LocationRequired);
        }

        if (location.AccuracyMeters > s.LocationMaxAccuracyMeters)
        {
            throw Problem.Of(ErrorCodes.LocationRequired, "Location is not accurate enough — move outdoors and retry");
        }

        if (s.LocationCenterLat is { } lat && s.LocationCenterLng is { } lng)
        {
            var d = DistanceMeters(location.Lat, location.Lng, lat, lng);
            if (d > s.LocationRadiusMeters)
            {
                throw Problem.Of(ErrorCodes.OutsidePickupZone, meta: new Dictionary<string, object?> { ["distanceMeters"] = (int)Math.Round(d) });
            }
        }
    }

    internal static double DistanceMeters(double lat1, double lng1, double lat2, double lng2)
    {
        const double R = 6_371_000;
        double Rad(double x) => x * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLng = Rad(lng2 - lng1);
        var a = (Math.Sin(dLat / 2) * Math.Sin(dLat / 2)) + (Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2));
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

internal sealed class GuardianActivePickups(DismissalDbContext db, ITenantContext tenant, PickupViews views) : IGuardianActivePickups
{
    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> LastRequestByGuardianAsync(Guid tenantId, IReadOnlyCollection<Guid> guardianIds, CancellationToken cancellationToken)
    {
        if (guardianIds.Count == 0)
        {
            return new Dictionary<Guid, DateTimeOffset>();
        }

        using var _ = tenant.Scope(tenantId);
        var ids = guardianIds.ToList();
        return await db.Pickups.AsNoTracking()
            .Where(p => ids.Contains(p.GuardianId))
            .GroupBy(p => p.GuardianId)
            .Select(g => new { g.Key, Last = g.Max(p => p.RequestedAt) })
            .ToDictionaryAsync(x => x.Key, x => x.Last, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<(Guid TenantId, Guid StudentId), object>> ActiveForUserAsync(
        Guid userId, IReadOnlyCollection<(Guid TenantId, Guid StudentId, DateOnly QueueDate)> children, CancellationToken cancellationToken)
    {
        var result = new Dictionary<(Guid, Guid), object>();
        foreach (var group in children.GroupBy(c => (c.TenantId, c.QueueDate)))
        {
            var ids = group.Select(c => c.StudentId).ToList();
            List<PickupRequest> open;
            using (tenant.Scope(group.Key.TenantId))
            {
                open = await db.Pickups.AsNoTracking()
                    .Where(p => p.QueueDate == group.Key.QueueDate && ids.Contains(p.StudentId) && PickupRequest.OpenStates.Contains(p.State))
                    .ToListAsync(cancellationToken);
            }

            foreach (var dto in await GuardianPickupEndpoints.GuardianViewsAsync(open, userId, db, tenant, views, cancellationToken))
            {
                result[(dto.TenantId, dto.StudentId)] = dto;
            }
        }

        return result;
    }
}
