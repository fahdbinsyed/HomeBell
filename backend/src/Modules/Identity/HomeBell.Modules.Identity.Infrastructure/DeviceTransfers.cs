using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Domain.Localization;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Identity.Contracts;
using HomeBell.Modules.Identity.Domain;
using HomeBell.Modules.Notifications.Contracts;
using HomeBell.Modules.Platform.Contracts;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Http;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using P = HomeBell.BuildingBlocks.Domain.Contract.Permission;

namespace HomeBell.Modules.Identity.Infrastructure;

/// <summary>Payload of the device-conflict token (protected, 5 minutes, single use through its nonce).</summary>
internal sealed record DeviceConflictToken(Guid UserId, Guid InstallId, string Platform, string Model, string OsVersion, string AppVersion, string Nonce, Guid? OnlyTenantId = null)
{
    public const string Purpose = "hb.identity.device-conflict";
}

public sealed record DeviceTransferRecordDto(Guid Id, DeviceSummaryDto? FromDevice, DeviceSummaryDto ToDevice, DateTimeOffset At, bool ViaOverride, bool Suspicious)
{
    internal static DeviceSummaryDto Summary(DeviceSummaryInfo d) => new(d.DeviceId, d.Platform, d.Model, d.State, d.ActivatedAt, d.LastSeenAt);

    public static DeviceTransferRecordDto From(DeviceTransferInfo t) =>
        new(t.Id, t.FromDevice is null ? null : Summary(t.FromDevice), Summary(t.ToDevice), t.At, t.ViaOverride, t.Suspicious);
}

public sealed record DeviceTransferResultDto(TokenPairDto Tokens, MeDto Me, DeviceTransferRecordDto Transfer);

public sealed record CooldownOverrideRequestDto(string? ReasonCode, string? Note);

public sealed record CooldownActorRefDto(string Type, Guid? Id, string DisplayName);

public sealed record CooldownOverrideDto(Guid Id, Guid UserId, string ReasonCode, string Note, CooldownActorRefDto GrantedBy, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? UsedAt, int? RemainingSchoolOverridesThisTerm)
{
    public static CooldownOverrideDto From(CooldownOverrideInfo o) => new(o.Id, o.UserId, o.ReasonCode, o.Note, new CooldownActorRefDto(o.GrantedByType, o.GrantedById, o.GrantedByName),
        o.CreatedAt, o.ExpiresAt, o.UsedAt, o.RemainingSchoolOverridesThisTerm);

    public static void Validate(CooldownOverrideRequestDto b) => new Validator()
        .Required("reasonCode", b.ReasonCode)
        .Must(b.ReasonCode is null || CooldownOverrideReason.All.Contains(b.ReasonCode), "reasonCode", "invalid_enum", "Unknown reason.")
        .Required("note", b.Note).MaxLength("note", b.Note, 500)
        .ThrowIfInvalid();
}

