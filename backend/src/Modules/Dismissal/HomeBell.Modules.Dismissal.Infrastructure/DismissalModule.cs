using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Persistence;
using HomeBell.Modules.Dismissal.Contracts;
using HomeBell.Modules.Dismissal.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBell.Modules.Dismissal.Infrastructure;

public sealed class DismissalOptions
{
    /// <summary>Runs the pickup timeout sweep (reminders, exceptions, end of day) in this process.</summary>
    public bool TimeoutWorkerEnabled { get; set; } = true;

    public int TimeoutSweepSeconds { get; set; } = 30;

    /// <summary>Absolute public URL of this API, used for realtime hub URLs (the browser only knows the BFF origin).</summary>
    public string? PublicApiBaseUrl { get; set; }

    /// <summary>Origins of the TV display app (it calls /v1/display/* directly, with a display token).</summary>
    public string[] DisplayOrigins { get; set; } = ["http://localhost:3002"];

    /// <summary>Redis channel prefix for the SignalR backplane (one per environment).</summary>
    public string BackplaneChannelPrefix { get; set; } = "hb";
}

/// <summary>Composition entry point of the Dismissal module (pickup queue, displays, realtime).</summary>
public sealed class DismissalModule : IModule
{
    public string Name => "Dismissal";

    public string Schema => DismissalDbContext.SchemaName;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection("Dismissal").Get<DismissalOptions>() ?? new DismissalOptions();
        services.AddSingleton(options);
        services.AddModuleDbContext<DismissalDbContext>(Schema, (o, d) => new DismissalDbContext(o, d));
        services.AddScoped<PickupViews>();
        services.AddScoped<PickupEngine>();
        services.AddScoped<RealtimeOutbox>();
        services.AddScoped<HomeBell.Modules.Identity.Contracts.ISessionRevocationNotifier, SessionRevocationNotifier>();
        services.AddScoped<HomeBell.Modules.Guardians.Contracts.IGuardianAccessNotifier, GuardianAccessNotifier>();
        services.AddScoped<DisplayAuthenticator>();
        services.AddScoped<IPickupTimeoutSweep, PickupTimeoutSweeper>();
        services.AddScoped<IPickupStats, PickupStats>();
        services.AddScoped<IDisplayStats, DisplayStats>();
        services.AddScoped<IGuardianActivePickups, GuardianActivePickups>();
        services.AddSingleton<RealtimeTickets>();

        var redis = configuration.GetConnectionString("Redis");
        var signalR = services.AddSignalR(o => o.EnableDetailedErrors = false)
            .AddJsonProtocol(o => JsonDefaults.Configure(o.PayloadSerializerOptions));
        if (!string.IsNullOrWhiteSpace(redis))
        {
            signalR.AddStackExchangeRedis(redis, o => o.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal(options.BackplaneChannelPrefix));
        }

        services.AddCors(o => o.AddPolicy(DisplayEndpoints.CorsPolicy, p => p
            .WithOrigins(options.DisplayOrigins)
            .WithHeaders("Authorization", "Content-Type", "X-Pairing-Secret", "X-Request-Id", "Accept-Language")
            .WithMethods("GET", "POST")));

        if (options.TimeoutWorkerEnabled && !string.IsNullOrWhiteSpace(configuration.GetConnectionString("Database")))
        {
            services.AddHostedService<PickupTimeoutWorker>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        GuardianPickupEndpoints.Map(endpoints);
        QueueEndpoints.Map(endpoints);
        DisplayEndpoints.Map(endpoints);
        ReportEndpoints.Map(endpoints);
        RealtimeEndpoints.Map(endpoints);
    }
}

