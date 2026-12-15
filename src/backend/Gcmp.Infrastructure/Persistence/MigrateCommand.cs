using Gcmp.Application.Platform;
using Gcmp.Configuration;
using Gcmp.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gcmp.Infrastructure.Persistence;

/// <summary>
/// <c>Gcmp.Api --migrate</c>: applies pending migrations to the platform database and to every tenant database
/// (the shared one and each dedicated one), then exits. For deployments where the application's own database
/// account may not change the schema (Database:AutoMigrate = false).
/// </summary>
public sealed class MigrateCommand(
    PlatformDbContext platformDb, DatabaseMigrator migrator, DatabaseOptions options, IConfiguration configuration, ContentRoot root,
    IOptions<PlatformOptions> platformOptions, ILogger<MigrateCommand> logger)
{
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        try { await migrator.MigrateAsync(platformDb, "platform", apply: true, ct); }
        catch (Exception ex)
        {
            logger.LogError(ex, "The platform database could not be migrated.");
            return false;
        }

        var ok = true;
        foreach (var name in await TenantConnectionNamesAsync(ct))
        {
            var connectionString = configuration.GetConnectionString(name);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                logger.LogError("Connection string '{Name}' is used by a tenant but is not configured.", name);
                ok = false;
                continue;
            }
            try
            {
                await using var db = DatabaseContexts.Tenant(options.Provider, DependencyInjection.ResolveSqlitePath(connectionString, root.Path));
                await migrator.MigrateAsync(db, $"tenant ({name})", apply: true, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The tenant database '{Name}' could not be migrated.", name);
                ok = false;
            }
        }
        logger.LogInformation(ok ? "All databases are up to date." : "Some databases could not be migrated.");
        return ok;
    }

    /// <summary>The shared tenant database plus every dedicated database named by a registered tenant or by a package that will be imported.</summary>
    private async Task<IReadOnlyCollection<string>> TenantConnectionNamesAsync(CancellationToken ct)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(DeploymentMode mode, string? connectionStringName) =>
            names.Add(mode == DeploymentMode.DedicatedDatabase && !string.IsNullOrWhiteSpace(connectionStringName)
                ? connectionStringName : TenantConnectionResolver.SharedConnectionName);

        if (!string.IsNullOrWhiteSpace(configuration.GetConnectionString(TenantConnectionResolver.SharedConnectionName)))
            names.Add(TenantConnectionResolver.SharedConnectionName);
        foreach (var tenant in await platformDb.Tenants.AsNoTracking().ToListAsync(ct))
            Add(tenant.DeploymentMode, tenant.ConnectionStringName);
        if (platformOptions.Value.ImportTenantsOnStartup)
            foreach (var dir in ConfigurationFileLoader.TenantDirectories(platformOptions.Value.ConfigurationRoot))
            {
                var (config, _) = TenantConfigurationFactory.Build(ConfigurationFileLoader.LoadPackage(dir), Guid.Empty, 0);
                Add(Enum.TryParse<DeploymentMode>(config.Tenant.DeploymentMode, out var mode) ? mode : DeploymentMode.SharedDatabase,
                    config.Tenant.ConnectionStringName);
            }
        return names;
    }
}
