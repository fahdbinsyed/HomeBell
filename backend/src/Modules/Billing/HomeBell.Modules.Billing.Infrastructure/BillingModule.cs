using System.Text;
using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Http;
using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Billing.Domain;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HomeBell.Modules.Billing.Infrastructure;

/// <summary>Composition entry point of the Billing module: store purchases of additional-guardian seats and store refund notifications (ADR-0005).</summary>
public sealed class BillingModule : IModule
{
    public string Name => "Billing";

    public string Schema => BillingDbContext.SchemaName;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection("Billing").Get<BillingOptions>() ?? new BillingOptions();
        services.AddSingleton(options);
        services.AddModuleDbContext<BillingDbContext>(Schema, (o, d) => new BillingDbContext(o, d));
        services.AddSingleton<AppleJws>();
        // The store simulator exists only in Development and Testing; elsewhere the real stores verify (and fail closed until configured).
        services.AddSingleton<IReadOnlyDictionary<string, IBillingProvider>>(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            IBillingProvider[] providers = env.IsDevelopment() || env.IsEnvironment("Testing")
                ? [new FakeBillingProvider(BillingProvider.GooglePlay), new FakeBillingProvider(BillingProvider.AppleAppStore)]
                : [new GooglePlayBillingProvider(), new AppStoreBillingProvider(options, sp.GetRequiredService<AppleJws>())];
            return providers.ToDictionary(p => p.Provider);
        });
        services.AddSingleton<IStoreNotificationVerifier>(sp => sp.GetRequiredService<IHostEnvironment>().IsEnvironment("Testing")
            ? new TestStoreNotificationVerifier()
            : new StoreNotificationVerifier(options, sp.GetRequiredService<AppleJws>()));
        services.AddScoped<Purchases>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => BillingEndpoints.Map(endpoints);
}

public sealed class BillingDbContext(DbContextOptions<BillingDbContext> options, ModuleDbDependencies? deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "billing";

    public override string Schema => SchemaName;

    public DbSet<PurchaseIntent> Intents => Set<PurchaseIntent>();

    public DbSet<PurchaseRecord> Records => Set<PurchaseRecord>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PurchaseIntent>(e =>
        {
            e.ToTable("purchase_intent");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.UserId });
            e.Property(x => x.Provider).HasMaxLength(24);
            e.Property(x => x.ProductId).HasMaxLength(100);
            e.Property(x => x.State).HasMaxLength(16);
            e.Property<uint>("xmin").IsRowVersion();
        });
        modelBuilder.Entity<PurchaseRecord>(e =>
        {
            e.ToTable("purchase_record");
            e.HasKey(x => x.Id);
            // One store purchase grants one seat, whichever intent it is replayed against.
            e.HasIndex(x => new { x.Provider, x.StoreKey }).IsUnique();
            e.HasIndex(x => x.IntentId).IsUnique();
            e.Property(x => x.Provider).HasMaxLength(24);
            e.Property(x => x.ProductId).HasMaxLength(100);
            e.Property(x => x.StoreKey).HasMaxLength(128);
            e.Property(x => x.OrderId).HasMaxLength(128);
            e.Property(x => x.State).HasMaxLength(16);
            e.Property(x => x.RawProviderStatus).HasMaxLength(100);
            e.Property(x => x.VoidReason).HasMaxLength(100);
        });
    }
}

internal sealed class BillingDesignTimeFactory : IDesignTimeDbContextFactory<BillingDbContext>
{
    public BillingDbContext CreateDbContext(string[] args) => new(DesignTime.Options<BillingDbContext>(BillingDbContext.SchemaName), null);
}

public sealed record CreatePurchaseIntentRequest(Guid? TenantId, string? Provider);

public sealed record MoneyDto(long AmountMinor, string Currency);

public sealed record PurchaseIntentDto(Guid IntentId, string Provider, string ProductId, string? ObfuscatedAccountId, string? ObfuscatedProfileId, Guid? AppAccountToken,
    MoneyDto? DisplayPrice, DateTimeOffset SeatTermEndsAt, DateTimeOffset ExpiresAt);