public sealed class DismissalDbContext(DbContextOptions<DismissalDbContext> options, ModuleDbDependencies? deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "dismissal";

    public override string Schema => SchemaName;

    public DbSet<PickupRequest> Pickups => Set<PickupRequest>();

    public DbSet<PickupStatusChange> History => Set<PickupStatusChange>();

    public DbSet<QueueEvent> Events => Set<QueueEvent>();

    public DbSet<QueueSequence> Sequences => Set<QueueSequence>();

    public DbSet<Display> Displays => Set<Display>();

    public DbSet<PairingSession> PairingSessions => Set<PairingSession>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PickupRequest>(e =>
        {
            e.ToTable("pickup_request");
            e.HasKey(x => x.Id);
            e.Property(x => x.VerificationMethod).HasMaxLength(24).HasDefaultValue(VerificationMethod.None);
            e.HasIndex(x => new { x.TenantId, x.QueueDate, x.State });
            e.HasIndex(x => new { x.TenantId, x.StudentId, x.QueueDate });
            e.HasIndex(x => x.GuardianUserId);
            // One open request per student per day (06-state-machines §1), enforced by the database.
            e.HasIndex(x => new { x.TenantId, x.StudentId, x.QueueDate }, "ux_pickup_one_open")
                .HasDatabaseName("ux_pickup_one_open")
                .IsUnique()
                .HasFilter("state IN ('requested', 'sent_out', 'exception')");
            // Timeout sweep candidates.
            e.HasIndex(x => new { x.State, x.SentOutAt });
            e.Property(x => x.State).HasMaxLength(16);
            e.Property(x => x.StudentFirstName).HasMaxLength(80);
            e.Property(x => x.StudentLastName).HasMaxLength(80);
            e.Property(x => x.StudentPreferredName).HasMaxLength(80);
            e.Property(x => x.ClassName).HasMaxLength(80);
            e.Property(x => x.SectionName).HasMaxLength(40);
            e.Property(x => x.GuardianName).HasMaxLength(120);
            e.Property(x => x.GuardianKind).HasMaxLength(16);
            e.Property(x => x.Relationship).HasMaxLength(24);
            e.Property(x => x.SentOutByType).HasMaxLength(16);
            e.Property(x => x.SentOutByName).HasMaxLength(120);
            e.Property(x => x.AcknowledgedByName).HasMaxLength(120);
            e.Property(x => x.Resolution).HasMaxLength(32);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Ignore(x => x.IsOpen);
            e.Ignore(x => x.IsDisplayed);
            e.Ignore(x => x.FirstName);
            e.Property<uint>("xmin").IsRowVersion();
        });
        modelBuilder.Entity<PickupStatusChange>(e =>
        {
            e.ToTable("pickup_status_change");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.PickupRequestId, x.At });
            e.Property(x => x.FromState).HasMaxLength(16);
            e.Property(x => x.ToState).HasMaxLength(16);
            e.Property(x => x.ActorType).HasMaxLength(16);
            e.Property(x => x.ActorRefType).HasMaxLength(16);
            e.Property(x => x.ActorName).HasMaxLength(120);
            e.Property(x => x.Reason).HasMaxLength(500);
        });
        modelBuilder.Entity<QueueEvent>(e =>
        {
            e.ToTable("queue_event");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.QueueDate, x.Seq }).IsUnique();
            e.Property(x => x.Type).HasMaxLength(32);
            e.Property(x => x.ItemJson).HasColumnType("jsonb");
            e.Property(x => x.DisplayItemJson).HasColumnType("jsonb");
        });
        modelBuilder.Entity<QueueSequence>(e =>
        {
            e.ToTable("queue_sequence");
            e.HasKey(x => new { x.TenantId, x.QueueDate });
        });
        modelBuilder.Entity<Display>(e =>
        {
            e.ToTable("display");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.State });
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.Zone).HasMaxLength(40);
            e.Property(x => x.State).HasMaxLength(16);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.PairedByType).HasMaxLength(16);
            e.Property(x => x.PairedByName).HasMaxLength(120);
            e.Property(x => x.AppVersion).HasMaxLength(50);
        });
        modelBuilder.Entity<PairingSession>(e =>
        {
            e.ToTable("pairing_session");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(8);
            e.Property(x => x.PollSecretHash).HasMaxLength(64);
            e.Property(x => x.AppVersion).HasMaxLength(50);
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.PendingToken).HasMaxLength(100);
        });
    }

    /// <summary>Next seq of the tenant's queue day; the upsert row-locks the counter until commit.</summary>
    public async Task<long> NextSeqAsync(Guid tenantId, DateOnly queueDate, CancellationToken ct)
    {
        JoinUnitOfWork();
        var rows = await Database.SqlQuery<long>($"""
            INSERT INTO dismissal.queue_sequence (tenant_id, queue_date, last_seq) VALUES ({tenantId}, {queueDate}, 1)
            ON CONFLICT (tenant_id, queue_date) DO UPDATE SET last_seq = queue_sequence.last_seq + 1
            RETURNING last_seq AS "Value"
            """).ToListAsync(ct);
        return rows[0];
    }

    public async Task<long> LatestSeqAsync(Guid tenantId, DateOnly queueDate, CancellationToken ct) =>
        await Sequences.AsNoTracking().Where(s => s.TenantId == tenantId && s.QueueDate == queueDate).Select(s => (long?)s.LastSeq).FirstOrDefaultAsync(ct) ?? 0;
}

