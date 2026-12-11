using System.Security.Cryptography;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Domain.Localization;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Http;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Guardians.Domain;
using HomeBell.Modules.Identity.Contracts;
using HomeBell.Modules.Notifications.Contracts;
using HomeBell.Modules.Platform.Contracts;
using HomeBell.Modules.Schools.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using P = HomeBell.BuildingBlocks.Domain.Contract.Permission;

namespace HomeBell.Modules.Guardians.Infrastructure;

public sealed record ValidityInputDto(string? Mode, int? DurationDays, DateOnly? ValidUntil);

public sealed record GuardianValidityDto(string Mode, DateTimeOffset? ValidFrom, DateTimeOffset? ValidUntil, int? DurationDays);

public sealed record InvitationStatusDto(Guid Id, string State, DateTimeOffset ExpiresAt, DateTimeOffset CreatedAt, DateTimeOffset? RedeemedAt, InvitationClaimDto? Claim);

public sealed record AdditionalGuardianStudentDto(Guid StudentId, string FirstName);

public sealed record AdditionalGuardianDto(Guid GuardianId, Guid TenantId, string FullName, string MaskedPhone, string Relationship, string State,
    IReadOnlyList<AdditionalGuardianStudentDto> Students, GuardianValidityDto Validity, Guid SeatId, InvitationStatusDto? Invitation,
    DateTimeOffset? ActivatedAt, DateTimeOffset? LastPickupAt);

public sealed record GuardianInvitationCreatedDto(AdditionalGuardianDto Guardian, string Code, string DeepLink, DateTimeOffset ExpiresAt);

public sealed record InvitationOptionChildDto(Guid StudentId, string FirstName, string? PreferredName, string ClassName, string? SectionName);

public sealed record InvitationOptionSchoolDto(Guid TenantId, string TenantName, bool CanPurchaseSeats, IReadOnlyList<InvitationOptionChildDto> Children);

public sealed record InvitationOptionsDto(IReadOnlyList<InvitationOptionSchoolDto> Schools);

public sealed record CreateGuardianInvitationRequest(Guid? TenantId, Guid? SeatId, string? FullName, string? Phone, string? Relationship, List<Guid>? StudentIds, ValidityInputDto? Validity);

public sealed record UpdateAdditionalGuardianRequest(ValidityInputDto? Validity, List<Guid>? StudentIds);

public sealed record GrantSeatsRequest(Guid? PrimaryGuardianId, int? Count, string? Note);

public sealed record LicenseSeatListDto(IReadOnlyList<LicenseSeatInfo> Items);

public sealed record AdditionalGuardianListDto(IReadOnlyList<AdditionalGuardianDto> Items);

public sealed class GuardiansOptions
{
    /// <summary>Base of the invitation deep link; the code is appended.</summary>
    public string InvitationLinkBase { get; set; } = "https://homebell.app/invite/";

    /// <summary>Runs the validity expiry sweep in this process.</summary>
    public bool ExpiryWorkerEnabled { get; set; } = true;

    public int ExpirySweepSeconds { get; set; } = 60;
}