public sealed record CompletePurchaseRequest(string? PurchaseToken, string? ProductId, string? OrderId);

public sealed record PurchaseResultDto(string State, LicenseSeatInfo? Seat);

public sealed record GooglePushMessage(string? Data, string? MessageId, DateTimeOffset? PublishTime);

public sealed record GooglePushRequest(GooglePushMessage? Message, string? Subscription);

public sealed record AppStoreNotificationRequest(string? SignedPayload);

/// <summary>Purchase intents, server-side verification and observed store voids.</summary>
internal sealed class Purchases(
    BillingDbContext db,
    ITenantContext tenant,
    ITenantDirectory tenants,
    IEntitlements entitlements,
    ILicenseSeats seats,
    IReadOnlyDictionary<string, IBillingProvider> providers,
    BillingOptions options,
    IAuditWriter audit,
    IUnitOfWork uow,
    IClock clock,
    ILogger<Purchases> logger)
{
    public async Task<PurchaseIntentDto> CreateIntentAsync(Guid userId, CreatePurchaseIntentRequest b, CancellationToken ct)
    {
        new Validator().Required("tenantId", b.TenantId).Required("provider", b.Provider).OneOf("provider", b.Provider, BillingProvider.All).ThrowIfInvalid();
        var tenantId = b.TenantId!.Value;
        var guardianId = await seats.PrimaryGuardianIdAsync(userId, tenantId, ct) ?? throw Problem.Forbidden("Only primary guardians can buy additional guardian access.");
        var t = await tenants.FindAsync(tenantId, ct) ?? throw Problem.NotFound();
        if (t.OperationalMode != OperationalMode.Full)
        {
            throw Problem.Of(ErrorCodes.TenantNotOperational);
        }

        if (!await entitlements.HasFeatureAsync(tenantId, FeatureKey.GuardiansAdditionalPurchase, ct))
        {
            throw Problem.Of(ErrorCodes.FeatureNotEntitled, meta: new Dictionary<string, object?> { ["feature"] = FeatureKey.GuardiansAdditionalPurchase });
        }

        var termEndsAt = await seats.TermEndsAtAsync(tenantId, ct);
        var intent = new PurchaseIntent(Guid.CreateVersion7(), tenantId, userId, guardianId, b.Provider!, options.ProductId, clock.UtcNow);
        using (tenant.Scope(tenantId))
        {
            db.Intents.Add(intent);
            await db.SaveChangesAsync(ct);
        }

        var google = b.Provider == BillingProvider.GooglePlay;
        return new PurchaseIntentDto(intent.Id, intent.Provider, intent.ProductId,
            google ? AccountToken(userId) : null, google ? intent.Id.ToString("N") : null, google ? null : intent.Id,
            options.DisplayPriceMinor is { } price ? new MoneyDto(price, "USD") : null, termEndsAt, intent.ExpiresAt);
    }

    public async Task<PurchaseResultDto> CompleteAsync(Guid userId, Guid intentId, CompletePurchaseRequest b, CancellationToken ct)
    {
        new Validator().Required("purchaseToken", b.PurchaseToken).MaxLength("purchaseToken", b.PurchaseToken, 16384).Required("productId", b.ProductId).ThrowIfInvalid();
        PurchaseIntent? found;
        using (tenant.CrossTenant("billing: the caller's own purchase intent"))
        {
            found = await db.Intents.AsNoTracking().FirstOrDefaultAsync(i => i.Id == intentId && i.UserId == userId, ct);
        }

        if (found is null)
        {
            throw Problem.NotFound();
        }

        using var _ = tenant.Scope(found.TenantId);
        var intent = await db.Intents.FirstAsync(i => i.Id == intentId, ct);
        if (intent.State == PurchaseIntentState.Verified)
        {
            throw Problem.Of(ErrorCodes.PurchaseAlreadyProcessed, meta: new Dictionary<string, object?> { ["seatId"] = (await seats.FindByPurchaseAsync(intent.TenantId, intent.PurchaseRecordId!.Value, ct))?.Id });
        }

        // The 30-minute window covers starting the store flow; a pending purchase (Play slow payment, Ask to Buy) stays completable.
        if (intent.State == PurchaseIntentState.Open && intent.ExpiresAt <= clock.UtcNow)
        {
            throw Problem.Of(ErrorCodes.PurchaseIntentExpired);
        }

        if (b.ProductId != intent.ProductId)
        {
            throw new ApiProblemException(ErrorCodes.ValidationFailed, "productId does not match the purchase intent.", errors: [new FieldError("productId", "invalid_value", "Wrong product.")]);
        }

        var provider = providers[intent.Provider];
        var verification = await provider.VerifyAsync(intent, b.PurchaseToken!, b.ProductId!, ct);
        if (verification.Status == "pending")
        {
            intent.MarkPending();
            await db.SaveChangesAsync(ct);
            return new PurchaseResultDto(PurchaseState.Pending, null);
        }

        // Unverified purchases never grant access; nor does a purchase the store bound to another intent.
        if (verification.Status != "verified" || verification.StoreKey is null || verification.BoundIntentId != intent.Id)
        {
            audit.Write(new AuditEntry(AuditAction.SeatPurchased, AuditOutcome.Failed, "purchase_intent", intent.Id.ToString(), verification.RawStatus, TenantId: intent.TenantId));
            await db.SaveChangesAsync(ct);
            throw Problem.Of(ErrorCodes.PurchaseVerificationFailed);
        }

        if (await db.Records.AnyAsync(r => r.Provider == intent.Provider && r.StoreKey == verification.StoreKey, ct))
        {
            throw Problem.Of(ErrorCodes.PurchaseAlreadyProcessed);
        }

        LicenseSeatInfo seat;
        try
        {
            seat = await uow.ExecuteAsync(async t =>
            {
                var record = new PurchaseRecord(Guid.CreateVersion7(), intent.TenantId, intent.Id, intent.Provider, intent.ProductId, verification.StoreKey, verification.OrderId ?? b.OrderId,
                    verification.RawStatus, clock.UtcNow);
                db.Records.Add(record);
                intent.MarkVerified(record.Id);
                await db.SaveChangesAsync(t);
                return await seats.GrantPurchasedAsync(intent.TenantId, intent.GuardianId, record.Id, t);
            }, ct);
        }
        catch (DbUpdateException)
        {
            throw Problem.Of(ErrorCodes.PurchaseAlreadyProcessed); // the same store purchase completed concurrently
        }

        try
        {
            await provider.AcknowledgeAsync(intent, b.PurchaseToken!, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Store acknowledgement failed for intent {IntentId}; it is retried by the store reconciliation", intent.Id);
        }

        return new PurchaseResultDto(PurchaseState.Verified, seat);
    }

    /// <summary>A store refund or revoke (observed, never initiated). Idempotent: an unknown or already voided purchase is a no-op.</summary>
    public async Task<bool> VoidAsync(string provider, string storeKey, string reason, CancellationToken ct)
    {
        PurchaseRecord? found;
        using (tenant.CrossTenant("billing: store notification lookup by purchase"))
        {
            found = await db.Records.AsNoTracking().FirstOrDefaultAsync(r => r.Provider == provider && r.StoreKey == storeKey, ct);
        }

        if (found is null)
        {
            logger.LogInformation("Store void for an unknown {Provider} purchase ignored", provider);
            return false;
        }

        using var _ = tenant.Scope(found.TenantId);
        return await uow.ExecuteAsync(async t =>
        {
            var record = await db.Records.FirstAsync(r => r.Id == found.Id, t);
            if (!record.Void(reason, clock.UtcNow))
            {
                return false;
            }

            await db.SaveChangesAsync(t);
            await seats.VoidPurchasedAsync(record.TenantId, record.Id, reason, t);
            return true;
        }, ct);
    }

    /// <summary>Play obfuscatedAccountId: stable per account, no personal data.</summary>
    private static string AccountToken(Guid userId) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"hb-account:{userId}")))[..32];
}

