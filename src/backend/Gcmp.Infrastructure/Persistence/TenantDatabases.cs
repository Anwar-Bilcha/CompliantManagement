using System.Collections.Concurrent;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Identity;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.SharedKernel;
using Gcmp.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gcmp.Infrastructure.Persistence;

/// <summary>
/// Resolves the tenant database: the shared database (Strategy A) or the tenant's dedicated database (Strategy B).
/// Connection strings live in secure configuration; tenant configuration only names them.
/// </summary>
public sealed class TenantConnectionResolver(IConfiguration configuration, IServiceScopeFactory scopes, IMemoryCache cache, ContentRoot root)
{
    public const string SharedConnectionName = "TenantShared";

    public string Resolve(string tenantId) =>
        cache.GetOrCreate($"tenant-connection:{tenantId}", entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            using var scope = scopes.CreateScope();
            var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var tenant = platform.Tenants.AsNoTracking().FirstOrDefault(t => t.Id == tenantId)
                         ?? throw new InvalidOperationException($"Unknown tenant '{tenantId}'.");
            var name = tenant.DeploymentMode == DeploymentMode.DedicatedDatabase ? tenant.ConnectionStringName! : SharedConnectionName;
            var cs = configuration.GetConnectionString(name)
                     ?? throw new InvalidOperationException($"Connection string '{name}' is not configured.");
            return DependencyInjection.ResolveSqlitePath(cs, root.Path);
        })!;

    public bool HasConnectionString(string name) => !string.IsNullOrWhiteSpace(configuration.GetConnectionString(name));
}

public sealed class TenantDatabaseManager(
    ITenantScopeFactory scopes, TenantConnectionResolver resolver, DatabaseOptions options, PlatformConfiguration platform, IClock clock) : ITenantDatabaseManager
{
    private static readonly ConcurrentDictionary<string, bool> Initialized = new();

    public async Task EnsureDatabaseAsync(string tenantId, CancellationToken ct)
    {
        var connection = resolver.Resolve(tenantId);
        if (Initialized.ContainsKey(connection)) return;
        await using var scope = scopes.CreateScope(tenantId);
        var db = scope.Services.GetRequiredService<TenantDbContext>();
        if (options.AutoCreate)
        {
            EnsureSqliteDirectory(connection);
            await db.Database.EnsureCreatedAsync(ct);
        }
        // Every tenant database carries the permission catalog so role permissions can reference it.
        await PermissionSeeder.SyncAsync(db, platform, clock.UtcNow, ct);
        Initialized[connection] = true;
    }

    public bool HasConnectionString(string name) => resolver.HasConnectionString(name);

    public static void EnsureSqliteDirectory(string connectionString)
    {
        var builder = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder();
        try { builder.ConnectionString = connectionString; } catch (ArgumentException) { return; }
        if (string.IsNullOrWhiteSpace(builder.DataSource) || builder.DataSource == ":memory:") return;
        var dir = Path.GetDirectoryName(Path.GetFullPath(builder.DataSource));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }
}

public sealed class TenantScopeFactory(IServiceScopeFactory scopes) : ITenantScopeFactory
{
    public AsyncServiceScopeWrapper CreateScope(string tenantId)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(tenantId);
        return new AsyncServiceScopeWrapper(scope.ServiceProvider, scope);
    }
}
