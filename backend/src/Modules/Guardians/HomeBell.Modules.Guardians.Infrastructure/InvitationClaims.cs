using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Domain.Localization;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Guardians.Domain;
using HomeBell.Modules.Identity.Contracts;
using HomeBell.Modules.Notifications.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HomeBell.Modules.Guardians.Infrastructure;

public sealed record InvitationClaimDto(Guid ClaimId, string Platform, string Model, DateTimeOffset ClaimedAt)
{
    /// <summary>The waiting phone; null unless the invitation awaits approval.</summary>
    internal static InvitationClaimDto? Of(GuardianInvitation? i, DateTimeOffset now) =>
        i is not null && i.EffectiveState(now) == InvitationState.AwaitingApproval
            ? new InvitationClaimDto(i.ClaimId!.Value, i.ClaimPlatform!, i.ClaimModel!, i.ClaimedAt!.Value)
            : null;
}

public sealed record PhoneApprovalRequest(Guid? ClaimId, string? Decision);

/// <summary>Invitations without OTP (ADR-0021): a phone claims, the primary guardian or the school approves, then it signs in.</summary>
internal sealed class InvitationClaims(
    GuardiansDbContext db,
    ITenantContext tenant,
    GuardianInvitations invitations,
    Licensing licensing,
    IGuardianProfileDirectory profiles,
    IUserAccounts accounts,
    INotifier notifier,
    IAuditWriter audit,
    IUnitOfWork uow,
    IClock clock) : IInvitationClaims
{
    private const int MaxWrongPhones = 5;

    public async Task<DateTimeOffset> ClaimAsync(Guid invitationId, string codeHash, string phone, ClaimPhone device, string tokenHash, string? fullName, string? termsVersion,
        CancellationToken cancellationToken)
    {
        var info = await invitations.GetAsync(invitationId, cancellationToken);
        if (info is null || info.CodeHash != codeHash)
        {
            throw Problem.NotFound();
        }

        ThrowIfNotPending(info.State);
        await CheckPhoneAsync(info, phone, cancellationToken);
        return await uow.ExecuteAsync(async t =>
        {
            using var _ = tenant.Scope(info.TenantId);
            var inv = await LockedAsync(info.InvitationId, t);
            if (inv.CodeHash != codeHash)
            {
                throw Problem.NotFound(); // resent in between: the old code is dead
            }

            ThrowIfNotPending(inv.EffectiveState(clock.UtcNow));
            await RequireNewAccountAsync(info.UserId, info.TenantId, t);
            await StartAsync(inv, device, tokenHash, fullName, termsVersion, t);
            return inv.ExpiresAt;
        }, cancellationToken);
    }

    public async Task<DateTimeOffset> ClaimFromAccountAsync(string codeHash, Guid userId, ClaimPhone device, CancellationToken cancellationToken)
    {
        var info = await invitations.FindByCodeHashAsync(codeHash, cancellationToken);
        if (info is null || info.UserId != userId)
        {
            throw Problem.Of(ErrorCodes.InvitationNotFound);
        }

        return await uow.ExecuteAsync(async t =>
        {
            using var _ = tenant.Scope(info.TenantId);
            var inv = await LockedAsync(info.InvitationId, t);
            if (inv.CodeHash != codeHash)
            {
                throw Problem.Of(ErrorCodes.InvitationNotFound);
            }

            ThrowIfNotPending(inv.EffectiveState(clock.UtcNow));
            await StartAsync(inv, device, null, null, null, t);
            return inv.ExpiresAt;
        }, cancellationToken);
    }

    public async Task<InvitationClaimInfo> GetAsync(string tokenHash, Guid installId, CancellationToken cancellationToken)
    {
        GuardianInvitation? inv;
        using (tenant.CrossTenant("invitation claim by token hash (unauthenticated)"))
        {
            inv = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(i => i.ClaimTokenHash == tokenHash && i.ClaimInstallId == installId, cancellationToken);
        }

        if (inv is null || inv.State == InvitationState.Revoked)
        {
            throw Problem.Of(ErrorCodes.InvitationRevoked);
        }

        // The claim token ends with the invitation, approved or not.
        return inv.ExpiresAt > clock.UtcNow ? Info(inv) : throw Problem.Of(ErrorCodes.InvitationExpired);
    }

    public async Task<GuardianProfileInfo> CompleteAsync(InvitationClaimInfo claim, CancellationToken cancellationToken)
    {
        using var _ = tenant.Scope(claim.TenantId);
        var inv = await LockedAsync(claim.InvitationId, cancellationToken);
        if (inv.State == InvitationState.Revoked || inv.ClaimId != claim.ClaimId)
        {
            throw Problem.Of(ErrorCodes.InvitationRevoked);
        }

        if (inv.ClaimCompletedAt is not null)
        {
            throw Problem.Of(ErrorCodes.InvitationAlreadyUsed);
        }

        if (inv.State != InvitationState.Redeemed)
        {
            throw Problem.Of(ErrorCodes.InvitationNotApproved);
        }

        var g = await db.Guardians.AsNoTracking().FirstAsync(x => x.Id == inv.GuardianId, cancellationToken);
        if (g.EffectiveState(clock.UtcNow) != GuardianState.Active)
        {
            throw Problem.Of(ErrorCodes.InvitationRevoked);
        }

        await RequireNewAccountAsync(g.UserId, g.TenantId, cancellationToken);
        var now = clock.UtcNow;
        inv.CompleteClaim(now);
        await db.SaveChangesAsync(cancellationToken);
        // The invited helper's phone signs in here: activity at this school (staff edits key on UpdatedAt, which this leaves alone).
        await db.Guardians.Where(x => x.Id == g.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastActiveAt, now), cancellationToken);
        return new GuardianProfileInfo(g.Id, g.TenantId, g.UserId, g.Kind, g.State, g.ValidUntil);
    }

    public async Task DecideAsync(Guid guardianId, Guid tenantId, PhoneApprovalRequest b, bool ownerMustBeActive, CancellationToken ct)
    {
        new Validator().Required("claimId", b.ClaimId).Required("decision", b.Decision).OneOf("decision", b.Decision, ["approve", "refuse"]).ThrowIfInvalid();
        using var _ = tenant.Scope(tenantId);
        await uow.ExecuteAsync(async t =>
        {
            var now = clock.UtcNow;
            var id = await db.Invitations.AsNoTracking().Where(i => i.GuardianId == guardianId && i.ClaimId == b.ClaimId).Select(i => (Guid?)i.Id).FirstOrDefaultAsync(t)
                ?? throw Waiting();
            var inv = await LockedAsync(id, t);
            if (inv.ClaimId != b.ClaimId || inv.EffectiveState(now) != InvitationState.AwaitingApproval)
            {
                throw Waiting();
            }

            if (ownerMustBeActive && !await db.Guardians.AnyAsync(x => x.Id == inv.CreatedByGuardianId && x.State == GuardianState.Active, t))
            {
                throw Problem.Forbidden("Only an active primary guardian can approve a phone.");
            }

            var g = await db.Guardians.FirstAsync(x => x.Id == guardianId, t);
            if (b.Decision == "refuse")
            {
                inv.Revoke();
                g.Revoke("Phone refused", now);
                await licensing.EndAccessAsync(g, returnSeat: true, "phone_refused", now, t);
                audit.Write(new AuditEntry(AuditAction.InvitationRevoked, AuditOutcome.Success, "guardian", g.Id.ToString(), "phone_refused", TenantId: tenantId));
                await db.SaveChangesAsync(t);
                return;
            }

            if (inv.ClaimTokenHash is not null)
            {
                await RequireNewAccountAsync(g.UserId, tenantId, t);
            }

            await invitations.ActivateAsync(inv, g.UserId, inv.ClaimFullName, byInvitedPerson: false, t);
        }, ct);

        static ApiProblemException Waiting() => Problem.Of(ErrorCodes.Conflict, "No such phone is waiting.");
    }

    /// <summary>
    /// A claim from outside may only open a brand-new account: otherwise the inviter could keep the code and open
    /// someone's account. Checked at claim, approval and completion, because the account can change in between.
    /// </summary>
    private async Task RequireNewAccountAsync(Guid userId, Guid tenantId, CancellationToken ct)
    {
        if (await profiles.HasOtherProfilesAsync(userId, tenantId, ct) || !await accounts.IsUnusedAsync(userId, ct))
        {
            throw Problem.Of(ErrorCodes.InvitationAccountExists);
        }
    }

    /// <summary>The invitation, read while nobody else can decide on it. Inside a unit of work and the tenant scope.</summary>
    private async Task<GuardianInvitation> LockedAsync(Guid id, CancellationToken ct)
    {
        await Licensing.LockInvitationAsync(db, id, ct);
        return await db.Invitations.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw Problem.Of(ErrorCodes.InvitationRevoked);
    }

    /// <summary>Counted before comparing and outside any transaction; the fifth wrong number revokes the invitation.</summary>
    private async Task CheckPhoneAsync(GuardianInvitationInfo info, string phone, CancellationToken ct)
    {
        using var _ = tenant.Scope(info.TenantId);
        var row = db.Invitations.Where(i => i.Id == info.InvitationId && i.State == InvitationState.Pending);
        if (await row.Where(i => i.WrongPhones < MaxWrongPhones).ExecuteUpdateAsync(u => u.SetProperty(i => i.WrongPhones, i => i.WrongPhones + 1), ct) == 0)
        {
            throw Problem.Of(ErrorCodes.InvitationRevoked);
        }

        if (phone == info.Phone)
        {
            await row.ExecuteUpdateAsync(u => u.SetProperty(i => i.WrongPhones, i => i.WrongPhones - 1), ct);
            return;
        }

        await row.Where(i => i.WrongPhones >= MaxWrongPhones).ExecuteUpdateAsync(u => u.SetProperty(i => i.State, InvitationState.Revoked), ct);
        throw Problem.Of(ErrorCodes.InvitationPhoneMismatch);
    }

    private async Task StartAsync(GuardianInvitation inv, ClaimPhone device, string? tokenHash, string? fullName, string? termsVersion, CancellationToken ct)
    {
        var g = await db.Guardians.AsNoTracking().FirstAsync(x => x.Id == inv.GuardianId, ct);
        if (g.State != GuardianState.PendingActivation)
        {
            throw Problem.Of(ErrorCodes.InvitationExpired);
        }

        var owner = await db.Guardians.AsNoTracking().FirstAsync(x => x.Id == inv.CreatedByGuardianId, ct);
        inv.StartClaim(Guid.CreateVersion7(), tokenHash, device.InstallId, device.Platform, device.Model, device.OsVersion, device.AppVersion,
            string.IsNullOrWhiteSpace(fullName) ? null : fullName.Trim(), termsVersion, clock.UtcNow);
        audit.Write(new AuditEntry(AuditAction.InvitationClaimed, AuditOutcome.Success, "guardian", g.Id.ToString(),
            Data: new Dictionary<string, object?> { ["model"] = device.Model }, TenantId: inv.TenantId, ActorDisplayOverride: g.FullName));
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync(owner.UserId, inv.TenantId, NotificationType.PhoneApprovalNeeded,
            new NotificationText(NotifyText.PhoneApproval, new Dictionary<string, string> { ["name"] = g.FullName.Split(' ')[0], ["device"] = device.Model }), new Dictionary<string, string> { ["guardianId"] = g.Id.ToString() }, ct);
    }

    private static void ThrowIfNotPending(string state)
    {
        if (state != InvitationState.Pending)
        {
            throw Problem.Of(state switch
            {
                InvitationState.Redeemed or InvitationState.AwaitingApproval => ErrorCodes.InvitationAlreadyUsed,
                InvitationState.Revoked => ErrorCodes.InvitationRevoked,
                _ => ErrorCodes.InvitationExpired,
            });
        }
    }

    private static InvitationClaimInfo Info(GuardianInvitation i) =>
        new(i.Id, i.ClaimId!.Value, i.TenantId, i.GuardianId, i.State == InvitationState.Redeemed, i.ExpiresAt,
            new ClaimPhone(i.ClaimInstallId!.Value, i.ClaimPlatform!, i.ClaimModel!, i.ClaimOsVersion!, i.ClaimAppVersion!), i.ClaimFullName, i.ClaimTermsVersion);
}
