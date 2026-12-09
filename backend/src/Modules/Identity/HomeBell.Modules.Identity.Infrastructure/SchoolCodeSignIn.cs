using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Domain.Localization;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Identity.Domain;
using HomeBell.Modules.Notifications.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBell.Modules.Identity.Infrastructure;

public sealed record GuardianSignInOptionsDto(string Method);

public sealed record SignInCodeRequest(string? Proof, string? Secret, string? Phone, DeviceInfoDto? Device);

public sealed record SignInCodePreviewDto(string Purpose, string? TenantName, bool PhoneRequired, DateTimeOffset ExpiresAt);

public sealed record SignInCodeAddedDto(IReadOnlyList<GuardianProfileSummaryDto> ActivatedProfiles);

public sealed record DeviceMoveCodeDto(string Url, DateTimeOffset ExpiresAt);

public sealed record InvitationClaimRequest(string? Code, string? Phone, DeviceInfoDto? Device, string? FullName, string? TermsVersion);

public sealed record InvitationClaimCreatedDto(string ClaimToken, DateTimeOffset ExpiresAt);

public sealed record InvitationClaimTokenRequest(string? ClaimToken);

public sealed record InvitationClaimStateDto(string State, DateTimeOffset ExpiresAt);

/// <summary>Guardian sign-in with school codes, approved invitation claims and device moves (ADR-0021).</summary>
public sealed class SchoolCodeSignInService(
    IdentityDbContext db,
    IdentityCrypto crypto,
    GuardianSignInService signIn,
    GuardianSignInSettings settings,
    MeBuilder me,
    IGuardianSignInCodes codes,
    IInvitationClaims claims,
    IGuardianProfileDirectory guardians,
    INotifier notifier,
    TermsOptions terms,
    ICurrentActor actor,
    IAuditWriter audit,
    IUnitOfWork uow,
    IClock clock)
{
    private const string MovePurpose = "device-move";
    private const string ClaimPurpose = "invitation-claim";

    public async Task<SignInCodePreviewDto> PreviewAsync(SignInCodeRequest b, CancellationToken ct)
    {
        Validate(b, phoneNeeded: b.Proof == SignInCodeProof.Number);
        if (await codes.FindAsync(b.Proof!, b.Secret!, b.Phone, checkPhone: false, ct) is { } match)
        {
            return new SignInCodePreviewDto("sign_in", match.TenantName, b.Proof != SignInCodeProof.Qr, match.ExpiresAt);
        }

        var move = await FindMoveAsync(b, ct) ?? throw Invalid();
        return new SignInCodePreviewDto("device_move", null, false, move.ExpiresAt);
    }

    public async Task<object> RedeemAsync(SignInCodeRequest b, Guid install, CancellationToken ct)
    {
        Validate(b, phoneNeeded: b.Proof != SignInCodeProof.Qr);
        new Validator().Required("device", b.Device).ThrowIfInvalid();
        GuardianSignInService.ValidateDevice(b.Device!);
        var device = b.Device!;
        var match = await codes.FindAsync(b.Proof!, b.Secret!, b.Phone, checkPhone: true, ct);
        var move = match is null ? await FindMoveAsync(b, ct) ?? throw Invalid() : null;
        try
        {
            return await uow.ExecuteAsync(async t =>
            {
                var now = clock.UtcNow;
                var userId = match?.UserId ?? move!.UserId;
                IReadOnlyList<GuardianProfileInfo> activated = [];
                if (match is not null)
                {
                    // Never opens an account that another school also uses; the code stays open, so it can be added from inside.
                    if (await guardians.HasOtherProfilesAsync(userId, match.TenantId, t))
                    {
                        throw Problem.Of(ErrorCodes.SignInCodeNeedsSupport);
                    }

                    var (used, profile) = await codes.UseAsync(match, device.Model!, t);
                    if (!used)
                    {
                        throw Invalid();
                    }

                    activated = profile is null ? [] : [profile];
                }
                else
                {
                    db.JoinUnitOfWork();
                    if (await db.DeviceMoveCodes.Where(m => m.Id == move!.Id && m.UsedAt == null && m.ExpiresAt > now)
                            .ExecuteUpdateAsync(u => u.SetProperty(m => m.UsedAt, now), t) == 0)
                    {
                        throw Invalid();
                    }
                }

                var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, t);
                var profiles = await guardians.ForUserAsync(userId, t);
                if (user is null || user.IsDeactivated || profiles.Count == 0)
                {
                    throw Invalid();
                }

                var result = await signIn.SignInAsync(user, install, device, profiles, activated, now, t, match?.TenantId);
                if (result is OtpVerifyDeviceConflict && match is not null)
                {
                    await notifier.NotifyAsync(userId, match.TenantId, NotificationType.System,
                        new NotificationText(NotifyText.CodeUsed, new Dictionary<string, string> { ["school"] = match.TenantName ?? "HomeBell", ["device"] = device.Model ?? string.Empty }), null, t);
                }

                return result;
            }, ct);
        }
        catch (DbUpdateException)
        {
            throw Invalid(); // another phone was first, or the guardian changed at the same moment
        }
    }

    /// <summary>Adds a school to the signed-in account. The code must belong to this account and number.</summary>
    public async Task<SignInCodeAddedDto> AddAsync(SignInCodeRequest b, CancellationToken ct)
    {
        Validate(b, phoneNeeded: false);
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == actor.Id, ct);
        var match = await codes.FindAsync(b.Proof!, b.Secret!, user.Phone, checkPhone: true, ct);
        if (match is null || match.UserId != user.Id)
        {
            throw Invalid();
        }

        var model = await db.Devices.AsNoTracking().Where(d => d.UserId == user.Id && d.InstallId == actor.DeviceId && d.State == DeviceState.Active)
            .Select(d => d.Model).FirstOrDefaultAsync(ct) ?? throw Problem.Of(ErrorCodes.DeviceRevoked);
        try
        {
            return await uow.ExecuteAsync(async t =>
            {
                var (used, activated) = await codes.UseAsync(match, model, t);
                return used ? new SignInCodeAddedDto(await me.SummariesAsync(activated is null ? [] : [activated], t)) : throw Invalid();
            }, ct);
        }
        catch (DbUpdateException)
        {
            throw Invalid();
        }
    }

    /// <summary>The old phone starts a move, so nobody can send approval requests to it.</summary>
    public async Task<DeviceMoveCodeDto> CreateMoveAsync(CancellationToken ct)
    {
        var userId = actor.Id!.Value;
        var now = clock.UtcNow;
        var (until, open) = await DeviceTransferService.CooldownStateAsync(db, userId, now, ct);
        if (until is { } u && open is null)
        {
            throw Problem.Of(ErrorCodes.DeviceTransferCooldown, meta: new Dictionary<string, object?> { ["cooldownEndsAt"] = u });
        }

        var secret = IdentityCrypto.Base64Url(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var move = new DeviceMoveCode(Guid.CreateVersion7(), userId, actor.SessionId!.Value, actor.DeviceId!.Value, crypto.Hmac(MovePurpose, secret), now);
        await uow.ExecuteAsync(async t =>
        {
            db.JoinUnitOfWork();
            // One per account; the table keeps nothing else.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"device-move:" + userId}, 0))", t);
            await db.DeviceMoveCodes.Where(m => m.UserId == userId).ExecuteDeleteAsync(t);
            db.DeviceMoveCodes.Add(move);
            audit.Write(new AuditEntry(AuditAction.DeviceMoveCodeCreated, AuditOutcome.Success, "user", userId.ToString()));
            await db.SaveChangesAsync(t);
        }, ct);
        return new DeviceMoveCodeDto(settings.LinkBase + "q=" + secret, move.ExpiresAt);
    }

    public async Task<InvitationClaimCreatedDto> ClaimAsync(Guid invitationId, InvitationClaimRequest b, Guid install, CancellationToken ct)
    {
        new Validator()
            .Required("code", b.Code)
            .Required("phone", b.Phone).Pattern("phone", b.Phone, Phone.E164(), "phone must be E.164, e.g. +15551234567.")
            .Required("device", b.Device)
            .MaxLength("fullName", b.FullName, 120)
            .MaxLength("termsVersion", b.TermsVersion, 32)
            .ThrowIfInvalid();
        GuardianSignInService.ValidateDevice(b.Device!);
        var code = IGuardianInvitations.Normalize(b.Code) ?? throw Problem.NotFound();
        var token = IdentityCrypto.NewToken();
        var d = b.Device!;
        var expiresAt = await claims.ClaimAsync(invitationId, crypto.Hash(IGuardianInvitations.CodeHashPurpose, code), b.Phone!,
            new ClaimPhone(install, d.Platform!, d.Model!, d.OsVersion!, d.AppVersion!), crypto.Hmac(ClaimPurpose, token), b.FullName, b.TermsVersion, ct);
        return new InvitationClaimCreatedDto(token, expiresAt);
    }

    public async Task<InvitationClaimStateDto> ClaimFromAccountAsync(InvitationLookupRequest b, CancellationToken ct)
    {
        new Validator().Required("code", b.Code).ThrowIfInvalid();
        var code = IGuardianInvitations.Normalize(b.Code) ?? throw Problem.Of(ErrorCodes.InvitationNotFound);
        var userId = actor.Id!.Value;
        var d = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && x.InstallId == actor.DeviceId && x.State == DeviceState.Active, ct)
            ?? throw Problem.Of(ErrorCodes.DeviceRevoked);
        var expiresAt = await claims.ClaimFromAccountAsync(crypto.Hash(IGuardianInvitations.CodeHashPurpose, code), userId,
            new ClaimPhone(d.InstallId, d.Platform, d.Model, d.OsVersion, d.AppVersion), ct);
        return new InvitationClaimStateDto(InvitationState.AwaitingApproval, expiresAt);
    }

    public async Task<InvitationClaimStateDto> ClaimStatusAsync(InvitationClaimTokenRequest b, Guid install, CancellationToken ct)
    {
        var claim = await FindClaimAsync(b, install, ct);
        return new InvitationClaimStateDto(claim.Approved ? "approved" : InvitationState.AwaitingApproval, claim.ExpiresAt);
    }

    public async Task<object> CompleteClaimAsync(InvitationClaimTokenRequest b, Guid install, CancellationToken ct)
    {
        var claim = await FindClaimAsync(b, install, ct);
        try
        {
            return await uow.ExecuteAsync(async t =>
            {
                var now = clock.UtcNow;
                var profile = await claims.CompleteAsync(claim, t);
                var user = await db.Users.FirstAsync(u => u.Id == profile.UserId, t);
                if (user.IsDeactivated)
                {
                    throw Problem.Of(ErrorCodes.InvitationRevoked);
                }

                if (claim.FullName is { } name)
                {
                    user.Rename(name);
                }

                if (claim.TermsVersion == terms.CurrentVersion)
                {
                    user.AcceptTerms(terms.CurrentVersion, now);
                }

                var p = claim.Phone;
                return await signIn.SignInAsync(user, install, new DeviceInfoDto(p.Platform, p.Model, p.OsVersion, p.AppVersion),
                    await guardians.ForUserAsync(user.Id, t), [profile], now, t, profile.TenantId);
            }, ct);
        }
        catch (DbUpdateException)
        {
            throw Problem.Of(ErrorCodes.InvitationAlreadyUsed);
        }
    }

    private Task<InvitationClaimInfo> FindClaimAsync(InvitationClaimTokenRequest b, Guid install, CancellationToken ct)
    {
        new Validator().Required("claimToken", b.ClaimToken).MaxLength("claimToken", b.ClaimToken, 128).ThrowIfInvalid();
        return claims.GetAsync(crypto.Hmac(ClaimPurpose, b.ClaimToken!), install, ct);
    }

    /// <summary>A move code works only while the phone that showed it is still the account's signed-in phone.</summary>
    private async Task<DeviceMoveCode?> FindMoveAsync(SignInCodeRequest b, CancellationToken ct)
    {
        if (b.Proof != SignInCodeProof.Qr)
        {
            return null;
        }

        var now = clock.UtcNow;
        var hash = crypto.Hmac(MovePurpose, b.Secret!);
        var move = await db.DeviceMoveCodes.AsNoTracking().FirstOrDefaultAsync(m => m.CodeHash == hash && m.UsedAt == null && m.ExpiresAt > now, ct);
        if (move is null || !await db.Devices.AnyAsync(d => d.UserId == move.UserId && d.InstallId == move.InstallId && d.State == DeviceState.Active, ct))
        {
            return null;
        }

        var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == move.SessionId, ct);
        return session?.IsActive(now) == true ? move : null;
    }

    private static void Validate(SignInCodeRequest b, bool phoneNeeded)
    {
        var v = new Validator()
            .Required("proof", b.Proof).OneOf("proof", b.Proof, SignInCodeProof.All)
            .Required("secret", b.Secret).MinLength("secret", b.Secret, 8).MaxLength("secret", b.Secret, 64)
            .Pattern("phone", b.Phone, Phone.E164(), "phone must be E.164, e.g. +15551234567.");
        if (phoneNeeded)
        {
            v.Required("phone", b.Phone);
        }

        v.ThrowIfInvalid();
    }

    private static ApiProblemException Invalid() => Problem.Of(ErrorCodes.SignInCodeInvalid);
}