internal static class BillingEndpoints
{
    private static readonly string[] PurchaseScopes = [SessionScope.Full, SessionScope.GuardianLicensePurchase];

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var me = endpoints.MapGroup("/v1/me/license-purchases");
        me.MapPost("/", async (CreatePurchaseIntentRequest b, ICurrentActor actor, Purchases purchases, CancellationToken ct) =>
                Results.Json(await purchases.CreateIntentAsync(actor.Id!.Value, b, ct), JsonDefaults.Options, statusCode: StatusCodes.Status201Created))
            .RequireGuardian(PurchaseScopes).RequireIdempotency("billing.intent.create");
        me.MapPost("/{intentId:guid}/complete", (Guid intentId, CompletePurchaseRequest b, ICurrentActor actor, Purchases purchases, CancellationToken ct) =>
                purchases.CompleteAsync(actor.Id!.Value, intentId, b, ct))
            .RequireGuardian(PurchaseScopes).RequireIdempotency("billing.purchase.complete");

        var hooks = endpoints.MapGroup("/v1/webhooks");

        // Google Play RTDN through a Pub/Sub push subscription, authenticated with its OIDC token.
        hooks.MapPost("/google-play", async (GooglePushRequest b, HttpRequest http, IStoreNotificationVerifier verifier, Purchases purchases, BillingOptions options,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            if (!await verifier.VerifyGooglePushAsync(http.Headers.Authorization.ToString(), ct))
            {
                throw Problem.Unauthenticated("Push token missing or invalid.");
            }

            var log = logs.CreateLogger("HomeBell.Billing.GooglePlay");
            try
            {
                using var doc = JsonDocument.Parse(Convert.FromBase64String(b.Message?.Data ?? string.Empty));
                var root = doc.RootElement;
                if (options.GooglePlay.PackageName is { } package && root.TryGetProperty("packageName", out var p) && p.GetString() != package)
                {
                    return Results.NoContent();
                }

                if (root.TryGetProperty("voidedPurchaseNotification", out var voided) && voided.TryGetProperty("purchaseToken", out var token) && token.GetString() is { } t)
                {
                    // Play purchases are keyed by TokenHash(purchaseToken): the real Play provider must return the same key.
                    await purchases.VoidAsync(BillingProvider.GooglePlay, StoreKeys.TokenHash(t), "google_play_voided", ct);
                }
            }
            catch (Exception ex) when (ex is FormatException or JsonException)
            {
                // Acknowledge anyway: a malformed message would otherwise be redelivered forever.
                log.LogWarning("Unreadable Play notification {MessageId}", b.Message?.MessageId);
            }

            return Results.NoContent();
        });