/// <summary>
/// Additional-guardian licensing (ADR-0005, ADR-0011): seats, invitations, validity modes. Seats and
/// invitations are tenant-owned; guardian-app callers act through <see cref="ITenantContext.Scope"/>.
/// </summary>
internal sealed class Licensing(
    GuardiansDbContext db,
    ITenantContext tenant,
    ITenantDirectory tenants,
    ITenantPlans plans,
    IStudentDirectory students,
    IKeyedHasher hasher,
    IAuditWriter audit,
    INotifier notifier,
    IGuardianAccessNotifier accessNotifier,
    IUnitOfWork uow,
    GuardianSignInSettings signIn,
    IClock clock)
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string NewCode() => string.Create(10, 0, (span, _) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }
    });

    public string HashCode(string normalized) => hasher.Hash(IGuardianInvitations.CodeHashPurpose, normalized);

    public async Task<(string? Timezone, DateTimeOffset TermEndsAt)> TermAsync(Guid tenantId, CancellationToken ct)
    {
        var tz = (await tenants.FindAsync(tenantId, ct))?.Timezone;
        var plan = await plans.FindAsync(tenantId, ct) ?? throw Problem.NotFound();
        return (tz, TenantTime.ToInstant(tz, plan.TermEnd, new TimeOnly(23, 59, 59)));
    }

    /// <summary>
    /// Validity end for <paramref name="input"/> starting at <paramref name="from"/> (ADR-0011).
    /// Throws INVALID_VALIDITY_WINDOW when fields are missing or outside the seat term.
    /// </summary>
    public static (DateTimeOffset ValidUntil, int? DurationDays) Compute(ValidityInputDto input, string? timezone, DateTimeOffset termEndsAt, DateTimeOffset from)
    {
        static ApiProblemException Bad() => Problem.Of(ErrorCodes.InvalidValidityWindow);
        DateTimeOffset Cap(DateTimeOffset d) => d < termEndsAt ? d : termEndsAt;
        switch (input.Mode)
        {
            case LicenseValidityMode.Permanent:
                return (termEndsAt, null);
            case LicenseValidityMode.Temporary:
                return input.DurationDays is { } days and >= 1 and <= 30 ? (Cap(from.AddDays(days)), days) : throw Bad();
            case LicenseValidityMode.ValidUntilDate:
                if (input.ValidUntil is not { } date)
                {
                    throw Bad();
                }

                var until = TenantTime.ToInstant(timezone, date, new TimeOnly(23, 59, 59));
                return until > termEndsAt || until <= from ? throw Bad() : (until, null);
            case LicenseValidityMode.OneTime:
                return (Cap(from.AddHours(24)), null);
            default:
                throw Bad();
        }
    }

    public static void ValidateValidity(Validator v, ValidityInputDto? validity, bool required)
    {
        if (required)
        {
            v.Required("validity", validity);
        }

        if (validity is not null)
        {
            v.Required("validity.mode", validity.Mode).OneOf("validity.mode", validity.Mode, LicenseValidityMode.All);
        }
    }

    /// <summary>The caller's primary profile in this school, active (FORBIDDEN / GUARDIAN_BLOCKED / GUARDIAN_DEACTIVATED otherwise).</summary>
    public async Task<Guardian> PrimaryAsync(Guid userId, Guid tenantId, CancellationToken ct)
    {
        using var _ = tenant.Scope(tenantId);
        var g = await db.Guardians.FirstOrDefaultAsync(x => x.UserId == userId && x.Kind == GuardianKind.Primary, ct)
            ?? throw Problem.Forbidden("Only the primary guardian can manage additional guardians.");
        return g.State switch
        {
            GuardianState.Active => g,
            GuardianState.Blocked => throw Problem.Of(ErrorCodes.GuardianBlocked),
            GuardianState.Deactivated => throw Problem.Of(ErrorCodes.GuardianDeactivated),
            _ => throw Problem.Forbidden("Only the primary guardian can manage additional guardians."),
        };
    }

    /// <summary>The caller's primary profile ids in every school.</summary>
    public async Task<List<Guardian>> MyPrimariesAsync(Guid userId, Guid? tenantId, CancellationToken ct)
    {
        using var _ = tenant.CrossTenant("guardian licensing: the caller's own primary profiles");
        return await db.Guardians.AsNoTracking()
            .Where(g => g.UserId == userId && g.Kind == GuardianKind.Primary && (tenantId == null || g.TenantId == tenantId))
            .Where(g => !signIn.SchoolCodes || g.State != GuardianState.PendingActivation)
            .ToListAsync(ct);
    }

    /// <summary>A delegate the caller invited (404 otherwise). Tracked, inside the delegate's tenant scope opened by the caller.</summary>
    public async Task<(Guardian Delegate, Guardian Owner)> ManagedAsync(Guid userId, Guid guardianId, CancellationToken ct)
    {
        Guardian? g;
        using (tenant.CrossTenant("guardian licensing: find a delegate the caller manages"))
        {
            g = await db.Guardians.AsNoTracking().FirstOrDefaultAsync(x => x.Id == guardianId && x.Kind == GuardianKind.Additional, ct);
        }

        if (g?.InvitedByGuardianId is not { } ownerId)
        {
            throw Problem.NotFound();
        }

        using var _ = tenant.Scope(g.TenantId);
        var owner = await db.Guardians.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ownerId, ct);
        return owner?.UserId == userId && !(signIn.SchoolCodes && owner.State == GuardianState.PendingActivation) ? (await db.Guardians.FirstAsync(x => x.Id == guardianId, ct), owner) : throw Problem.NotFound();
    }

    public static LicenseSeatInfo Seat(LicenseSeat s, DateTimeOffset now) =>
        new(s.Id, s.TenantId, s.OwnerGuardianId, s.Source, s.EffectiveState(now), s.TermEndsAt, s.ReassignmentsUsed, LicenseSeat.ReassignmentsLimit, s.AssignedGuardianId, s.CreatedAt);

    /// <summary>Primary guardian's view of delegates, all in one tenant (call inside that tenant's scope).</summary>
    public async Task<List<AdditionalGuardianDto>> ViewsAsync(Guid tenantId, IReadOnlyList<Guardian> delegates, CancellationToken ct)
    {
        var ids = delegates.Select(d => d.Id).ToList();
        var links = await db.Links.AsNoTracking().Where(l => ids.Contains(l.GuardianId)).ToListAsync(ct);
        var invitations = await db.Invitations.AsNoTracking().Where(i => ids.Contains(i.GuardianId)).ToListAsync(ct);
        var names = await students.GetManyAsync(tenantId, links.Where(l => l.RemovedAt == null).Select(l => l.StudentId).Distinct().ToList(), ct);
        var now = clock.UtcNow;
        return delegates.Select(g =>
        {
            var mine = links.Where(l => l.GuardianId == g.Id).ToList();
            var inv = invitations.Where(i => i.GuardianId == g.Id).MaxBy(i => i.CreatedAt);
            return new AdditionalGuardianDto(g.Id, g.TenantId, g.FullName, Phone.Mask(g.Phone),
                mine.OrderByDescending(l => l.CreatedAt).FirstOrDefault()?.Relationship ?? Relationship.Other,
                g.EffectiveState(now),
                mine.Where(l => l.RemovedAt == null && names.ContainsKey(l.StudentId))
                    .Select(l => new AdditionalGuardianStudentDto(l.StudentId, names[l.StudentId].FirstName)).ToList(),
                Validity(g),
                g.LicenseSeatId ?? Guid.Empty,
                inv is null ? null : new InvitationStatusDto(inv.Id, inv.EffectiveState(now), inv.ExpiresAt, inv.CreatedAt, inv.RedeemedAt, InvitationClaimDto.Of(inv, now)),
                g.ActivatedAt, g.LastPickupAt);
        }).ToList();
    }

    public static GuardianValidityDto Validity(Guardian g) =>
        new(g.ValidityMode ?? LicenseValidityMode.Permanent, g.ValidFrom, g.ValidUntil, g.DurationDays);

    public async Task<GuardianInvitationCreatedDto> CreateInvitationAsync(Guid userId, CreateGuardianInvitationRequest b, IUserAccounts accounts, IEntitlements entitlements, CancellationToken ct)
    {
        var v = new Validator()
            .Required("tenantId", b.TenantId).Required("seatId", b.SeatId)
            .Required("fullName", b.FullName).MaxLength("fullName", b.FullName, 120)
            .Required("phone", b.Phone).Pattern("phone", b.Phone, Phone.E164(), "Phone must be in international format, e.g. +15551234567.")
            .Required("relationship", b.Relationship).OneOf("relationship", b.Relationship, Relationship.All)
            .Required("studentIds", b.StudentIds).Must(b.StudentIds is null || b.StudentIds.Count > 0, "studentIds", "required", "Choose at least one child.");
        ValidateValidity(v, b.Validity, required: true);
        v.Must(string.IsNullOrWhiteSpace(b.FullName) || b.FullName.Trim().Length > 0, "fullName", "required", "Name is required.").ThrowIfInvalid();

        var tenantId = b.TenantId!.Value;
        var owner = await PrimaryAsync(userId, tenantId, ct);
        var now = clock.UtcNow;
        var phone = b.Phone!;
        var fullName = b.FullName!.Trim();
        var (tz, _) = await TermAsync(tenantId, ct);
        using var _ = tenant.Scope(tenantId);

        var seat = await db.Seats.FirstOrDefaultAsync(s => s.Id == b.SeatId && s.OwnerGuardianId == owner.Id, ct) ?? throw Problem.Of(ErrorCodes.NoAvailableSeat);
        if (!seat.CanAssign(now))
        {
            throw Problem.Of(seat.ReassignmentsUsed >= LicenseSeat.ReassignmentsLimit && seat.State != LicenseSeatState.Voided ? ErrorCodes.SeatReassignmentLimit : ErrorCodes.NoAvailableSeat);
        }

        var existing = await db.Guardians.Where(g => g.Phone == phone).ToListAsync(ct);
        if (phone == owner.Phone || existing.Any(g => g.State is not (GuardianState.Revoked or GuardianState.Expired) || g.Kind == GuardianKind.Primary))
        {
            throw Problem.Of(ErrorCodes.GuardianPhoneInUse);
        }

        var ownerStudents = await db.Links.AsNoTracking().Where(l => l.GuardianId == owner.Id && l.RemovedAt == null).Select(l => l.StudentId).ToListAsync(ct);
        var studentIds = b.StudentIds!.Distinct().ToList();
        if (studentIds.Any(id => !ownerStudents.Contains(id)))
        {
            throw Problem.Of(ErrorCodes.GuardianNotLinked);
        }

        await CheckPerStudentLimitAsync(tenantId, studentIds, exceptGuardianId: null, entitlements, ct);
        var (until, days) = Compute(b.Validity!, tz, seat.TermEndsAt, now);

        var delegateUserId = await accounts.EnsureByPhoneAsync(phone, fullName, ct);
        var g = existing.FirstOrDefault(x => x.UserId == delegateUserId);
        // Pending delegates get their validity window when they redeem; a fixed end date is known now.
        DateTimeOffset? pendingUntil = b.Validity!.Mode == LicenseValidityMode.ValidUntilDate ? until : null;
        if (g is null)
        {
            g = Guardian.Invited(Guid.CreateVersion7(), tenantId, delegateUserId, fullName, phone, owner.Id, seat.Id, b.Validity.Mode!, pendingUntil, days, now);
            db.Guardians.Add(g);
        }
        else
        {
            g.Reinvite(fullName, owner.Id, seat.Id, b.Validity.Mode!, pendingUntil, days, now);
            foreach (var old in await db.Links.Where(l => l.GuardianId == g.Id && l.RemovedAt == null).ToListAsync(ct))
            {
                old.Remove(now);
            }
        }

        foreach (var studentId in studentIds)
        {
            db.Links.Add(new GuardianStudentLink(Guid.CreateVersion7(), tenantId, g.Id, studentId, b.Relationship!, false, now));
        }

        seat.Assign(g.Id, now);
        var code = NewCode();
        var inv = new GuardianInvitation(Guid.CreateVersion7(), tenantId, seat.Id, g.Id, owner.Id, fullName, phone, b.Relationship!, [.. studentIds], HashCode(code), now);
        db.Invitations.Add(inv);
        audit.Write(new AuditEntry(AuditAction.InvitationCreated, AuditOutcome.Success, "guardian", g.Id.ToString(),
            Data: new Dictionary<string, object?> { ["validity"] = b.Validity.Mode, ["seatId"] = seat.Id }, TenantId: tenantId));
        await db.SaveChangesAsync(ct);
        return new GuardianInvitationCreatedDto((await ViewsAsync(tenantId, [g], ct))[0], code, "", inv.ExpiresAt);
    }

    /// <summary>additional_guardians.max_per_student (ADR-0011); counts active and pending delegates per child.</summary>
    public async Task CheckPerStudentLimitAsync(Guid tenantId, IReadOnlyCollection<Guid> studentIds, Guid? exceptGuardianId, IEntitlements entitlements, CancellationToken ct)
    {
        var max = (await entitlements.ResolveAsync(tenantId, ct)).Limits.FirstOrDefault(l => l.Key == LimitKey.AdditionalGuardiansMaxPerStudent)?.Value;
        if (max is null)
        {
            return;
        }

        var counts = await (from l in db.Links.AsNoTracking()
                            where studentIds.Contains(l.StudentId) && !l.IsPrimary && l.RemovedAt == null && l.GuardianId != exceptGuardianId
                            join g in db.Guardians.AsNoTracking() on l.GuardianId equals g.Id
                            where g.State == GuardianState.Active || g.State == GuardianState.PendingActivation
                            group l by l.StudentId into x
                            select new { x.Key, Count = x.Count() }).ToListAsync(ct);
        if (counts.Any(c => c.Count >= max))
        {
            throw Problem.Of(ErrorCodes.AdditionalGuardianLimitReached, meta: new Dictionary<string, object?> { ["limit"] = max });
        }
    }

    /// <summary>The delegate's access ended (revoked, expired, refunded): close pending invitations and return the seat.</summary>
    public async Task EndAccessAsync(Guardian g, bool returnSeat, string reasonCode, DateTimeOffset now, CancellationToken ct)
    {
        AccessChanged(g, reasonCode);
        db.JoinUnitOfWork();
        await db.SignInCodes.Where(c => c.GuardianId == g.Id && c.State == SignInCodeState.Open)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.State, SignInCodeState.Revoked), ct);
        // Also one that waits for approval: its claim token must stop working.
        foreach (var inv in await db.Invitations.Where(i => i.GuardianId == g.Id
            && (i.State == InvitationState.Pending || i.State == InvitationState.AwaitingApproval)).ToListAsync(ct))
        {
            inv.Revoke();
        }

        if (returnSeat && g.LicenseSeatId is { } seatId && await db.Seats.FirstOrDefaultAsync(s => s.Id == seatId, ct) is { } seat && seat.AssignedGuardianId == g.Id)
        {
            seat.Return(now);
        }
    }

    /// <summary>One claim, decision, sign-in or resend at a time per invitation. Inside a unit of work.</summary>
    public static Task LockInvitationAsync(GuardiansDbContext db, Guid invitationId, CancellationToken ct)
    {
        db.JoinUnitOfWork();
        return db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"invitation:" + invitationId}, 0))", ct);
    }

    /// <summary>Queues <c>guardian.access.changed</c> for after the current unit of work commits.</summary>
    public void AccessChanged(Guardian g, string? reasonCode)
    {
        var change = new GuardianAccessChange(g.TenantId, g.Id, g.UserId, g.State, reasonCode);
        uow.AfterCommit(ct => accessNotifier.AccessChangedAsync(change, ct));
    }

    public async Task NotifyRedeemedAsync(Guardian g, Guardian owner, CancellationToken ct) =>
        await notifier.NotifyAsync(owner.UserId, g.TenantId, NotificationType.InvitationRedeemed,
            new NotificationText(NotifyText.InvitationRedeemed, new Dictionary<string, string> { ["name"] = g.FullName.Split(' ')[0], ["fullName"] = g.FullName }),
            new Dictionary<string, string> { ["guardianId"] = g.Id.ToString() }, ct);
}