internal static class SchoolCodeEndpoints
{
    public const string CodeLimit = "sign-in-code";
    public const string ClaimStatusLimit = "claim-status";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/v1/auth/guardian-sign-in-options", (GuardianSignInSettings settings) => new GuardianSignInOptionsDto(settings.Method)).RequireRateLimiting("auth");

        var on = endpoints.MapGroup("/v1");
        on.AddEndpointFilter(async (ctx, next) =>
        {
            ctx.HttpContext.RequestServices.GetRequiredService<GuardianSignInSettings>().Require(GuardianSignInMethod.SchoolCode);
            return await next(ctx);
        });

        on.MapPost("/auth/sign-in-codes/preview", (SignInCodeRequest b, HttpRequest http, SchoolCodeSignInService svc, CancellationToken ct) =>
        {
            IdentityModule.RequiredDeviceId(http);
            return svc.PreviewAsync(b, ct);
        }).RequireRateLimiting(CodeLimit);

        // Not replayed through Idempotency-Key: the response holds session tokens.
        on.MapPost("/auth/sign-in-codes/redeem", (SignInCodeRequest b, HttpRequest http, SchoolCodeSignInService svc, CancellationToken ct) =>
            svc.RedeemAsync(b, IdentityModule.RequiredDeviceId(http), ct)).RequireRateLimiting(CodeLimit);

