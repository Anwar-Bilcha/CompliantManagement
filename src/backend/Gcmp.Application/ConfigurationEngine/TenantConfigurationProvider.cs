using Gcmp.Application.Abstractions;
using Gcmp.Configuration;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Gcmp.Application.ConfigurationEngine;

public interface ITenantConfigurationProvider
{
    Task<TenantConfiguration> GetActiveAsync(string tenantId, CancellationToken ct = default);
    Task<TenantConfiguration> GetVersionAsync(Guid versionId, CancellationToken ct = default);
    void InvalidateActive(string tenantId);
}

/// <summary>
/// Builds and caches effective tenant configurations. Non-draft versions are immutable, so they are cached by id;
/// the "active version" pointer per tenant is cached briefly and invalidated on activation.
/// Configuration of one tenant can never be served for another: every lookup is keyed and checked by tenant.
/// </summary>
public sealed class TenantConfigurationProvider(IPlatformDbContext db, IMemoryCache cache) : ITenantConfigurationProvider
{
    private static string ActiveKey(string tenantId) => $"cfg:active:{tenantId}";
    private static string VersionKey(Guid id) => $"cfg:version:{id}";

    public async Task<TenantConfiguration> GetActiveAsync(string tenantId, CancellationToken ct = default)
    {
        if (!cache.TryGetValue(ActiveKey(tenantId), out Guid versionId))
        {
            var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
                         ?? throw new NotFoundException("Unknown tenant.");
            versionId = tenant.ActiveConfigurationVersionId
                        ?? throw new BusinessRuleException("configuration.notActive", "The tenant has no active configuration.");
            cache.Set(ActiveKey(tenantId), versionId, TimeSpan.FromMinutes(5));
        }
        var config = await GetVersionAsync(versionId, ct);
        if (config.TenantId != tenantId) throw new InvalidOperationException("Configuration tenant mismatch.");
        return config;
    }

    public async Task<TenantConfiguration> GetVersionAsync(Guid versionId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(VersionKey(versionId), out TenantConfiguration? cached) && cached is not null) return cached;
        var version = await db.ConfigurationVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw new NotFoundException("Configuration version not found.");
        var (config, _) = TenantConfigurationFactory.Build(ConfigurationPackage.Deserialize(version.ContentJson), version.Id, version.VersionNumber);
        if (version.Status != ConfigurationStatus.Draft)
            cache.Set(VersionKey(versionId), config, new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromHours(1) });
        return config;
    }

    public void InvalidateActive(string tenantId) => cache.Remove(ActiveKey(tenantId));
}