/// <summary>
/// New-device flow (03-identity §4): move the account to this install (30-day cooldown unless a
/// cooldown override is open), or take a limited purchase-only session.
/// </summary>
public sealed class DeviceTransferService(
    IdentityDbContext db,
    SessionService sessions,
    MeBuilder me,
    IGuardianProfileDirectory guardians,
    GuardianSignInSettings signInSettings,
    IEntitlements entitlements,
    INotifier notifier,
    IPushTokenCleanup pushTokens,
    ISessionRevocationList revocations,
    IEnumerable<ISessionRevocationNotifier> revocationNotifiers,
    IDataProtectionProvider protection,
    IAuditWriter audit,
    IUnitOfWork uow,
    IClock clock)
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromDays(30);

    public async Task<DeviceTransferResultDto> TransferAsync(string? conflictToken, Guid deviceHeader, CancellationToken ct)
    {
        var token = Read(conflictToken, deviceHeader);
        var revoked = new List<Guid>();
        var result = await uow.ExecuteAsync(async t =>
        {
            var now = clock.UtcNow;
            await ConsumeAsync(token, t);
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.UserId, t) ?? throw Problem.Of(ErrorCodes.DeviceConflictTokenInvalid);
            if (user.IsDeactivated)
            {
                throw Problem.Of(ErrorCodes.AccountDeactivated);
            }

            await RequireOnlySchoolAsync(token, t);
            var (nextAllowed, open) = await CooldownStateAsync(db, user.Id, now, t);
            if (nextAllowed is { } until && open is null)
            {
                // Deliberate: this throw rolls back ConsumeAsync, so the token stays usable. It is bound to this install,
                // lives 5 minutes and succeeds once; a refusal changes nothing. The guardian can retry after the school or
                // support grants an override without a new SMS OTP. The denial audit is written on its own connection.
                await audit.WriteImmediatelyAsync(new AuditEntry(AuditAction.DeviceTransferDenied, AuditOutcome.Denied, "user", user.Id.ToString(), "cooldown",
                    new Dictionary<string, object?> { ["cooldownEndsAt"] = until }, ActorIdOverride: user.Id, ActorDisplayOverride: user.FullName), t);
                throw Problem.Of(ErrorCodes.DeviceTransferCooldown, meta: new Dictionary<string, object?> { ["cooldownEndsAt"] = until });
            }

            var old = await db.Devices.Where(d => d.UserId == user.Id && d.State == DeviceState.Active).ToListAsync(t);
            foreach (var d in old)
            {
                d.TransferOut();
            }

            var oldInstalls = old.Select(d => d.InstallId).ToHashSet();
            foreach (var s in await db.Sessions.Where(s => s.UserId == user.Id && s.Kind == SessionKind.Guardian && s.RevokedAt == null).ToListAsync(t))
            {
                s.Revoke(SessionRevokeReason.DeviceTransfer, now);
                revoked.Add(s.Id);
                if (s.DeviceId is { } install)
                {
                    oldInstalls.Add(install);
                }
            }

            // The old phone stops getting this account's pushes now, even if it never signs out (it may be sold or handed on).
            oldInstalls.Remove(token.InstallId);
            await pushTokens.RemoveAsync(user.Id, oldInstalls, t);

            var device = new DeviceRegistration(Guid.CreateVersion7(), user.Id, token.InstallId, token.Platform, token.Model, token.OsVersion, token.AppVersion, now);
            db.Devices.Add(device);
            open?.Use(now);
            var transfer = new DeviceTransfer(Guid.CreateVersion7(), user.Id, old.FirstOrDefault()?.Id, device.Id, now, open?.Id);
            db.Transfers.Add(transfer);

            var profiles = await guardians.ForUserAsync(user.Id, t);
            foreach (var p in profiles)
            {
                audit.Write(new AuditEntry(AuditAction.DeviceTransferred, AuditOutcome.Success, "guardian", p.GuardianId.ToString(),
                    Data: new Dictionary<string, object?> { ["viaOverride"] = transfer.ViaOverride, ["model"] = device.Model, ["platform"] = device.Platform },
                    TenantId: p.TenantId, ActorIdOverride: user.Id, ActorDisplayOverride: user.FullName));
            }

            if (!signInSettings.SchoolCodes)
            {
                await guardians.ActivatePendingAsync(user.Id, t); // with school codes each school's own code activates its profile
            }

            user.RecordLogin(now);
            var (session, tokens) = await sessions.IssueAsync(user, SessionKind.Guardian, SessionScope.Full, token.InstallId, t);
            await notifier.NotifyAsync(user.Id, null, NotificationType.DeviceTransferred,
                new NotificationText(NotifyText.DeviceMoved, new Dictionary<string, string> { ["device"] = device.Model }), null, t);
            var info = new DeviceTransferInfo(transfer.Id, user.Id, old.FirstOrDefault() is { } f ? Info(f) : null, Info(device), now, transfer.ViaOverride, transfer.Suspicious);
            return new DeviceTransferResultDto(tokens, await me.BuildAsync(user, session, t), DeviceTransferRecordDto.From(info));
        }, ct);

        // After commit: block the old tokens and tell the old phone to sign out.
        foreach (var id in revoked)
        {
            await revocations.RevokeAsync(id, ct);
        }

        foreach (var n in revocationNotifiers)
        {
            await n.SessionsRevokedAsync(revoked, SessionRevokeReason.DeviceTransfer, ct);
        }

        return result;
    }

    /// <summary>Purchase-only session on the new device (scope guardian.license_purchase, 30 minutes). The old device stays active.</summary>
    public async Task<TokenPairDto> LimitedSessionAsync(string? conflictToken, Guid deviceHeader, CancellationToken ct)
    {
        var token = Read(conflictToken, deviceHeader);
        return await uow.ExecuteAsync(async t =>
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.UserId, t) ?? throw Problem.Of(ErrorCodes.DeviceConflictTokenInvalid);
            await RequireOnlySchoolAsync(token, t);
            var primaries = (await guardians.ForUserAsync(user.Id, t)).Where(p => p.Kind == GuardianKind.Primary && p.State == GuardianState.Active).ToList();
            if (primaries.Count == 0)
            {
                throw Problem.Forbidden("Only primary guardians can buy additional guardian access.");
            }

            var entitled = false;
            foreach (var p in primaries)
            {
                entitled |= await entitlements.HasFeatureAsync(p.TenantId, FeatureKey.GuardiansAdditionalPurchase, t);
            }

            if (!entitled)
            {
                throw Problem.Of(ErrorCodes.FeatureNotEntitled, meta: new Dictionary<string, object?> { ["feature"] = FeatureKey.GuardiansAdditionalPurchase });
            }

            await ConsumeAsync(token, t);
            var (_, tokens) = await sessions.IssueAsync(user, SessionKind.Guardian, SessionScope.GuardianLicensePurchase, token.InstallId, t, absoluteOverride: TimeSpan.FromMinutes(30));
            return tokens;
        }, ct);
    }

    /// <summary>A school code opens an account only while no other school uses it; the token lives 5 minutes, so check again (ADR-0021).</summary>
    private async Task RequireOnlySchoolAsync(DeviceConflictToken token, CancellationToken ct)
    {
        if (token.OnlyTenantId is { } only && await guardians.HasOtherProfilesAsync(token.UserId, only, ct))
        {
            throw Problem.Of(ErrorCodes.DeviceConflictTokenInvalid);
        }
    }

    /// <summary>Cooldown end (null when a transfer is allowed now) and the open override, if any.</summary>
    internal static async Task<(DateTimeOffset? NextAllowedAt, CooldownOverride? Open)> CooldownStateAsync(IdentityDbContext db, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var last = await db.Transfers.Where(x => x.UserId == userId).OrderByDescending(x => x.At).Select(x => (DateTimeOffset?)x.At).FirstOrDefaultAsync(ct);
        var until = last is { } l && l + Cooldown > now ? l + Cooldown : (DateTimeOffset?)null;
        var open = (await db.CooldownOverrides.Where(o => o.UserId == userId && o.UsedAt == null).OrderBy(o => o.CreatedAt).ToListAsync(ct))
            .FirstOrDefault(o => o.IsUsable(now));
        return (until, open);
    }

    private DeviceConflictToken Read(string? conflictToken, Guid deviceHeader)
    {
        if (string.IsNullOrWhiteSpace(conflictToken))
        {
            throw new ApiProblemException(ErrorCodes.ValidationFailed, "conflictToken is required.", errors: [new FieldError("conflictToken", "required", "Required.")]);
        }

        try
        {
            var json = protection.CreateProtector(DeviceConflictToken.Purpose).ToTimeLimitedDataProtector().Unprotect(conflictToken);
            var token = JsonSerializer.Deserialize<DeviceConflictToken>(json);
            // The token is bound to the install that received it.
            return token is not null && token.InstallId == deviceHeader ? token : throw Problem.Of(ErrorCodes.DeviceConflictTokenInvalid);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw Problem.Of(ErrorCodes.DeviceConflictTokenInvalid);
        }
    }

    private async Task ConsumeAsync(DeviceConflictToken token, CancellationToken ct)
    {
        if (await db.ConsumedTokens.AnyAsync(x => x.Nonce == token.Nonce, ct))
        {
            throw Problem.Of(ErrorCodes.DeviceConflictTokenInvalid);
        }

        db.ConsumedTokens.Add(new ConsumedToken(token.Nonce, "device_conflict", clock.UtcNow));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw Problem.Of(ErrorCodes.DeviceConflictTokenInvalid); // spent by a concurrent request
        }
    }

    internal static DeviceSummaryInfo Info(DeviceRegistration d) => new(d.Id, d.Platform, d.Model, d.State, d.ActivatedAt, d.LastSeenAt);
}

