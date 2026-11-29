using HomeBell.BuildingBlocks.Domain;
using HomeBell.BuildingBlocks.Domain.Contract;

namespace HomeBell.Modules.Dismissal.Domain;

/// <summary>
/// One guardian pickup request for one student on one tenant-local day (06-state-machines §1).
/// Student and guardian details are copied at request time so the live queue reads one table.
/// </summary>
public sealed class PickupRequest : AggregateRoot, ITenantOwned
{
    public static readonly string[] OpenStates = [PickupRequestState.Requested, PickupRequestState.SentOut, PickupRequestState.Exception];

    private PickupRequest()
        : base(Guid.Empty)
    {
    }

    public PickupRequest(Guid id, Guid tenantId, DateOnly queueDate, StudentSnapshot student, GuardianSnapshot guardian, string? note, DateTimeOffset now)
        : base(id)
    {
        TenantId = tenantId;
        QueueDate = queueDate;
        StudentId = student.Id;
        StudentFirstName = student.FirstName;
        StudentLastName = student.LastName;
        StudentPreferredName = student.PreferredName;
        ClassId = student.ClassId;
        ClassName = student.ClassName;
        SectionName = student.SectionName;
        GuardianId = guardian.Id;
        GuardianUserId = guardian.UserId;
        GuardianName = guardian.FullName;
        GuardianKind = guardian.Kind;
        Relationship = guardian.Relationship;
        State = PickupRequestState.Requested;
        RequestedAt = now;
        Note = note;
    }

    public Guid TenantId { get; private set; }

    public DateOnly QueueDate { get; private set; }

    public long Seq { get; set; }

    public string State { get; private set; } = PickupRequestState.Requested;

    public Guid StudentId { get; private set; }

    public string StudentFirstName { get; private set; } = string.Empty;

    public string StudentLastName { get; private set; } = string.Empty;

    public string? StudentPreferredName { get; private set; }

    public Guid ClassId { get; private set; }

    public string ClassName { get; private set; } = string.Empty;

    public string? SectionName { get; private set; }

    public Guid GuardianId { get; private set; }

    public Guid GuardianUserId { get; private set; }

    public string GuardianName { get; private set; } = string.Empty;

    public string GuardianKind { get; private set; } = string.Empty;

    public string Relationship { get; private set; } = string.Empty;

    public DateTimeOffset RequestedAt { get; private set; }

    /// <summary>Future hook (QR verification): contract VerificationMethod; always "none" in the MVP.</summary>
    public string VerificationMethod { get; private set; } = BuildingBlocks.Domain.Contract.VerificationMethod.None;

    /// <summary>Future hook (multi-campus): null while a tenant has one campus.</summary>
    public Guid? CampusId { get; private set; }

    public DateTimeOffset? SentOutAt { get; private set; }

    public string? SentOutByType { get; private set; }

    public Guid? SentOutById { get; private set; }

    public string? SentOutByName { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }

    public Guid? AcknowledgedByGuardianId { get; private set; }

    public string? AcknowledgedByName { get; private set; }

    public bool? ViaSentOut { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public DateTimeOffset? ExceptionAt { get; private set; }

    public string? Resolution { get; private set; }

    public DateTimeOffset? ReminderSentAt { get; private set; }

    public string? Note { get; private set; }

    public bool IsOpen => OpenStates.Contains(State);

    public bool IsDisplayed => State is PickupRequestState.Requested or PickupRequestState.SentOut;

    public string FirstName => StudentPreferredName ?? StudentFirstName;

    /// <summary>Applies a state change; the transition engine records history, seq, events and audit.</summary>
    public string MoveTo(string to, DateTimeOffset now)
    {
        var from = State;
        State = to;
        if (to is PickupRequestState.Acknowledged or PickupRequestState.Cancelled or PickupRequestState.Resolved)
        {
            ClosedAt = now;
        }

        if (to == PickupRequestState.Exception)
        {
            ExceptionAt = now;
        }

        return from;
    }

    public void MarkSentOut(DateTimeOffset now, string actorType, Guid? actorId, string actorName)
    {
        SentOutAt = now;
        SentOutByType = actorType;
        SentOutById = actorId;
        SentOutByName = actorName;
    }

    public void MarkAcknowledged(DateTimeOffset now, Guid guardianId, string guardianName)
    {
        ViaSentOut = State == PickupRequestState.SentOut || SentOutAt is not null;
        AcknowledgedAt = now;
        AcknowledgedByGuardianId = guardianId;
        AcknowledgedByName = guardianName;
    }

    public void SetResolution(string resolution) => Resolution = resolution;

    public void MarkReminderSent(DateTimeOffset now) => ReminderSentAt = now;
}

public sealed record StudentSnapshot(Guid Id, string FirstName, string LastName, string? PreferredName, Guid ClassId, string ClassName, string? SectionName);

public sealed record GuardianSnapshot(Guid Id, Guid UserId, string FullName, string Kind, string Relationship);

/// <summary>History row of a pickup request (contract <c>PickupStatusChange</c>).</summary>
public sealed class PickupStatusChange : Entity, ITenantOwned
{
    private PickupStatusChange()
        : base(Guid.Empty)
    {
    }

    public PickupStatusChange(Guid id, Guid tenantId, Guid pickupRequestId, string? fromState, string toState, string actorType, string? actorRefType, Guid? actorId, string? actorName, string? reason, DateTimeOffset at)
        : base(id)
    {
        TenantId = tenantId;
        PickupRequestId = pickupRequestId;
        FromState = fromState;
        ToState = toState;
        ActorType = actorType;
        ActorRefType = actorRefType;
        ActorId = actorId;
        ActorName = actorName;
        Reason = reason;
        At = at;
    }