/// <summary>Cross-module seat access for Billing (store purchases and refunds).</summary>
internal sealed class LicenseSeats(GuardiansDbContext db, ITenantContext tenant, Licensing licensing, IAuditWriter audit, IClock clock) : ILicenseSeats
{
    public async Task<Guid?> PrimaryGuardianIdAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken)
    {
        using var _ = tenant.Scope(tenantId);
        return await db.Guardians.AsNoTracking()
            .Where(g => g.UserId == userId && g.Kind == GuardianKind.Primary && g.State == GuardianState.Active)
            .Select(g => (Guid?)g.Id).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<DateTimeOffset> TermEndsAtAsync(Guid tenantId, CancellationToken cancellationToken) =>
        (await licensing.TermAsync(tenantId, cancellationToken)).TermEndsAt;

    public async Task<LicenseSeatInfo> GrantPurchasedAsync(Guid tenantId, Guid ownerGuardianId, Guid purchaseRecordId, CancellationToken cancellationToken)
    {
        var termEndsAt = await TermEndsAtAsync(tenantId, cancellationToken);
        var now = clock.UtcNow;
        using var _ = tenant.Scope(tenantId);
        var seat = new LicenseSeat(Guid.CreateVersion7(), tenantId, ownerGuardianId, LicenseSeatSource.Purchase, termEndsAt, purchaseRecordId, now);
        db.Seats.Add(seat);
        audit.Write(new AuditEntry(AuditAction.SeatPurchased, AuditOutcome.Success, "license_seat", seat.Id.ToString(),
            Data: new Dictionary<string, object?> { ["purchaseRecordId"] = purchaseRecordId }, TenantId: tenantId));
        await db.SaveChangesAsync(cancellationToken);
        return Licensing.Seat(seat, now);
    }

    public async Task<LicenseSeatInfo?> FindByPurchaseAsync(Guid tenantId, Guid purchaseRecordId, CancellationToken cancellationToken)
    {
        using var _ = tenant.Scope(tenantId);
        var seat = await db.Seats.AsNoTracking().FirstOrDefaultAsync(s => s.PurchaseRecordId == purchaseRecordId, cancellationToken);
        return seat is null ? null : Licensing.Seat(seat, clock.UtcNow);
    }

    public async Task VoidPurchasedAsync(Guid tenantId, Guid purchaseRecordId, string reason, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        using var _ = tenant.Scope(tenantId);
        var seat = await db.Seats.FirstOrDefaultAsync(s => s.PurchaseRecordId == purchaseRecordId, cancellationToken);
        if (seat is null || seat.State == LicenseSeatState.Voided)
        {
            return;
        }

        seat.Void(now);
        if (seat.AssignedGuardianId is { } gid && await db.Guardians.FirstOrDefaultAsync(g => g.Id == gid, cancellationToken) is { } g
            && g.State is GuardianState.Active or GuardianState.PendingActivation)
        {
            g.Expire("Store purchase refunded", now);
            await licensing.EndAccessAsync(g, returnSeat: false, "store_refunded", now, cancellationToken);
        }

        audit.Write(new AuditEntry(AuditAction.SeatVoided, AuditOutcome.Success, "license_seat", seat.Id.ToString(), reason,
            new Dictionary<string, object?> { ["purchaseRecordId"] = purchaseRecordId, ["guardianId"] = seat.AssignedGuardianId }, TenantId: tenantId));
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Invitation lookup and redemption for Identity's unauthenticated flow (cross-tenant by code hash).</summary>
internal sealed class GuardianInvitations(GuardiansDbContext db, ITenantContext tenant, ITenantDirectory tenants, IStudentDirectory students,
    Licensing licensing, IAuditWriter audit, IClock clock) : IGuardianInvitations
{
    public async Task<GuardianInvitationInfo?> FindByCodeHashAsync(string codeHash, CancellationToken cancellationToken)
    {
        GuardianInvitation? inv;
        using (tenant.CrossTenant("invitation lookup by code hash (unauthenticated redeem flow)"))
        {
            inv = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(i => i.CodeHash == codeHash, cancellationToken);
        }

        return inv is null ? null : await InfoAsync(inv, cancellationToken);
    }

    public async Task<GuardianInvitationInfo?> GetAsync(Guid invitationId, CancellationToken cancellationToken)
    {
        GuardianInvitation? inv;
        using (tenant.CrossTenant("invitation by id (unauthenticated redeem flow)"))
        {
            inv = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invitationId, cancellationToken);
        }

        return inv is null ? null : await InfoAsync(inv, cancellationToken);
    }

    public async Task RedeemAsync(Guid invitationId, Guid userId, string? fullName, CancellationToken cancellationToken)
    {
        var info = await GetAsync(invitationId, cancellationToken) ?? throw Problem.Of(ErrorCodes.InvitationNotFound);
        using var _ = tenant.Scope(info.TenantId);
        var inv = await db.Invitations.FirstAsync(i => i.Id == invitationId, cancellationToken);
        if (inv.State != InvitationState.Pending)
        {
            throw Problem.Of(ErrorCodes.InvitationExpired);
        }

        await ActivateAsync(inv, userId, fullName, byInvitedPerson: true, cancellationToken);
    }

    /// <summary>The delegate is let in (OTP redeemed, or a phone approved): validity starts now. Inside a unit of work and the tenant scope.</summary>
    public async Task ActivateAsync(GuardianInvitation inv, Guid userId, string? fullName, bool byInvitedPerson, CancellationToken cancellationToken)
    {
        var (tz, termEndsAt) = await licensing.TermAsync(inv.TenantId, cancellationToken);
        var now = clock.UtcNow;
        var g = await db.Guardians.FirstAsync(x => x.Id == inv.GuardianId, cancellationToken);
        if (inv.EffectiveState(now) is not (InvitationState.Pending or InvitationState.AwaitingApproval) || g.UserId != userId || g.State != GuardianState.PendingActivation)
        {
            throw Problem.Of(ErrorCodes.InvitationExpired);
        }

        var seat = await db.Seats.FirstAsync(s => s.Id == inv.SeatId, cancellationToken);
        var (until, days) = Licensing.Compute(
            new ValidityInputDto(g.ValidityMode, g.DurationDays, g.ValidityMode == LicenseValidityMode.ValidUntilDate && g.ValidUntil is { } u ? DateOnly.FromDateTime(TenantTime.Local(tz, u).Date.ToDateTime(TimeOnly.MinValue)) : null),
            tz, seat.TermEndsAt < termEndsAt ? seat.TermEndsAt : termEndsAt, now);
        if (!string.IsNullOrWhiteSpace(fullName))
        {
            g.Rename(fullName.Trim(), now);
        }

        inv.Redeem(userId, now);
        g.Activate(now);
        if (byInvitedPerson)
        {
            g.LastActiveAt = now; // the invited helper signing in at this school
        }

        g.SetValidity(g.ValidityMode ?? LicenseValidityMode.Permanent, now, until, days, now);
        audit.Write(new AuditEntry(AuditAction.InvitationRedeemed, AuditOutcome.Success, "guardian", g.Id.ToString(), TenantId: inv.TenantId,
            ActorIdOverride: byInvitedPerson ? userId : null, ActorDisplayOverride: byInvitedPerson ? g.FullName : null));
        await db.SaveChangesAsync(cancellationToken);
        var owner = await db.Guardians.AsNoTracking().FirstAsync(x => x.Id == inv.CreatedByGuardianId, cancellationToken);
        await licensing.NotifyRedeemedAsync(g, owner, cancellationToken);
    }

    private async Task<GuardianInvitationInfo> InfoAsync(GuardianInvitation inv, CancellationToken ct)
    {
        using var _ = tenant.Scope(inv.TenantId);
        var g = await db.Guardians.AsNoTracking().FirstAsync(x => x.Id == inv.GuardianId, ct);
        var owner = await db.Guardians.AsNoTracking().FirstAsync(x => x.Id == inv.CreatedByGuardianId, ct);
        var names = await students.GetManyAsync(inv.TenantId, inv.StudentIds, ct);
        var t = await tenants.FindAsync(inv.TenantId, ct);
        var state = inv.EffectiveState(clock.UtcNow);
        return new GuardianInvitationInfo(inv.Id, inv.TenantId, t?.Name ?? "", g.Id, g.UserId, state, inv.Phone, owner.FullName.Split(' ')[0],
            inv.StudentIds.Where(names.ContainsKey).Select(id => names[id].FirstName).ToList(), inv.Relationship, g.ValidityMode ?? LicenseValidityMode.Permanent,
            g.ValidUntil, g.DurationDays, inv.ExpiresAt, inv.CodeHash);
    }
}

/// <summary>one_time delegates lose access at their first acknowledged pickup (ADR-0011). Runs inside Dismissal's unit of work.</summary>
internal sealed class GuardianAccessEvents(GuardiansDbContext db, ITenantContext tenant, Licensing licensing, IAuditWriter audit, IClock clock) : IGuardianAccessEvents
{
    public async Task PickupAcknowledgedAsync(Guid tenantId, Guid guardianId, CancellationToken cancellationToken)
    {
        using var _ = tenant.Scope(tenantId);
        var g = await db.Guardians.FirstOrDefaultAsync(x => x.Id == guardianId, cancellationToken);
        if (g is null)
        {
            return;
        }

        var now = clock.UtcNow;
        g.RecordPickup(now);
        if (g.ValidityMode != LicenseValidityMode.OneTime || g.State != GuardianState.Active)
        {
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        g.Expire("One-time access used", now);
        await licensing.EndAccessAsync(g, returnSeat: true, "one_time_used", now, cancellationToken);
        audit.Write(new AuditEntry(AuditAction.GuardianUpdated, AuditOutcome.Success, "guardian", g.Id.ToString(), "one_time_used", TenantId: tenantId));
        await db.SaveChangesAsync(cancellationToken);
    }
}

public interface IGuardianExpirySweep
{
    /// <summary>Marks delegates past their validity end as expired and returns their seats. Returns how many changed.</summary>
    Task<int> SweepAsync(CancellationToken cancellationToken);
}

internal sealed class GuardianExpirySweep(GuardiansDbContext db, ITenantContext tenant, Licensing licensing, IAuditWriter audit, IUnitOfWork uow, IClock clock) : IGuardianExpirySweep
{
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        List<(Guid Id, Guid TenantId)> due;
        using (tenant.CrossTenant("guardian validity expiry sweep"))
        {
            due = (await db.Guardians.AsNoTracking()
                    .Where(g => g.Kind == GuardianKind.Additional && g.State == GuardianState.Active && g.ValidUntil != null && g.ValidUntil <= now)
                    .OrderBy(g => g.ValidUntil).Take(200).Select(g => new { g.Id, g.TenantId }).ToListAsync(cancellationToken))
                .Select(x => (x.Id, x.TenantId)).ToList();
        }

        // Finished sign-in codes: the school sees the last 90 days.
        var old = now.AddDays(-90);
        using (tenant.CrossTenant("sign-in code clean-up"))
        {
            await db.SignInCodes.Where(c => c.ExpiresAt < old).ExecuteDeleteAsync(cancellationToken);
        }

        var changed = 0;
        foreach (var (id, tenantId) in due)
        {
            using var _ = tenant.Scope(tenantId);
            db.ChangeTracker.Clear();
            try
            {
                changed += await uow.ExecuteAsync(async t =>
                {
                    var g = await db.Guardians.FirstOrDefaultAsync(x => x.Id == id && x.State == GuardianState.Active, t);
                    if (g is null)
                    {
                        return 0;
                    }

                    g.Expire("Access period ended", now);
                    await licensing.EndAccessAsync(g, returnSeat: true, "validity_ended", now, t);
                    audit.Write(new AuditEntry(AuditAction.GuardianUpdated, AuditOutcome.Success, "guardian", g.Id.ToString(), "validity_ended", TenantId: tenantId));
                    await db.SaveChangesAsync(t);
                    return 1;
                }, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another instance (or a request) changed it first.
            }
        }

        return changed;
    }
}

internal sealed class GuardianExpiryWorker(IServiceScopeFactory scopes, GuardiansOptions options, ILogger<GuardianExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, options.ExpirySweepSeconds)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IGuardianExpirySweep>().SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Guardian expiry sweep failed");
            }
        }
    }
}

