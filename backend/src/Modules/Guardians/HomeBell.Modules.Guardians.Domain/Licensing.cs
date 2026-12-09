using HomeBell.BuildingBlocks.Domain;
using HomeBell.BuildingBlocks.Domain.Contract;

namespace HomeBell.Modules.Guardians.Domain;

/// <summary>
/// One additional-guardian license for one school term (ADR-0011), owned by a primary guardian. Bought in
/// the app (Billing) or granted by the school or platform. Tenant-owned (RLS).
/// </summary>
public sealed class LicenseSeat : Entity, ITenantOwned
{
    /// <summary>A seat can be handed to a new delegate at most this many times per term.</summary>
    public const int ReassignmentsLimit = 5;

    private LicenseSeat()
        : base(Guid.Empty)
    {
    }

    public LicenseSeat(Guid id, Guid tenantId, Guid ownerGuardianId, string source, DateTimeOffset termEndsAt, Guid? purchaseRecordId, DateTimeOffset createdAt)
        : base(id)
    {
        TenantId = tenantId;
        OwnerGuardianId = ownerGuardianId;
        Source = source;
        State = LicenseSeatState.Available;
        TermEndsAt = termEndsAt;
        PurchaseRecordId = purchaseRecordId;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid TenantId { get; private set; }

    public Guid OwnerGuardianId { get; private set; }

    /// <summary>Contract LicenseSeatSource.</summary>
    public string Source { get; private set; } = LicenseSeatSource.Purchase;

    /// <summary>Contract LicenseSeatState.</summary>
    public string State { get; private set; } = LicenseSeatState.Available;

    public DateTimeOffset TermEndsAt { get; private set; }

    public int ReassignmentsUsed { get; private set; }

    public Guid? AssignedGuardianId { get; private set; }

    /// <summary>Billing purchase record for store-bought seats.</summary>
    public Guid? PurchaseRecordId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Contract state as of <paramref name="now"/> (a seat past its term end is expired).</summary>
    public string EffectiveState(DateTimeOffset now) =>
        State is LicenseSeatState.Available or LicenseSeatState.Assigned && TermEndsAt <= now ? LicenseSeatState.Expired : State;

    public bool CanAssign(DateTimeOffset now) => EffectiveState(now) == LicenseSeatState.Available && ReassignmentsUsed < ReassignmentsLimit;

    public void Assign(Guid guardianId, DateTimeOffset at)
    {
        State = LicenseSeatState.Assigned;
        AssignedGuardianId = guardianId;
        ReassignmentsUsed++;
        UpdatedAt = at;
    }

    /// <summary>The delegate expired or was revoked: the seat is free again while reassignments and term remain.</summary>
    public void Return(DateTimeOffset at)
    {
        if (State != LicenseSeatState.Assigned)
        {
            return;
        }

        AssignedGuardianId = null;
        State = ReassignmentsUsed < ReassignmentsLimit && TermEndsAt > at ? LicenseSeatState.Available : LicenseSeatState.Expired;
        UpdatedAt = at;
    }

    /// <summary>The store refunded or revoked the purchase (observed, never initiated by HomeBell).</summary>
    public void Void(DateTimeOffset at)
    {
        State = LicenseSeatState.Voided;
        UpdatedAt = at;
    }
}

/// <summary>
/// Invitation of an additional guardian. The 10-character code is shown once; only its keyed hash is
/// stored. The OTP goes only to <see cref="Phone"/>. Tenant-owned (RLS).
/// </summary>
public sealed class GuardianInvitation : Entity, ITenantOwned
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(3);

    private GuardianInvitation()
        : base(Guid.Empty)
    {
    }

    public GuardianInvitation(Guid id, Guid tenantId, Guid seatId, Guid guardianId, Guid createdByGuardianId, string fullName, string phone, string relationship,
        Guid[] studentIds, string codeHash, DateTimeOffset createdAt)
        : base(id)
    {
        TenantId = tenantId;
        SeatId = seatId;
        GuardianId = guardianId;
        CreatedByGuardianId = createdByGuardianId;
        FullName = fullName;
        Phone = phone;
        Relationship = relationship;
        StudentIds = studentIds;
        CodeHash = codeHash;
        CreatedAt = createdAt;
        ExpiresAt = createdAt + Lifetime;
        State = InvitationState.Pending;
    }

    public Guid TenantId { get; private set; }

    public Guid SeatId { get; private set; }

    /// <summary>The pending additional-guardian profile this invitation activates.</summary>
    public Guid GuardianId { get; private set; }

    public Guid CreatedByGuardianId { get; private set; }

    public string FullName { get; private set; } = string.Empty;

    public string Phone { get; private set; } = string.Empty;

    public string Relationship { get; private set; } = BuildingBlocks.Domain.Contract.Relationship.Other;

    public Guid[] StudentIds { get; private set; } = [];

    public string CodeHash { get; private set; } = string.Empty;

    /// <summary>Contract InvitationState (stored; <see cref="EffectiveState"/> adds expiry).</summary>
    public string State { get; private set; } = InvitationState.Pending;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RedeemedAt { get; private set; }

    public Guid? RedeemedByUserId { get; private set; }

    /// <summary>Wrong phone numbers given with the right code; the fifth revokes the invitation.</summary>
    public int WrongPhones { get; private set; }

    public Guid? ClaimId { get; private set; }

    /// <summary>Null when claimed from inside an account.</summary>
    public string? ClaimTokenHash { get; private set; }

    public Guid? ClaimInstallId { get; private set; }

    public string? ClaimPlatform { get; private set; }

    public string? ClaimModel { get; private set; }

    public string? ClaimOsVersion { get; private set; }

    public string? ClaimAppVersion { get; private set; }

    public string? ClaimFullName { get; private set; }

    public string? ClaimTermsVersion { get; private set; }

    public DateTimeOffset? ClaimedAt { get; private set; }

    public DateTimeOffset? ClaimCompletedAt { get; private set; }

    public string EffectiveState(DateTimeOffset now) => State is InvitationState.Pending or InvitationState.AwaitingApproval && ExpiresAt <= now ? InvitationState.Expired : State;

    /// <summary>New code (the old one stops working) and a fresh expiry.</summary>
    public void Regenerate(string codeHash, DateTimeOffset at)
    {
        CodeHash = codeHash;
        State = InvitationState.Pending;
        ExpiresAt = at + Lifetime;
        WrongPhones = 0;
        ClaimId = null;
        ClaimTokenHash = null;
    }

    public void Redeem(Guid userId, DateTimeOffset at)
    {
        State = InvitationState.Redeemed;
        RedeemedAt = at;
        RedeemedByUserId = userId;
    }

    public void Revoke() => State = InvitationState.Revoked;

    /// <summary>A phone used the code without OTP (ADR-0021); it waits for approval.</summary>
    public void StartClaim(Guid claimId, string? tokenHash, Guid installId, string platform, string model, string osVersion, string appVersion,
        string? fullName, string? termsVersion, DateTimeOffset at)
    {
        State = InvitationState.AwaitingApproval;
        ClaimId = claimId;
        ClaimTokenHash = tokenHash;
        ClaimInstallId = installId;
        ClaimPlatform = platform;
        ClaimModel = model;
        ClaimOsVersion = osVersion;
        ClaimAppVersion = appVersion;
        ClaimFullName = fullName;
        ClaimTermsVersion = termsVersion;
        ClaimedAt = at;
        ClaimCompletedAt = null;
    }

    public void CompleteClaim(DateTimeOffset at) => ClaimCompletedAt = at;
}