/// <summary>Reads and grants for the school and platform device views.</summary>
internal sealed class DeviceTransfers(IdentityDbContext db, ICurrentActor actor, IAuditWriter audit, IUnitOfWork uow, IClock clock) : IDeviceTransfers
{
    /// <summary>Cap for unpaged reads (CSV export, one account's history).</summary>
    private const int MaxRows = 5000;

    public Task<IReadOnlyList<DeviceTransferInfo>> ForUsersAsync(IReadOnlyCollection<Guid>? userIds, DateTimeOffset? from, DateTimeOffset? to, bool suspiciousOnly, CancellationToken cancellationToken) =>
        PageAsync(userIds, from, to, suspiciousOnly, 0, MaxRows, cancellationToken);

    public async Task<(int Total, int Suspicious)> CountAsync(IReadOnlyCollection<Guid> userIds, DateTimeOffset from, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return (0, 0);
        }

        var ids = userIds.Distinct().ToList();
        var rows = await db.Transfers.AsNoTracking().Where(x => ids.Contains(x.UserId) && x.At >= from)
            .GroupBy(x => x.OverrideId != null)
            .Select(g => new { Suspicious = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return (rows.Sum(r => r.Count), rows.Where(r => r.Suspicious).Sum(r => r.Count));
    }

    public async Task<IReadOnlyList<DeviceTransferInfo>> PageAsync(IReadOnlyCollection<Guid>? userIds, DateTimeOffset? from, DateTimeOffset? to, bool suspiciousOnly, int skip, int take,
        CancellationToken cancellationToken)
    {
        var query = db.Transfers.AsNoTracking();
        if (userIds is not null)
        {
            query = query.Where(x => userIds.Contains(x.UserId));
        }

        if (from is { } f)
        {
            query = query.Where(x => x.At >= f);
        }

        if (to is { } t)
        {
            query = query.Where(x => x.At <= t);
        }

        if (suspiciousOnly)
        {
            query = query.Where(x => x.OverrideId != null);
        }

        var rows = await query.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, MaxRows)).ToListAsync(cancellationToken);
        var deviceIds = rows.SelectMany(r => r.FromDeviceId is { } fd ? new[] { fd, r.ToDeviceId } : [r.ToDeviceId]).Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Where(d => deviceIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, cancellationToken);
        return rows.Where(r => devices.ContainsKey(r.ToDeviceId)).Select(r => new DeviceTransferInfo(r.Id, r.UserId,
            r.FromDeviceId is { } fd && devices.TryGetValue(fd, out var from0) ? DeviceTransferService.Info(from0) : null,
            DeviceTransferService.Info(devices[r.ToDeviceId]), r.At, r.ViaOverride, r.Suspicious)).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, DeviceCooldownInfo>> CooldownsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var since = now - DeviceTransferService.Cooldown;
        var rows = await db.Transfers.AsNoTracking().Where(x => userIds.Contains(x.UserId))
            .GroupBy(x => x.UserId)
            .Select(g => new { UserId = g.Key, Last = g.Max(x => x.At), Suspicious = g.Count(x => x.OverrideId != null && x.At >= since) })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.UserId, r => new DeviceCooldownInfo(r.Last, r.Last + DeviceTransferService.Cooldown > now ? r.Last + DeviceTransferService.Cooldown : null, r.Suspicious));
    }

    public async Task<IReadOnlyList<CooldownOverrideInfo>> OverridesAsync(Guid userId, Guid? schoolTenantId, DateOnly? termStart, CancellationToken cancellationToken)
    {
        var rows = await db.CooldownOverrides.AsNoTracking().Where(o => o.UserId == userId).OrderByDescending(o => o.CreatedAt).ToListAsync(cancellationToken);
        var remaining = schoolTenantId is { } tid ? Remaining(rows, tid, termStart) : (int?)null;
        return rows.Select(o => ToInfo(o, o.TenantId is null ? null : remaining)).ToList();
    }

    public async Task<CooldownOverrideInfo> CreateOverrideAsync(Guid userId, Guid? schoolTenantId, DateOnly? termStart, string reasonCode, string note, CancellationToken cancellationToken)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId, cancellationToken))
        {
            throw Problem.NotFound();
        }

        return await uow.ExecuteAsync(async t =>
        {
            // One grant at a time per account: the per-term limit is count-then-insert, so concurrent grants wait here.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"cooldown-override:" + userId}, 0))", t);
            int? remaining = null;
            if (schoolTenantId is { } tid)
            {
                var existing = await db.CooldownOverrides.Where(o => o.UserId == userId && o.TenantId == tid).ToListAsync(t);
                remaining = Remaining(existing, tid, termStart);
                if (remaining <= 0)
                {
                    throw Problem.Of(ErrorCodes.CooldownOverrideLimitReached);
                }

                remaining--;
            }

            var type = actor.SessionKind == SessionKind.Platform ? AuditActorType.Support : AuditActorType.User;
            var o = new CooldownOverride(Guid.CreateVersion7(), userId, schoolTenantId, reasonCode, note.Trim(), type, actor.Id, actor.DisplayName, clock.UtcNow);
            db.CooldownOverrides.Add(o);
            audit.Write(new AuditEntry(AuditAction.DeviceCooldownOverridden, AuditOutcome.Success, "user", userId.ToString(), reasonCode,
                new Dictionary<string, object?> { ["overrideId"] = o.Id, ["expiresAt"] = o.ExpiresAt }, TenantId: schoolTenantId));
            await db.SaveChangesAsync(t);
            return ToInfo(o, remaining);
        }, cancellationToken);
    }

    public async Task<int> RemainingSchoolOverridesAsync(Guid userId, Guid schoolTenantId, DateOnly? termStart, CancellationToken cancellationToken) =>
        Remaining(await db.CooldownOverrides.AsNoTracking().Where(o => o.UserId == userId && o.TenantId == schoolTenantId).ToListAsync(cancellationToken), schoolTenantId, termStart);

    private int Remaining(IEnumerable<CooldownOverride> rows, Guid tenantId, DateOnly? termStart)
    {
        var since = termStart is { } ts ? new DateTimeOffset(ts.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : DateTimeOffset.MinValue;
        return Math.Max(0, IDeviceTransfers.SchoolOverridesPerTerm - rows.Count(o => o.TenantId == tenantId && o.CreatedAt >= since));
    }

    private static CooldownOverrideInfo ToInfo(CooldownOverride o, int? remaining) =>
        new(o.Id, o.UserId, o.ReasonCode, o.Note, o.GrantedByType, o.GrantedById, o.GrantedByName, o.CreatedAt, o.ExpiresAt, o.UsedAt, remaining);
}