/// <summary>Guardian-app licensing endpoints (/v1/me/...) and school seat grants.</summary>
internal static class LicensingEndpoints
{
    private static readonly string[] PurchaseScopes = [SessionScope.Full, SessionScope.GuardianLicensePurchase];

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var me = endpoints.MapGroup("/v1/me");

        me.MapGet("/license-seats", async (Guid? tenantId, ICurrentActor actor, Licensing licensing, GuardiansDbContext db, ITenantContext tenant, IClock clock, CancellationToken ct) =>
        {
            var mine = (await licensing.MyPrimariesAsync(actor.Id!.Value, tenantId, ct)).Select(g => g.Id).ToList();
            using var _ = tenant.CrossTenant("guardian licensing: the caller's own seats");
            var seats = await db.Seats.AsNoTracking().Where(s => mine.Contains(s.OwnerGuardianId)).OrderBy(s => s.CreatedAt).ToListAsync(ct);
            var now = clock.UtcNow;
            return new LicenseSeatListDto(seats.Select(s => Licensing.Seat(s, now)).ToList());
        }).RequireGuardian(PurchaseScopes);

        me.MapGet("/guardians", async (Guid? tenantId, ICurrentActor actor, Licensing licensing, GuardiansDbContext db, ITenantContext tenant, CancellationToken ct) =>
        {
            var items = new List<AdditionalGuardianDto>();
            foreach (var owner in await licensing.MyPrimariesAsync(actor.Id!.Value, tenantId, ct))
            {
                using var _ = tenant.Scope(owner.TenantId);
                var delegates = await db.Guardians.AsNoTracking().Where(g => g.Kind == GuardianKind.Additional && g.InvitedByGuardianId == owner.Id)
                    .OrderBy(g => g.CreatedAt).ToListAsync(ct);
                items.AddRange(await licensing.ViewsAsync(owner.TenantId, delegates, ct));
            }

            return new AdditionalGuardianListDto(items);
        }).RequireGuardian(PurchaseScopes);