        // App Store Server Notifications V2: authenticity is the signedPayload JWS itself.
        hooks.MapPost("/app-store", async (AppStoreNotificationRequest b, IStoreNotificationVerifier verifier, Purchases purchases, BillingOptions options, CancellationToken ct) =>
        {
            static ApiProblemException Bad() => new(ErrorCodes.ValidationFailed, "signedPayload could not be verified.",
                errors: [new FieldError("signedPayload", "invalid_signature", "Not a verifiable App Store notification.")]);
            var payload = verifier.VerifyApple(b.SignedPayload) ?? throw Bad();
            var type = payload.TryGetProperty("notificationType", out var nt) ? nt.GetString() : null;
            if (type is not ("REFUND" or "REVOKE"))
            {
                return Results.Ok();
            }

            if (!payload.TryGetProperty("data", out var data))
            {
                throw Bad();
            }

            if (options.AppStore.BundleId is { } bundle && data.TryGetProperty("bundleId", out var bid) && bid.GetString() != bundle)
            {
                return Results.Ok();
            }

            var tx = verifier.VerifyApple(data.TryGetProperty("signedTransactionInfo", out var sti) ? sti.GetString() : null) ?? throw Bad();
            // App Store purchases are keyed by transactionId (AppStoreBillingProvider returns it as StoreKey).
            if (tx.TryGetProperty("transactionId", out var id) && id.GetString() is { } transactionId)
            {
                await purchases.VoidAsync(BillingProvider.AppleAppStore, transactionId, $"app_store_{type.ToLowerInvariant()}", ct);
            }

            return Results.Ok();
        });
    }
}