internal sealed class PickupStats(DismissalDbContext db, ITenantContext tenant, HomeBell.Modules.Platform.Contracts.ITenantDirectory tenants, IClock clock) : IPickupStats
{
    public async Task<PickupUsage> UsageAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var today = await QueueEndpoints.TodayAsync(tenants, tenantId, clock, cancellationToken);
        var since = today.AddDays(-29);
        using var _ = tenant.Scope(tenantId);
        var rows = await db.Pickups.AsNoTracking().Where(p => p.QueueDate >= since && p.QueueDate <= today)
            .GroupBy(p => new { p.QueueDate, p.State })
            .Select(g => new { g.Key.QueueDate, g.Key.State, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var week = today.AddDays(-6);
        return new PickupUsage(
            rows.Where(r => r.QueueDate == today).Sum(r => r.Count),
            rows.Where(r => r.QueueDate >= week).Sum(r => r.Count),
            rows.Sum(r => r.Count),
            rows.Where(r => r.State == PickupRequestState.Exception).Sum(r => r.Count));
    }

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> LastRequestByTenantAsync(CancellationToken cancellationToken)
    {
        using var _ = tenant.CrossTenant("platform tenant list: last activity");
        return await db.Pickups.AsNoTracking()
            .GroupBy(p => p.TenantId)
            .Select(g => new { g.Key, Last = g.Max(p => p.RequestedAt) })
            .ToDictionaryAsync(x => x.Key, x => x.Last, cancellationToken);
    }

    public async Task<DateTimeOffset?> LastRequestAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        using var _ = tenant.Scope(tenantId);
        return await db.Pickups.AsNoTracking().MaxAsync(p => (DateTimeOffset?)p.RequestedAt, cancellationToken);
    }

    public async Task<PickupCounts> CountsAsync(Guid tenantId, DateOnly queueDate, CancellationToken cancellationToken)
    {
        using var _ = tenant.Scope(tenantId);
        var rows = await db.Pickups.AsNoTracking().Where(p => p.QueueDate == queueDate)
            .Select(p => new { p.State, p.RequestedAt, p.AcknowledgedAt, p.ReminderSentAt })
            .ToListAsync(cancellationToken);
        int Count(string s) => rows.Count(r => r.State == s);
        var acks = rows.Where(r => r.AcknowledgedAt is not null).Select(r => (r.AcknowledgedAt!.Value - r.RequestedAt).TotalMinutes).Order().ToList();
        return new PickupCounts(rows.Count,
            Count(PickupRequestState.Requested), Count(PickupRequestState.SentOut), Count(PickupRequestState.Acknowledged),
            Count(PickupRequestState.Cancelled), Count(PickupRequestState.Exception), Count(PickupRequestState.Resolved),
            Count(PickupRequestState.Exception) + rows.Count(r => r.State == PickupRequestState.SentOut && r.ReminderSentAt is not null),
            acks.Count == 0 ? null : Math.Round(acks[acks.Count / 2], 1));
    }
}

internal sealed class DisplayStats(DismissalDbContext db, ITenantContext tenant, IClock clock) : IDisplayStats
{
    public async Task<DisplayCounts> CountsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        using var _ = tenant.Scope(tenantId);
        var active = await db.Displays.AsNoTracking().Where(d => d.State == DisplayState.Active).ToListAsync(cancellationToken);
        return new DisplayCounts(active.Count(d => d.IsOnline(clock.UtcNow)), active.Count);
    }
}

internal sealed class DismissalDesignTimeFactory : IDesignTimeDbContextFactory<DismissalDbContext>
{
    public DismissalDbContext CreateDbContext(string[] args) => new(DesignTime.Options<DismissalDbContext>(DismissalDbContext.SchemaName), null);
}