        // What an invitation needs, and no more: the purchase-only session cannot read /v1/me/children.
        me.MapGet("/invitation-options", async (ICurrentActor actor, Licensing licensing, GuardiansDbContext db, ITenantContext tenant, ITenantDirectory tenants,
            IStudentDirectory students, IEntitlements entitlements, CancellationToken ct) =>
        {
            var owners = (await licensing.MyPrimariesAsync(actor.Id!.Value, null, ct)).Where(g => g.State == GuardianState.Active).ToList();
            var info = await tenants.GetManyAsync(owners.Select(g => g.TenantId).Distinct().ToList(), ct);
            var schools = new List<InvitationOptionSchoolDto>();
            foreach (var owner in owners.Where(o => info.ContainsKey(o.TenantId)).OrderBy(o => info[o.TenantId].Name, StringComparer.OrdinalIgnoreCase))
            {
                using var _ = tenant.Scope(owner.TenantId);
                var ids = await db.Links.AsNoTracking().Where(l => l.GuardianId == owner.Id && l.RemovedAt == null).Select(l => l.StudentId).ToListAsync(ct);
                var refs = await students.GetManyAsync(owner.TenantId, ids, ct);
                schools.Add(new InvitationOptionSchoolDto(owner.TenantId, info[owner.TenantId].Name,
                    await entitlements.HasFeatureAsync(owner.TenantId, FeatureKey.GuardiansAdditionalPurchase, ct),
                    ids.Where(refs.ContainsKey).Select(id => refs[id]).OrderBy(s => s.FirstName, StringComparer.OrdinalIgnoreCase)
                        .Select(s => new InvitationOptionChildDto(s.Id, s.FirstName, s.PreferredName, s.ClassName, s.SectionName)).ToList()));
            }

            return new InvitationOptionsDto(schools);
        }).RequireGuardian(PurchaseScopes);

