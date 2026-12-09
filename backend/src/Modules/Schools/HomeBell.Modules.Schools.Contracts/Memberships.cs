namespace HomeBell.Modules.Schools.Contracts;

public sealed record MembershipInfo(Guid MembershipId, Guid TenantId, Guid UserId, string Role, string State);

/// <summary>Staff memberships of a user across tenants (used by Identity for /auth/me and login).</summary>
public interface IMembershipDirectory
{
    Task<IReadOnlyList<MembershipInfo>> ActiveForUserAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Counts the platform shows for a tenant (usage, tenant list).</summary>
public interface ISchoolStats
{
    Task<int> ActiveStaffAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>Active students (students arrive in Phase 2c; 0 until then).</summary>
    Task<int> ActiveStudentsAsync(Guid tenantId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, int>> ActiveStudentsByTenantAsync(CancellationToken cancellationToken);

    /// <summary>Paired (not revoked) display screens.</summary>
    Task<int> ActiveDisplaysAsync(Guid tenantId, CancellationToken cancellationToken);
}

public sealed record StaffInvitationInfo(
    Guid Id, Guid TenantId, string Email, string FullName, string Role, DateTimeOffset ExpiresAt,
    string InvitedByType, Guid? InvitedById, string InvitedByName, DateTimeOffset CreatedAt);

/// <summary>Creates staff invitations (school admins invite staff; the platform invites the first school admin).</summary>
public interface IStaffInvitations
{
    /// <summary>Creates a 7-day, single-use invitation and emails the link. Runs in the caller's unit of work.</summary>
    Task<StaffInvitationInfo> InviteAsync(Guid tenantId, string email, string fullName, string role, CancellationToken cancellationToken);
}

public sealed record StudentRef(Guid Id, string FullName, Guid ClassId, string ClassName, string Status, string DismissalEligibility,
    string FirstName = "", string LastName = "", string? PreferredName = null, string? SectionName = null);

/// <summary>Student names/classes for other modules (guardian views, later pickups).</summary>
public interface IStudentDirectory
{
    Task<IReadOnlyDictionary<Guid, StudentRef>> GetManyAsync(Guid tenantId, IReadOnlyCollection<Guid> studentIds, CancellationToken cancellationToken);
}

public sealed record StaffInvitationPreviewInfo(Guid InvitationId, Guid TenantId, string TenantName, string Email, string FullName, string Role, DateTimeOffset ExpiresAt);

/// <summary>Staff invitation redemption (Identity owns the sign-in; Schools owns the membership).</summary>
public interface IStaffInvitationRedemption
{
    /// <returns>Null when the token is unknown, expired, revoked or already used.</returns>
    Task<StaffInvitationPreviewInfo?> FindUsableAsync(string token, CancellationToken cancellationToken);

    /// <summary>Creates (or reactivates) the membership and marks the invitation redeemed, in the caller's unit of work.</summary>
    Task RedeemAsync(Guid invitationId, Guid userId, CancellationToken cancellationToken);
}

public sealed record DismissalWindowInfo(int IsoDayOfWeek, TimeOnly OpensAt, TimeOnly ClosesAt);

/// <summary>The parts of TenantSettings other modules act on (pickup eligibility, branding in the guardian app).</summary>
public sealed record SchoolSettingsInfo(IReadOnlyList<DismissalWindowInfo> Windows, bool LocationRuleEnabled, string? LogoUrl, string? PrimaryColor)
{
    public string SchoolName { get; init; } = "School";

    public bool SentOutStepEnabled { get; init; }

    public int SentOutReminderMinutes { get; init; } = 5;

    public int SentOutExceptionMinutes { get; init; } = 15;

    public int RequestedStaleMinutes { get; init; } = 10;

    /// <summary>Tenant-local time after which open requests of the day become exceptions.</summary>
    public TimeOnly EndOfDayTime { get; init; } = new(17, 0);

    public double? LocationCenterLat { get; init; }

    public double? LocationCenterLng { get; init; }

    public int LocationRadiusMeters { get; init; } = 300;

    public int LocationMaxAccuracyMeters { get; init; } = 100;

    /// <summary>DisplayNameFormat (first_name_last_initial | first_name | initials).</summary>
    public string DisplayNameFormat { get; init; } = "first_name_last_initial";

    public bool DisplayShowClass { get; init; } = true;

    public bool DisplayShowSection { get; init; }

    public string DisplayTheme { get; init; } = "auto";

    /// <summary>Languages the school turned on (language codes, ADR-0022); never empty.</summary>
    public IReadOnlyList<string> Languages { get; init; } = ["en"];

    /// <summary>The school's default language; one of <see cref="Languages"/>.</summary>
    public string DefaultLanguage { get; init; } = "en";
}

public interface ISchoolSettingsReader
{
    Task<SchoolSettingsInfo> GetAsync(Guid tenantId, CancellationToken cancellationToken);
}

public sealed record ClassLabelInfo(Guid ClassId, string ClassName, int SortOrder, IReadOnlyList<string> SectionNames);

/// <summary>The school's classes and sections in display order (TV board columns).</summary>
public interface ISchoolClassDirectory
{
    Task<IReadOnlyList<ClassLabelInfo>> ListAsync(Guid tenantId, CancellationToken cancellationToken);
}
