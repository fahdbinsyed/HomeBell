namespace HomeBell.Modules.Dismissal.Contracts;

/// <summary>What an audio announcement says: the queue event already carries the display name and class label.</summary>
public sealed record Announcement(Guid TenantId, Guid PickupRequestId, string StudentDisplayName, string ClassLabel, string? Zone, string Locale);

/// <summary>
/// Future hook (audio announcements, feature key <c>audio.announcements</c>, default off): reserved, not called in the MVP.
/// A later implementation speaks on the display app (cloud TTS or on-device) with per-tenant voice settings.
/// </summary>
public interface IAnnouncementSink
{
    Task AnnounceAsync(Announcement announcement, CancellationToken cancellationToken);
}

public sealed record PickupCounts(int Total, int Requested, int SentOut, int Acknowledged, int Cancelled, int Exception, int Resolved, int Unresolved, double? MedianMinutesToAcknowledge);

/// <summary>Today's pickup counts for the school dashboard.</summary>
public interface IPickupStats
{
    Task<PickupCounts> CountsAsync(Guid tenantId, DateOnly queueDate, CancellationToken cancellationToken);

    /// <summary>Platform usage: pickups by school-local queue day (today, last 7 and 30 days including today).</summary>
    Task<PickupUsage> UsageAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Platform "last activity": when each school last had a pickup request. Schools with none are absent.
    /// Staff sign-ins do not count: a staff account can belong to several schools.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> LastRequestByTenantAsync(CancellationToken cancellationToken);

    /// <summary>The same, for one school; null when it has had no pickup request.</summary>
    Task<DateTimeOffset?> LastRequestAsync(Guid tenantId, CancellationToken cancellationToken);
}

public sealed record PickupUsage(int Today, int Last7Days, int Last30Days, int UnresolvedLast30Days);

public sealed record DisplayCounts(int Online, int Total);

/// <summary>Paired TV displays (dashboard, displays.max usage).</summary>
public interface IDisplayStats
{
    Task<DisplayCounts> CountsAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>The guardian's open pickup request per child (for GET /v1/me/children).</summary>
public interface IGuardianActivePickups
{
    /// <returns>Keyed by (tenantId, studentId); values are contract <c>GuardianPickupRequest</c> objects.</returns>
    Task<IReadOnlyDictionary<(Guid TenantId, Guid StudentId), object>> ActiveForUserAsync(
        Guid userId, IReadOnlyCollection<(Guid TenantId, Guid StudentId, DateOnly QueueDate)> children, CancellationToken cancellationToken);

    /// <summary>
    /// When each guardian (a per-school guardian row) last asked for a pickup at this school, for "last active".
    /// Computed when read so nothing is written to the guardian row during dismissal. Guardians with no requests are left out.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> LastRequestByGuardianAsync(Guid tenantId, IReadOnlyCollection<Guid> guardianIds, CancellationToken cancellationToken);
}
