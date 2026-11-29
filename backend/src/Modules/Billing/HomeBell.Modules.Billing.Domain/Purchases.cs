using HomeBell.BuildingBlocks.Domain;

namespace HomeBell.Modules.Billing.Domain;

/// <summary>Internal states of a purchase intent (contract PurchaseState covers the result).</summary>
public static class PurchaseIntentState
{
    public const string Open = "open";
    public const string Pending = "pending";
    public const string Verified = "verified";
}

/// <summary>States of a verified store purchase. HomeBell never initiates refunds; voids are observed from the store.</summary>
public static class PurchaseRecordState
{
    public const string Verified = "verified";
    public const string Voided = "voided";
}

/// <summary>One attempt to buy an additional-guardian seat (ADR-0005). Binds the store purchase to this account and intent. Tenant-owned (RLS).</summary>
public sealed class PurchaseIntent : Entity, ITenantOwned
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private PurchaseIntent()
        : base(Guid.Empty)
    {
    }

    public PurchaseIntent(Guid id, Guid tenantId, Guid userId, Guid guardianId, string provider, string productId, DateTimeOffset createdAt)
        : base(id)
    {
        TenantId = tenantId;
        UserId = userId;
        GuardianId = guardianId;
        Provider = provider;
        ProductId = productId;
        State = PurchaseIntentState.Open;
        CreatedAt = createdAt;
        ExpiresAt = createdAt + Lifetime;
    }

    public Guid TenantId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>The primary guardian profile that will own the seat.</summary>
    public Guid GuardianId { get; private set; }

    /// <summary>Contract BillingProvider.</summary>
    public string Provider { get; private set; } = string.Empty;

    public string ProductId { get; private set; } = string.Empty;

    public string State { get; private set; } = PurchaseIntentState.Open;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public Guid? PurchaseRecordId { get; private set; }

    public void MarkPending() => State = PurchaseIntentState.Pending;

    public void MarkVerified(Guid purchaseRecordId)
    {
        State = PurchaseIntentState.Verified;
        PurchaseRecordId = purchaseRecordId;
    }
}

/// <summary>A store purchase verified server-side. <see cref="StoreKey"/> is unique per provider, so one store purchase grants one seat. Tenant-owned (RLS).</summary>
public sealed class PurchaseRecord : Entity, ITenantOwned
{
    private PurchaseRecord()
        : base(Guid.Empty)
    {
    }

    public PurchaseRecord(Guid id, Guid tenantId, Guid intentId, string provider, string productId, string storeKey, string? orderId, string rawProviderStatus, DateTimeOffset verifiedAt)
        : base(id)
    {
        TenantId = tenantId;
        IntentId = intentId;
        Provider = provider;
        ProductId = productId;
        StoreKey = storeKey;
        OrderId = orderId;
        RawProviderStatus = rawProviderStatus;
        State = PurchaseRecordState.Verified;
        VerifiedAt = verifiedAt;
    }

    public Guid TenantId { get; private set; }

    public Guid IntentId { get; private set; }

    public string Provider { get; private set; } = string.Empty;

    public string ProductId { get; private set; } = string.Empty;

    /// <summary>Google Play: SHA-256 of the purchase token. Apple: the transaction id.</summary>
    public string StoreKey { get; private set; } = string.Empty;

    /// <summary>Google Play order id or Apple transaction id (support lookups).</summary>
    public string? OrderId { get; private set; }

    public string State { get; private set; } = PurchaseRecordState.Verified;

    public string RawProviderStatus { get; private set; } = string.Empty;

    public DateTimeOffset VerifiedAt { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    public string? VoidReason { get; private set; }

    public bool Void(string reason, DateTimeOffset at)
    {
        if (State == PurchaseRecordState.Voided)
        {
            return false;
        }

        State = PurchaseRecordState.Voided;
        VoidReason = reason;
        VoidedAt = at;
        return true;
    }
}
