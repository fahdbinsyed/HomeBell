namespace HomeBell.Modules.Guardians.Contracts;

/// <summary>A guardian's access in one school changed (realtime <c>guardian.access.changed</c> to that user's devices).</summary>
public sealed record GuardianAccessChange(Guid TenantId, Guid GuardianId, Guid UserId, string State, string? ReasonCode);

/// <summary>Implemented by Dismissal (realtime). Called after commit only.</summary>
public interface IGuardianAccessNotifier
{
    Task AccessChangedAsync(GuardianAccessChange change, CancellationToken cancellationToken);
}

/// <summary>Contract LicenseSeat (ADR-0011); also the wire shape of the seat in purchase results.</summary>
public sealed record LicenseSeatInfo(Guid Id, Guid TenantId, Guid OwnerGuardianId, string Source, string State, DateTimeOffset TermEndsAt,
    int ReassignmentsUsed, int ReassignmentsLimit, Guid? AssignedGuardianId, DateTimeOffset CreatedAt);

/// <summary>Seats for other modules: Billing grants a seat for a verified store purchase and voids it on refund.</summary>
public interface ILicenseSeats
{
    /// <summary>The caller's active primary-guardian profile in this school, or null.</summary>
    Task<Guid?> PrimaryGuardianIdAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken);

    /// <summary>End of the school's current term (tenant-local end of day): when a seat bought now ends.</summary>
    Task<DateTimeOffset> TermEndsAtAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>One seat for a verified purchase. Call inside the caller's unit of work.</summary>
    Task<LicenseSeatInfo> GrantPurchasedAsync(Guid tenantId, Guid ownerGuardianId, Guid purchaseRecordId, CancellationToken cancellationToken);

    Task<LicenseSeatInfo?> FindByPurchaseAsync(Guid tenantId, Guid purchaseRecordId, CancellationToken cancellationToken);

    /// <summary>The store refunded or revoked the purchase: void the seat and expire its guardian (audited).</summary>
    Task VoidPurchasedAsync(Guid tenantId, Guid purchaseRecordId, string reason, CancellationToken cancellationToken);
}

/// <summary>Invitation details for the unauthenticated redeem flow (Identity). States are effective (expiry applied).</summary>
public sealed record GuardianInvitationInfo(Guid InvitationId, Guid TenantId, string TenantName, Guid GuardianId, Guid UserId, string State, string Phone,
    string InviterFirstName, IReadOnlyList<string> StudentFirstNames, string Relationship, string ValidityMode, DateTimeOffset? ValidUntil, int? DurationDays,
    DateTimeOffset ExpiresAt, string CodeHash);

public interface IGuardianInvitations
{
    /// <summary>Keyed hash of a normalized invitation code (same key as OTP codes).</summary>
    const string CodeHashPurpose = "invitation-code";

    Task<GuardianInvitationInfo?> FindByCodeHashAsync(string codeHash, CancellationToken cancellationToken);

    Task<GuardianInvitationInfo?> GetAsync(Guid invitationId, CancellationToken cancellationToken);

    /// <summary>Marks the invitation redeemed and activates the delegate (validity starts now). Call inside the caller's unit of work.</summary>
    Task RedeemAsync(Guid invitationId, Guid userId, string? fullName, CancellationToken cancellationToken);

    /// <summary>Upper-case Crockford base32 without separators; null when the shape is wrong.</summary>
    static string? Normalize(string? code)
    {
        if (code is null)
        {
            return null;
        }

        // Arabic and other keyboard digits count as 0–9.
        var ascii = string.Concat(code.Select(c => char.IsDigit(c) && c > '9' ? (char)('0' + (int)char.GetNumericValue(c)) : c));
        var s = ascii.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant()
            .Replace('O', '0').Replace('I', '1').Replace('L', '1');
        return s.Length == 10 && s.All(c => "0123456789ABCDEFGHJKMNPQRSTVWXYZ".Contains(c)) ? s : null;
    }
}

/// <summary>Told by Dismissal when a guardian acknowledges a pickup (one_time access ends then).</summary>
public interface IGuardianAccessEvents
{
    Task PickupAcknowledgedAsync(Guid tenantId, Guid guardianId, CancellationToken cancellationToken);
}