        me.MapPost("/guardian-invitations", async (CreateGuardianInvitationRequest b, ICurrentActor actor, Licensing licensing, IUserAccounts accounts, IEntitlements entitlements,
            GuardiansOptions options, IUnitOfWork uow, CancellationToken ct) =>
        {
            var created = await uow.ExecuteAsync(t => licensing.CreateInvitationAsync(actor.Id!.Value, b, accounts, entitlements, t), ct);
            return Results.Json(created with { DeepLink = options.InvitationLinkBase + created.Code }, JsonDefaults.Options, statusCode: StatusCodes.Status201Created);
        }).RequireGuardian(PurchaseScopes).RequireIdempotency("guardians.invitation.create");

        me.MapPatch("/guardians/{guardianId:guid}", async (Guid guardianId, UpdateAdditionalGuardianRequest b, ICurrentActor actor, Licensing licensing, GuardiansDbContext db,
            ITenantContext tenant, IEntitlements entitlements, IAuditWriter audit, IClock clock, CancellationToken ct) =>
        {
            var v = new Validator()
                .Must(b.Validity is not null || b.StudentIds is not null, "validity", "required", "Change the validity or the children.")
                .Must(b.StudentIds is null || b.StudentIds.Count > 0, "studentIds", "required", "Choose at least one child.");
            Licensing.ValidateValidity(v, b.Validity, required: false);
            v.ThrowIfInvalid();
            var (g, owner) = await licensing.ManagedAsync(actor.Id!.Value, guardianId, ct);
            var (tz, _) = await licensing.TermAsync(g.TenantId, ct);
            var now = clock.UtcNow;
            using var _ = tenant.Scope(g.TenantId);
            if (g.State is GuardianState.Revoked or GuardianState.Expired || g.EffectiveState(now) == GuardianState.Expired)
            {
                throw Problem.Of(ErrorCodes.InvalidValidityWindow, "This guardian's access has ended; invite them again.");
            }

            if (b.Validity is not null)
            {
                var seat = await db.Seats.AsNoTracking().FirstAsync(s => s.Id == g.LicenseSeatId, ct);
                var (until, days) = Licensing.Compute(b.Validity, tz, seat.TermEndsAt, g.ValidFrom ?? now);
                var active = g.ActivatedAt is not null;
                g.SetValidity(b.Validity.Mode!, g.ValidFrom, active || b.Validity.Mode == LicenseValidityMode.ValidUntilDate ? until : null, days, now);
            }

            if (b.StudentIds is not null)
            {
                var ids = b.StudentIds.Distinct().ToList();
                var allowed = await db.Links.AsNoTracking().Where(l => l.GuardianId == owner.Id && l.RemovedAt == null).Select(l => l.StudentId).ToListAsync(ct);
                if (ids.Any(id => !allowed.Contains(id)))
                {
                    throw Problem.Of(ErrorCodes.GuardianNotLinked);
                }

                var current = await db.Links.Where(l => l.GuardianId == g.Id && l.RemovedAt == null).ToListAsync(ct);
                var added = ids.Where(id => current.All(l => l.StudentId != id)).ToList();
                await licensing.CheckPerStudentLimitAsync(g.TenantId, added, g.Id, entitlements, ct);
                var relationship = current.FirstOrDefault()?.Relationship ?? Relationship.Other;
                foreach (var l in current.Where(l => !ids.Contains(l.StudentId)))
                {
                    l.Remove(now);
                }

                foreach (var id in added)
                {
                    db.Links.Add(new GuardianStudentLink(Guid.CreateVersion7(), g.TenantId, g.Id, id, relationship, false, now));
                }
            }

            audit.Write(new AuditEntry(AuditAction.GuardianUpdated, AuditOutcome.Success, "guardian", g.Id.ToString(), TenantId: g.TenantId));
            await db.SaveChangesAsync(ct);
            return (await licensing.ViewsAsync(g.TenantId, [g], ct))[0];
        }).RequireGuardian();

