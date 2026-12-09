namespace HomeBell.Modules.Identity.Contracts;

/// <summary>Sends an OTP code. SMS in production; development sends to the local Mailpit inbox (never logs the code).</summary>
public interface IOtpSender
{
    Task SendAsync(string phoneE164, string code, string purpose, CancellationToken cancellationToken);
}

/// <summary>Sends transactional email (password reset, staff invitations).</summary>
public interface IEmailSender
{
    Task SendAsync(string to, string subject, string textBody, CancellationToken cancellationToken);
}

/// <summary>Account operations other modules need (school import creates guardian accounts by phone — ADR-0007).</summary>
public interface IUserAccounts
{
    /// <summary>Finds the account for this phone or creates one; returns its id.</summary>
    Task<Guid> EnsureByPhoneAsync(string phoneE164, string fullName, CancellationToken cancellationToken);

    /// <summary>True when nobody has ever used this account: no phone registered, no staff or platform access.</summary>
    Task<bool> IsUnusedAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Finds the account for this email or creates one (no password yet); returns its id.</summary>
    Task<Guid> EnsureByEmailAsync(string email, string fullName, CancellationToken cancellationToken);
}

/// <summary>Keyed hash (HMAC-SHA256) for short secrets such as invitation codes; the key never leaves Identity.</summary>
public interface IKeyedHasher
{
    string Hash(string purpose, string value);
}

public sealed record IssuedTokens(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, Guid SessionId, string Scope);

/// <summary>Sessions other modules start or end (platform support sessions).</summary>
public interface ISessionIssuer
{
    /// <summary>Read-only support session for one tenant, ending after <paramref name="minutes"/>.</summary>
    Task<IssuedTokens> IssueSupportSessionAsync(Guid platformUserId, Guid tenantId, int minutes, CancellationToken cancellationToken);

    Task RevokeSessionAsync(Guid sessionId, CancellationToken cancellationToken);
}

public interface IOtpUsage
{
    /// <summary>OTP sends today (UTC day), whole deployment.</summary>
    Task<int> SentTodayAsync(CancellationToken cancellationToken);

    /// <summary>
    /// OTP sends today (UTC day) to the phones of these users (one school's guardians). A guardian in two
    /// schools counts in both; sends to unknown numbers count in no school.
    /// </summary>
    Task<int> SentTodayAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>Times of OTP sends to these users' phones in [from, to), for per-day school reports.</summary>
    Task<IReadOnlyList<DateTimeOffset>> SendTimesAsync(IReadOnlyCollection<Guid> userIds, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
}

public sealed record UserInfo(Guid Id, string FullName, string? Email, bool MfaEnabled, DateTimeOffset? LastLoginAt);

public sealed record ActiveDeviceInfo(Guid DeviceId, string Platform, string Model, string State, DateTimeOffset ActivatedAt, DateTimeOffset? LastSeenAt);

public interface IUserDirectory
{
    Task<IReadOnlyDictionary<Guid, UserInfo>> GetManyAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, ActiveDeviceInfo>> ActiveDevicesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}

public sealed record DeviceSummaryInfo(Guid DeviceId, string Platform, string Model, string State, DateTimeOffset ActivatedAt, DateTimeOffset? LastSeenAt);

public sealed record DeviceTransferInfo(Guid Id, Guid UserId, DeviceSummaryInfo? FromDevice, DeviceSummaryInfo ToDevice, DateTimeOffset At, bool ViaOverride, bool Suspicious);

public sealed record CooldownOverrideInfo(Guid Id, Guid UserId, string ReasonCode, string Note, string GrantedByType, Guid? GrantedById, string GrantedByName,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? UsedAt, int? RemainingSchoolOverridesThisTerm);

public sealed record DeviceCooldownInfo(DateTimeOffset? LastTransferAt, DateTimeOffset? NextTransferAllowedAt, int SuspiciousTransfersLast30Days);

/// <summary>Device transfers and cooldown overrides (Phase 6, ADR-0009), for the school and platform views.</summary>
public interface IDeviceTransfers
{
    /// <summary>Transfers of these users, newest first, within the optional time window.</summary>
    Task<IReadOnlyList<DeviceTransferInfo>> ForUsersAsync(IReadOnlyCollection<Guid>? userIds, DateTimeOffset? from, DateTimeOffset? to, bool suspiciousOnly, CancellationToken cancellationToken);

    /// <summary>Transfers of these users since <paramref name="from"/>: all, and those made with an override (suspicious).</summary>
    Task<(int Total, int Suspicious)> CountAsync(IReadOnlyCollection<Guid> userIds, DateTimeOffset from, CancellationToken cancellationToken);

    /// <summary>One page of <see cref="ForUsersAsync"/>, paged in the database (<paramref name="take"/> rows from <paramref name="skip"/>).</summary>
    Task<IReadOnlyList<DeviceTransferInfo>> PageAsync(IReadOnlyCollection<Guid>? userIds, DateTimeOffset? from, DateTimeOffset? to, bool suspiciousOnly, int skip, int take, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, DeviceCooldownInfo>> CooldownsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <param name="schoolTenantId">Granting school; null for platform support (no per-term limit).</param>
    Task<IReadOnlyList<CooldownOverrideInfo>> OverridesAsync(Guid userId, Guid? schoolTenantId, DateOnly? termStart, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a single-use override valid 24 h, granted by the current actor. A school is limited to
    /// <see cref="SchoolOverridesPerTerm"/> per guardian per term (COOLDOWN_OVERRIDE_LIMIT_REACHED).
    /// </summary>
    Task<CooldownOverrideInfo> CreateOverrideAsync(Guid userId, Guid? schoolTenantId, DateOnly? termStart, string reasonCode, string note, CancellationToken cancellationToken);

    /// <summary>Overrides this school may still grant to the user this term.</summary>
    Task<int> RemainingSchoolOverridesAsync(Guid userId, Guid schoolTenantId, DateOnly? termStart, CancellationToken cancellationToken);

    const int SchoolOverridesPerTerm = 2;
}

/// <summary>Told about sessions that were revoked, after commit (Dismissal sends <c>session.revoked</c> to their devices).</summary>
public interface ISessionRevocationNotifier
{
    Task SessionsRevokedAsync(IReadOnlyList<Guid> sessionIds, string reason, CancellationToken cancellationToken);
}
