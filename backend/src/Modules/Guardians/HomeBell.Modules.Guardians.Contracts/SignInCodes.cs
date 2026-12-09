namespace HomeBell.Modules.Guardians.Contracts;

/// <summary>An open school code that a proof belongs to, for a guardian who may use it now.</summary>
public sealed record SignInCodeMatch(Guid CodeId, Guid TenantId, string TenantName, Guid GuardianId, Guid UserId, DateTimeOffset ExpiresAt);

/// <summary>School sign-in codes (ADR-0021) for Identity's sign-in flow.</summary>
public interface IGuardianSignInCodes
{
    /// <summary>
    /// The code this proof belongs to, or null for everything that is wrong (the caller gives one answer). Wrong tries
    /// are counted, so call it outside a unit of work that may roll back.
    /// </summary>
    /// <param name="proof">Contract SignInCodeProof.</param>
    /// <param name="secret">What was scanned or typed.</param>
    /// <param name="phone">Number typed by the guardian; always needed for <c>number</c>.</param>
    /// <param name="checkPhone">Also compare the phone of a link code (redeeming, not previewing).</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    Task<SignInCodeMatch?> FindAsync(string proof, string secret, string? phone, bool checkPhone, CancellationToken cancellationToken);

    /// <summary>
    /// Uses the code and activates only its own profile. Call inside the sign-in unit of work; false when another request
    /// was first. The profile is returned when it was activated now.
    /// </summary>
    Task<(bool Used, GuardianProfileInfo? Activated)> UseAsync(SignInCodeMatch match, string model, CancellationToken cancellationToken);
}

/// <summary>The phone that claims an invitation.</summary>
public sealed record ClaimPhone(Guid InstallId, string Platform, string Model, string OsVersion, string AppVersion);

public sealed record InvitationClaimInfo(Guid InvitationId, Guid ClaimId, Guid TenantId, Guid GuardianId, bool Approved, DateTimeOffset ExpiresAt,
    ClaimPhone Phone, string? FullName, string? TermsVersion);

/// <summary>Invitations without OTP (ADR-0021), for Identity. Token hashes come from the caller.</summary>
public interface IInvitationClaims
{
    /// <summary>Claims from outside: the code and the invited number, and only for an account nobody uses yet. Returns when the claim ends.</summary>
    Task<DateTimeOffset> ClaimAsync(Guid invitationId, string codeHash, string phone, ClaimPhone device, string tokenHash, string? fullName, string? termsVersion,
        CancellationToken cancellationToken);

    /// <summary>Claims from inside the invited account. Returns when the claim ends.</summary>
    Task<DateTimeOffset> ClaimFromAccountAsync(string codeHash, Guid userId, ClaimPhone device, CancellationToken cancellationToken);

    /// <summary>The claim of this token on this install (INVITATION_REVOKED / INVITATION_EXPIRED otherwise).</summary>
    Task<InvitationClaimInfo> GetAsync(string tokenHash, Guid installId, CancellationToken cancellationToken);

    /// <summary>Ends an approved claim; call inside the sign-in unit of work.</summary>
    Task<GuardianProfileInfo> CompleteAsync(InvitationClaimInfo claim, CancellationToken cancellationToken);
}