public sealed record PlatformTransferTenantDto(Guid TenantId, string TenantName);

public sealed record PlatformDeviceTransferDto(DeviceTransferRecordDto Transfer, Guid UserId, string FullName, string? MaskedPhone, IReadOnlyList<PlatformTransferTenantDto> Tenants);

/// <summary>/v1/auth/device-transfer, /v1/auth/device-conflict/limited-session and the platform device views.</summary>
internal static class DeviceTransferEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/v1/auth").RequireRateLimiting("auth");
        auth.MapPost("/device-transfer", (DeviceConflictTokenRequestDto body, HttpRequest http, DeviceTransferService svc, CancellationToken ct) =>
            svc.TransferAsync(body.ConflictToken, IdentityModule.RequiredDeviceId(http), ct));
        auth.MapPost("/device-conflict/limited-session", (DeviceConflictTokenRequestDto body, HttpRequest http, DeviceTransferService svc, CancellationToken ct) =>
            svc.LimitedSessionAsync(body.ConflictToken, IdentityModule.RequiredDeviceId(http), ct));

        var platform = endpoints.MapGroup("/v1/platform");
        platform.MapGet("/device-transfers", async (bool? suspiciousOnly, Guid? tenantId, DateOnly? from, DateOnly? to, string? cursor, int? limit,
            IdentityDbContext db, IDeviceTransfers transfers, IGuardianRoster roster, IGuardianProfileDirectory profiles, ITenantDirectory tenants, ITenantContext tenant, CancellationToken ct) =>
        {
            IReadOnlyCollection<Guid>? users = null;
            if (tenantId is { } tid)
            {
                users = (await roster.ListAsync(tid, null, ct)).Select(g => g.UserId).Distinct().ToList();
            }

            var take = Paging.Limit(limit);
            var skip = Paging.Offset(cursor);
            var rows = await transfers.PageAsync(users,
                from is { } f ? new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null,
                to is { } t ? new DateTimeOffset(t.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero) : null,
                suspiciousOnly ?? false, skip, take + 1, ct);
            var page = rows.Take(take).ToList();
            var ids = page.Select(r => r.UserId).Distinct().ToList();
            var accounts = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
            var memberships = new Dictionary<Guid, IReadOnlyList<GuardianProfileInfo>>();
            foreach (var id in ids)
            {
                memberships[id] = await profiles.ForUserAsync(id, ct, includePending: true); // support sees every school
            }

            var names = await tenants.GetManyAsync(memberships.Values.SelectMany(x => x).Select(p => p.TenantId).Distinct().ToList(), ct);
            var items = page.Select(r =>
            {
                var u = accounts.GetValueOrDefault(r.UserId);
                return new PlatformDeviceTransferDto(DeviceTransferRecordDto.From(r), r.UserId, u?.FullName ?? "Unknown",
                    u?.Phone is null ? null : Phone.Mask(u.Phone),
                    memberships[r.UserId].Select(p => p.TenantId).Distinct().Where(names.ContainsKey)
                        .Select(x => new PlatformTransferTenantDto(x, names[x].Name)).ToList());
            }).ToList();
            return new Page<PlatformDeviceTransferDto>(items, Paging.Next(skip, take, rows.Count), take);
        }).RequirePlatformPermission(P.PlatformTenantsRead);

        platform.MapPost("/accounts/{userId:guid}/cooldown-overrides", async (Guid userId, CooldownOverrideRequestDto body, IDeviceTransfers transfers, CancellationToken ct) =>
        {
            CooldownOverrideDto.Validate(body);
            var o = await transfers.CreateOverrideAsync(userId, null, null, body.ReasonCode!, body.Note!, ct);
            return Results.Json(CooldownOverrideDto.From(o), JsonDefaults.Options, statusCode: StatusCodes.Status201Created);
        }).RequirePlatformPermission(P.PlatformDevicesOverride);
    }
}

public sealed record DeviceConflictTokenRequestDto(string? ConflictToken);
