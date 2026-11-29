using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.Modules.Dismissal.Domain;
using HomeBell.Modules.Platform.Contracts;
using HomeBell.Modules.Schools.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HomeBell.Modules.Dismissal.Infrastructure;

public sealed record ActorRefDto(string Type, Guid? Id, string DisplayName);

public sealed record QueueStudentDto(Guid Id, string FirstName, string LastName, string? PreferredName, Guid ClassId, string ClassName, string? SectionName);

public sealed record QueueGuardianDto(Guid Id, string FullName, string Kind, string Relationship);

public record QueueItemDto(
    Guid Id, DateOnly QueueDate, long Seq, int? Position, string State, QueueStudentDto Student, QueueGuardianDto Guardian,
    DateTimeOffset RequestedAt, DateTimeOffset? SentOutAt, ActorRefDto? SentOutBy, DateTimeOffset? AcknowledgedAt, DateTimeOffset? ClosedAt,
    DateTimeOffset? ExceptionAt, string? Resolution, bool Stale, DateTimeOffset? ReminderSentAt, string? Note, string VerificationMethod);

public sealed record PickupStatusChangeDto(string? FromState, string ToState, string ActorType, ActorRefDto? Actor, string? Reason, DateTimeOffset At);

public sealed record AcknowledgmentDto(Guid GuardianId, string GuardianName, DateTimeOffset At, bool ViaSentOut);

public sealed record PickupRequestDetailDto : QueueItemDto
{
    public PickupRequestDetailDto(QueueItemDto item, IReadOnlyList<PickupStatusChangeDto> history, AcknowledgmentDto? acknowledgment)
        : base(item)
    {
        History = history;
        Acknowledgment = acknowledgment;
    }

    public IReadOnlyList<PickupStatusChangeDto> History { get; init; }

    public AcknowledgmentDto? Acknowledgment { get; init; }
}

public sealed record QueueSnapshotDto(Guid TenantId, DateOnly QueueDate, long Seq, IReadOnlyList<QueueItemDto> Items, bool SentOutStepEnabled, int FollowUpAfterMinutes, DateTimeOffset GeneratedAt);

public sealed record RequestedByDto(Guid GuardianId, string FullName, bool IsMe);

public sealed record GuardianPickupRequestDto(
    Guid Id, Guid TenantId, string TenantName, Guid StudentId, string StudentFirstName, string State, DateTimeOffset RequestedAt, RequestedByDto RequestedBy,
    DateTimeOffset? SentOutAt, DateTimeOffset? AcknowledgedAt, DateTimeOffset? ClosedAt, int? Position, bool CanAcknowledge, bool CanCancel, string StatusMessage);

public sealed record DisplayItemDto(Guid Id, string DisplayName, string? ClassLabel, string State, DateTimeOffset RequestedAt, long Seq);

public sealed record DisplayDto(Guid Id, string Name, string? Zone, string State, bool Online, DateTimeOffset PairedAt, ActorRefDto PairedBy, DateTimeOffset? LastHeartbeatAt, string? AppVersion);

/// <summary>Maps pickups to the contract shapes (same rules as packages/mocks/src/mappers.ts).</summary>
internal sealed class PickupViews(DismissalDbContext db, ISchoolSettingsReader settings, ITenantDirectory tenants, IClock clock)
{
    private readonly Dictionary<Guid, SchoolSettingsInfo> _settings = [];
    private readonly Dictionary<Guid, string> _tenantNames = [];

    public async Task<SchoolSettingsInfo> SettingsAsync(Guid tenantId, CancellationToken ct)
    {
        if (!_settings.TryGetValue(tenantId, out var s))
        {
            s = await settings.GetAsync(tenantId, ct);
            _settings[tenantId] = s;
        }

        return s;
    }

    /// <summary>Forget cached settings (the worker runs long; the school may change timeouts).</summary>
    public void Reset()
    {
        _settings.Clear();
        _tenantNames.Clear();
    }

    public async Task<string> TenantNameAsync(Guid tenantId, CancellationToken ct)
    {
        if (!_tenantNames.TryGetValue(tenantId, out var n))
        {
            n = (await tenants.FindAsync(tenantId, ct))?.Name ?? string.Empty;
            _tenantNames[tenantId] = n;
        }

        return n;
    }