        me.MapPost("/guardians/{guardianId:guid}/revoke", async (Guid guardianId, ICurrentActor actor, Licensing licensing, GuardiansDbContext db, ITenantContext tenant,
            IAuditWriter audit, IUnitOfWork uow, IClock clock, CancellationToken ct) =>
        {
            var (g, _) = await licensing.ManagedAsync(actor.Id!.Value, guardianId, ct);
            if (g.State == GuardianState.Revoked)
            {
                throw Problem.Of(ErrorCodes.Conflict, "Already revoked.");
            }

            var now = clock.UtcNow;
            using var _ = tenant.Scope(g.TenantId);
            var hadAccess = g.State is GuardianState.Active or GuardianState.PendingActivation;
            await uow.ExecuteAsync(async t =>
            {
                g.Revoke("Revoked by primary guardian", now);
                await licensing.EndAccessAsync(g, returnSeat: hadAccess, "revoked_by_primary", now, t);
                audit.Write(new AuditEntry(AuditAction.GuardianRevoked, AuditOutcome.Success, "guardian", g.Id.ToString(), "revoked_by_primary", TenantId: g.TenantId));
                await db.SaveChangesAsync(t);
            }, ct);
            return (await licensing.ViewsAsync(g.TenantId, [g], ct))[0];
        }).RequireGuardian();

