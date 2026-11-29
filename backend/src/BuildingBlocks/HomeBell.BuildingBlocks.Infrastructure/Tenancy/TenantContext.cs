using HomeBell.BuildingBlocks.Application;

namespace HomeBell.BuildingBlocks.Infrastructure.Tenancy;

/// <summary>
/// Scoped (one per request). Read by EF query filters, the SaveChanges guard and the PostgreSQL session
/// variables that drive RLS. Scopes nest and restore the previous state on dispose.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    private Guid? _tenantId;
    private int _crossTenantDepth;

    public Guid? TenantId => _tenantId;

    public bool IsCrossTenant => _crossTenantDepth > 0;

    public int Version { get; private set; }

    /// <summary>Last cross-tenant reason (diagnostics only).</summary>
    public string? CrossTenantReason { get; private set; }

    public void SetTenant(Guid tenantId)
    {
        if (_tenantId is { } existing && existing != tenantId)
        {
            throw new InvalidOperationException("Tenant already resolved for this request; use Scope() to act in another tenant.");
        }

        _tenantId = tenantId;
        Version++;
    }

    public IDisposable CrossTenant(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        _crossTenantDepth++;
        CrossTenantReason = reason;
        Version++;
        return new Restore(() =>
        {
            _crossTenantDepth--;
            Version++;
        });
    }

    /// <summary>
    /// Act inside one tenant. Suspends any enclosing cross-tenant scope, so queries inside are limited to
    /// <paramref name="tenantId"/> (platform-plane callers run cross-tenant and use this for per-tenant reads).
    /// </summary>
    public IDisposable Scope(Guid tenantId)
    {
        var previous = _tenantId;
        var previousDepth = _crossTenantDepth;
        _tenantId = tenantId;
        _crossTenantDepth = 0;
        Version++;
        return new Restore(() =>
        {
            _tenantId = previous;
            _crossTenantDepth = previousDepth;
            Version++;
        });
    }

    private sealed class Restore(Action onDispose) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            onDispose();
        }
    }
}