        on.MapPost("/me/sign-in-codes/redeem", (SignInCodeRequest b, SchoolCodeSignInService svc, CancellationToken ct) => svc.AddAsync(b, ct))
            .RequireGuardian().RequireRateLimiting(CodeLimit);

        on.MapPost("/me/device-move-codes", async (SchoolCodeSignInService svc, CancellationToken ct) =>
            Results.Json(await svc.CreateMoveAsync(ct), JsonDefaults.Options, statusCode: StatusCodes.Status201Created)).RequireGuardian().RequireRateLimiting(CodeLimit);

        on.MapPost("/me/invitation-claims", async (InvitationLookupRequest b, SchoolCodeSignInService svc, CancellationToken ct) =>
            Results.Json(await svc.ClaimFromAccountAsync(b, ct), JsonDefaults.Options, statusCode: StatusCodes.Status202Accepted)).RequireGuardian().RequireRateLimiting(CodeLimit);

        on.MapPost("/invitations/claims/status", (InvitationClaimTokenRequest b, HttpRequest http, SchoolCodeSignInService svc, CancellationToken ct) =>
            svc.ClaimStatusAsync(b, IdentityModule.RequiredDeviceId(http), ct)).RequireRateLimiting(ClaimStatusLimit);

        on.MapPost("/invitations/claims/complete", (InvitationClaimTokenRequest b, HttpRequest http, SchoolCodeSignInService svc, CancellationToken ct) =>
            svc.CompleteClaimAsync(b, IdentityModule.RequiredDeviceId(http), ct)).RequireRateLimiting(CodeLimit);

        on.MapPost("/invitations/{invitationId:guid}/claim", async (Guid invitationId, InvitationClaimRequest b, HttpRequest http, SchoolCodeSignInService svc, CancellationToken ct) =>
            Results.Json(await svc.ClaimAsync(invitationId, b, IdentityModule.RequiredDeviceId(http), ct), JsonDefaults.Options, statusCode: StatusCodes.Status202Accepted)).RequireRateLimiting(CodeLimit);
    }
}