    /// <summary>1-based position of each open request of the day, oldest first.</summary>
    public async Task<Dictionary<Guid, int>> PositionsAsync(Guid tenantId, DateOnly queueDate, CancellationToken ct)
    {
        var open = await db.Pickups.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.QueueDate == queueDate && PickupRequest.OpenStates.Contains(p.State))
            .OrderBy(p => p.RequestedAt).ThenBy(p => p.Id)
            .Select(p => p.Id)
            .ToListAsync(ct);
        return open.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i + 1);
    }

    public QueueItemDto QueueItem(PickupRequest p, SchoolSettingsInfo s, IReadOnlyDictionary<Guid, int>? positions)
    {
        var now = clock.UtcNow;
        return new QueueItemDto(
            p.Id, p.QueueDate, p.Seq, positions is not null && positions.TryGetValue(p.Id, out var pos) ? pos : null, p.State,
            new QueueStudentDto(p.StudentId, p.StudentFirstName, p.StudentLastName, p.StudentPreferredName, p.ClassId, p.ClassName, p.SectionName),
            new QueueGuardianDto(p.GuardianId, p.GuardianName, p.GuardianKind, p.Relationship),
            p.RequestedAt, p.SentOutAt,
            p.SentOutAt is null ? null : new ActorRefDto(p.SentOutByType ?? AuditActorType.User, p.SentOutById, p.SentOutByName ?? "Staff"),
            p.AcknowledgedAt, p.ClosedAt, p.ExceptionAt, p.Resolution,
            p.State == PickupRequestState.Requested && p.RequestedAt < now.AddMinutes(-s.RequestedStaleMinutes),
            p.ReminderSentAt, p.Note, p.VerificationMethod);
    }

    public async Task<PickupRequestDetailDto> DetailAsync(PickupRequest p, CancellationToken ct)
    {
        var s = await SettingsAsync(p.TenantId, ct);
        var positions = await PositionsAsync(p.TenantId, p.QueueDate, ct);
        var history = await db.History.AsNoTracking().Where(h => h.PickupRequestId == p.Id).OrderBy(h => h.At).ThenBy(h => h.Id).ToListAsync(ct);
        return new PickupRequestDetailDto(
            QueueItem(p, s, positions),
            history.Select(h => new PickupStatusChangeDto(h.FromState, h.ToState, h.ActorType,
                h.ActorRefType is null ? null : new ActorRefDto(h.ActorRefType, h.ActorId, h.ActorName ?? "System"), h.Reason, h.At)).ToList(),
            p.AcknowledgedAt is { } at && p.AcknowledgedByGuardianId is { } gid
                ? new AcknowledgmentDto(gid, p.AcknowledgedByName ?? string.Empty, at, p.ViaSentOut ?? false)
                : null);
    }

    public static string StatusMessage(string state, string name) => state switch
    {
        PickupRequestState.Requested => $"Pickup requested. The school has been told. Confirm here once {name} is with you.",
        PickupRequestState.SentOut => $"{name} has been sent out. Tap \"Confirm picked up\" once you have them.",
        PickupRequestState.Acknowledged => $"You confirmed {name} was picked up.",
        PickupRequestState.Cancelled => "This request was cancelled.",
        PickupRequestState.Exception => "Not confirmed yet — the school will follow up. Confirm if you already have your child.",
        _ => "The school closed this request.",
    };

    public GuardianPickupRequestDto GuardianView(PickupRequest p, string tenantName, Guid viewerUserId, IReadOnlyDictionary<Guid, int>? positions)
    {
        var name = p.FirstName;
        return new GuardianPickupRequestDto(
            p.Id, p.TenantId, tenantName, p.StudentId, name, p.State, p.RequestedAt,
            new RequestedByDto(p.GuardianId, p.GuardianName, p.GuardianUserId == viewerUserId),
            p.SentOutAt, p.AcknowledgedAt, p.ClosedAt,
            positions is not null && positions.TryGetValue(p.Id, out var pos) ? pos : null,
            p.IsOpen,
            p.State == PickupRequestState.Requested && p.GuardianUserId == viewerUserId,
            StatusMessage(p.State, name));
    }

    public static string? ClassLabel(SchoolSettingsInfo s, string? className, string? sectionName)
    {
        if (!s.DisplayShowClass || string.IsNullOrEmpty(className))
        {
            return null;
        }

        return s.DisplayShowSection && !string.IsNullOrEmpty(sectionName) ? $"{className} {sectionName}" : className;
    }

    /// <summary>Privacy-reduced board item: no guardian, phone or note (04-realtime §2).</summary>
    public static DisplayItemDto DisplayItem(PickupRequest p, SchoolSettingsInfo s)
    {
        var first = p.FirstName;
        var last = p.StudentLastName.Length > 0 ? p.StudentLastName[..1] : string.Empty;
        var displayName = s.DisplayNameFormat switch
        {
            DisplayNameFormat.Initials => $"{(first.Length > 0 ? first[..1] : string.Empty)}.{last}.",
            DisplayNameFormat.FirstName => first,
            _ => last.Length > 0 ? $"{first} {last}." : first,
        };
        return new DisplayItemDto(p.Id, displayName, ClassLabel(s, p.ClassName, p.SectionName),
            p.State == PickupRequestState.SentOut ? PickupRequestState.SentOut : PickupRequestState.Requested, p.RequestedAt, p.Seq);
    }

    public static IReadOnlyList<string> ClassLabels(SchoolSettingsInfo s, IReadOnlyList<ClassLabelInfo> classes)
    {
        if (!s.DisplayShowClass)
        {
            return [];
        }

        return classes.SelectMany(c => s.DisplayShowSection && c.SectionNames.Count > 0
            ? c.SectionNames.Select(x => ClassLabel(s, c.ClassName, x)!)
            : [c.ClassName]).ToList();
    }

    public DisplayDto Display(Display d) => new(
        d.Id, d.Name, d.Zone, d.State, d.IsOnline(clock.UtcNow), d.PairedAt,
        new ActorRefDto(d.PairedByType, d.PairedById, d.PairedByName), d.LastHeartbeatAt, d.AppVersion);
}