    public Guid TenantId { get; private set; }

    public Guid PickupRequestId { get; private set; }

    public string? FromState { get; private set; }

    public string ToState { get; private set; } = string.Empty;

    /// <summary>PickupActorType (guardian | staff | system).</summary>
    public string ActorType { get; private set; } = string.Empty;

    /// <summary>AuditActorType of the ActorRef (user | system | display | support); null when there is no actor.</summary>
    public string? ActorRefType { get; private set; }

    public Guid? ActorId { get; private set; }

    public string? ActorName { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset At { get; private set; }
}

/// <summary>Durable queue event (catch-up source). Payloads are the JSON sent over realtime at that seq.</summary>
public sealed class QueueEvent : Entity, ITenantOwned
{
    private QueueEvent()
        : base(Guid.Empty)
    {
    }

    public QueueEvent(Guid id, Guid tenantId, DateOnly queueDate, long seq, string type, Guid? pickupRequestId, string itemJson, string? displayItemJson, DateTimeOffset occurredAt)
        : base(id)
    {
        TenantId = tenantId;
        QueueDate = queueDate;
        Seq = seq;
        Type = type;
        PickupRequestId = pickupRequestId;
        ItemJson = itemJson;
        DisplayItemJson = displayItemJson;
        OccurredAt = occurredAt;
    }

    public Guid TenantId { get; private set; }

    public DateOnly QueueDate { get; private set; }

    public long Seq { get; private set; }

    public string Type { get; private set; } = string.Empty;

    public Guid? PickupRequestId { get; private set; }

    /// <summary>Staff QueueItem at this seq.</summary>
    public string ItemJson { get; private set; } = "{}";

    /// <summary>Privacy-reduced DisplayItem while the request is on the board; null means it left the board.</summary>
    public string? DisplayItemJson { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}

/// <summary>Row-locked counter per (tenant, queue day) (04-realtime §3).</summary>
public sealed class QueueSequence : ITenantOwned
{
    public Guid TenantId { get; set; }

    public DateOnly QueueDate { get; set; }

    public long LastSeq { get; set; }
}

/// <summary>A paired TV display. The token is stored only as a SHA-256 hash (ADR-0013).</summary>
public sealed class Display : AggregateRoot, ITenantOwned
{
    private Display()
        : base(Guid.Empty)
    {
    }

    public Display(Guid id, Guid tenantId, string name, string? zone, string tokenHash, string pairedByType, Guid? pairedById, string pairedByName, string? appVersion, DateTimeOffset now)
        : base(id)
    {
        TenantId = tenantId;
        Name = name;
        Zone = zone;
        TokenHash = tokenHash;
        State = DisplayState.Active;
        PairedAt = now;
        PairedByType = pairedByType;
        PairedById = pairedById;
        PairedByName = pairedByName;
        AppVersion = appVersion;
        LastHeartbeatAt = now;
    }

    public Guid TenantId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Zone { get; private set; }

    /// <summary>Future hook (multi-campus): null while a tenant has one campus.</summary>
    public Guid? CampusId { get; private set; }

    public string State { get; private set; } = DisplayState.Active;

    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset PairedAt { get; private set; }

    public string PairedByType { get; private set; } = AuditActorType.User;

    public Guid? PairedById { get; private set; }

    public string PairedByName { get; private set; } = string.Empty;

    public DateTimeOffset? LastHeartbeatAt { get; private set; }

    public string? AppVersion { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsOnline(DateTimeOffset now) => State == DisplayState.Active && LastHeartbeatAt is { } h && h > now.AddMinutes(-2);

    public void Rename(string name) => Name = name;

    public void SetZone(string? zone) => Zone = zone;

    public void Heartbeat(DateTimeOffset now, string? appVersion)
    {
        LastHeartbeatAt = now;
        if (!string.IsNullOrWhiteSpace(appVersion))
        {
            AppVersion = appVersion;
        }
    }

    public void Revoke(DateTimeOffset now)
    {
        State = DisplayState.Revoked;
        RevokedAt = now;
    }
}

/// <summary>
/// A TV asking to be paired. It belongs to no tenant until a school admin claims the code. The poll secret is
/// hashed; the display token waits here only until the TV's next poll (at most 10 minutes) (ADR-0013).
/// </summary>
public sealed class PairingSession : Entity
{
    private PairingSession()
        : base(Guid.Empty)
    {
    }

    public PairingSession(Guid id, string code, string pollSecretHash, string? appVersion, DateTimeOffset expiresAt, DateTimeOffset now)
        : base(id)
    {
        Code = code;
        PollSecretHash = pollSecretHash;
        AppVersion = appVersion;
        ExpiresAt = expiresAt;
        CreatedAt = now;
        Status = PairingSessionStatus.Pending;
    }

    public string Code { get; private set; } = string.Empty;

    public string PollSecretHash { get; private set; } = string.Empty;

    public string? AppVersion { get; private set; }

    public string Status { get; private set; } = PairingSessionStatus.Pending;

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? TenantId { get; private set; }

    public Guid? DisplayId { get; private set; }

    /// <summary>Display token waiting for the TV's next poll; cleared once handed over.</summary>
    public string? PendingToken { get; private set; }

    public void Pair(Guid tenantId, Guid displayId, string token)
    {
        Status = PairingSessionStatus.Paired;
        TenantId = tenantId;
        DisplayId = displayId;
        PendingToken = token;
    }

    public void Expire() => Status = PairingSessionStatus.Expired;

    public string? TakeToken()
    {
        var t = PendingToken;
        PendingToken = null;
        return t;
    }
}
