using HomeBell.BuildingBlocks.Domain;
using HomeBell.BuildingBlocks.Domain.Contract;

namespace HomeBell.Modules.Guardians.Domain;

/// <summary>
/// One-time sign-in code issued by the school (ADR-0021). Secrets are shown once; only keyed hashes are stored.
/// A desk code has two ways in (QR and number); a link code has one. Tenant-owned (RLS).
/// </summary>
public sealed class GuardianSignInCode : Entity, ITenantOwned
{
    public const int MaxWrongTries = 5;

    public static readonly TimeSpan DeskLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(72);

    private GuardianSignInCode()
        : base(Guid.Empty)
    {
    }

    public GuardianSignInCode(Guid id, Guid tenantId, Guid guardianId, string kind, string? qrHash, string? numberHash, string? codeHash,
        Guid? createdBy, string createdByName, DateTimeOffset createdAt)
        : base(id)
    {
        TenantId = tenantId;
        GuardianId = guardianId;
        Kind = kind;
        QrHash = qrHash;
        NumberHash = numberHash;
        CodeHash = codeHash;
        CreatedBy = createdBy;
        CreatedByName = createdByName;
        CreatedAt = createdAt;
        ExpiresAt = createdAt + (kind == SignInCodeKind.Desk ? DeskLifetime : LinkLifetime);
        State = SignInCodeState.Open;
    }

    public Guid TenantId { get; private set; }

    public Guid GuardianId { get; private set; }

    /// <summary>Contract SignInCodeKind.</summary>
    public string Kind { get; private set; } = SignInCodeKind.Desk;

    public string? QrHash { get; private set; }

    /// <summary>Hash of "id:number" (8 digits repeat between codes; the id makes the hash unique).</summary>
    public string? NumberHash { get; private set; }

    public string? CodeHash { get; private set; }

    /// <summary>Contract SignInCodeState (stored; <see cref="EffectiveState"/> adds expiry).</summary>
    public string State { get; private set; } = SignInCodeState.Open;

    /// <summary>Counted before a secret is compared, so parallel guesses cannot pass <see cref="MaxWrongTries"/>.</summary>
    public int Tries { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public string CreatedByName { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    public string? UsedOnModel { get; private set; }

    public string EffectiveState(DateTimeOffset now) => State == SignInCodeState.Open && ExpiresAt <= now ? SignInCodeState.Expired : State;
}