        me.MapPost("/guardians/{guardianId:guid}/invitation/resend", async (Guid guardianId, ICurrentActor actor, Licensing licensing, GuardiansDbContext db, ITenantContext tenant,
            GuardiansOptions options, IAuditWriter audit, IUnitOfWork uow, IClock clock, CancellationToken ct) =>
        {
            var (g, _) = await licensing.ManagedAsync(actor.Id!.Value, guardianId, ct);
            return await uow.ExecuteAsync(async t =>
            {
                var now = clock.UtcNow;
                using var _ = tenant.Scope(g.TenantId);
                var latest = await db.Invitations.AsNoTracking().Where(i => i.GuardianId == g.Id).OrderByDescending(i => i.CreatedAt).Select(i => i.Id).FirstOrDefaultAsync(t);
                await Licensing.LockInvitationAsync(db, latest, t);
                var inv = await db.Invitations.FirstOrDefaultAsync(i => i.Id == latest, t);
                if (inv is null || inv.State is InvitationState.Redeemed or InvitationState.Revoked || g.State != GuardianState.PendingActivation)
                {
                    throw Problem.Of(ErrorCodes.Conflict, "This invitation can no longer be resent.");
                }

                var code = Licensing.NewCode();
                inv.Regenerate(licensing.HashCode(code), now);
                audit.Write(new AuditEntry(AuditAction.InvitationResent, AuditOutcome.Success, "guardian", g.Id.ToString(), TenantId: g.TenantId));
                await db.SaveChangesAsync(t);
                return new GuardianInvitationCreatedDto((await licensing.ViewsAsync(g.TenantId, [g], t))[0], code, options.InvitationLinkBase + code, inv.ExpiresAt);
            }, ct);
        }).RequireGuardian();

        endpoints.MapPost("/v1/t/{tenantId:guid}/license-seats/grants", async (Guid tenantId, GrantSeatsRequest b, GuardiansDbContext db, Licensing licensing,
            IEntitlements entitlements, IAuditWriter audit, IClock clock, CancellationToken ct) =>
        {
            new Validator()
                .Required("primaryGuardianId", b.PrimaryGuardianId)
                .Required("count", b.Count).Must(b.Count is null or (>= 1 and <= 10), "count", "out_of_range", "Grant between 1 and 10 seats.")
                .Required("note", b.Note).MaxLength("note", b.Note, 2000)
                .ThrowIfInvalid();
            if (!await entitlements.HasFeatureAsync(tenantId, FeatureKey.GuardiansSchoolGrantedSeats, ct))
            {
                throw Problem.Of(ErrorCodes.FeatureNotEntitled, meta: new Dictionary<string, object?> { ["feature"] = FeatureKey.GuardiansSchoolGrantedSeats });
            }

            var g = await db.Guardians.FirstOrDefaultAsync(x => x.Id == b.PrimaryGuardianId, ct) ?? throw Problem.NotFound();
            if (g.Kind != GuardianKind.Primary)
            {
                throw Problem.Forbidden("Seats can only be granted to primary guardians.");
            }

            var (_, termEndsAt) = await licensing.TermAsync(tenantId, ct);
            var now = clock.UtcNow;
            var seats = Enumerable.Range(0, b.Count!.Value)
                .Select(_ => new LicenseSeat(Guid.CreateVersion7(), tenantId, g.Id, LicenseSeatSource.SchoolGrant, termEndsAt, null, now)).ToList();
            db.Seats.AddRange(seats);
            audit.Write(new AuditEntry(AuditAction.SeatGranted, AuditOutcome.Success, "guardian", g.Id.ToString(),
                Data: new Dictionary<string, object?> { ["count"] = b.Count, ["note"] = b.Note }, TenantId: tenantId));
            await db.SaveChangesAsync(ct);
            return Results.Json(new LicenseSeatListDto(seats.Select(s => Licensing.Seat(s, now)).ToList()), JsonDefaults.Options, statusCode: StatusCodes.Status201Created);
        }).RequireTenantPermission(P.SchoolGuardiansWrite, isWrite: true).RequireIdempotency("guardians.seats.grant");
    }
}
