using System.Text.Json;
using System.Text.RegularExpressions;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Localization;
using Gcmp.Application.Administration;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Platform;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.Infrastructure.Security;
using Gcmp.Infrastructure.Persistence;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gcmp.Infrastructure;

/// <summary>
/// Start-up: create the platform catalog, seed the first platform administrator (development), import tenant
/// configuration packages found on disk and make sure every tenant database exists.
/// </summary>
public sealed class Bootstrapper(
    PlatformDbContext platformDb, TenantProvisioningService provisioning, ITenantDatabaseManager databases, ITenantScopeFactory scopes,
    PlatformConfiguration platform, IPasswordHasher hasher, DemoDataSeeder demoData, DatabaseMigrator migrator,
    IOptions<PlatformOptions> platformOptions, IOptions<SeedOptions> seedOptions, IOptions<PlatformAdminBootstrapOptions> adminBootstrapOptions,
    IOptions<TenantAdminBootstrapOptions> tenantAdminBootstrapOptions, DatabaseOptions dbOptions, IClock clock, ILogger<Bootstrapper> logger,
    IHostEnvironment environment)
{
    public async Task RunAsync(CancellationToken ct)
    {
        await migrator.MigrateAsync(platformDb, "platform", dbOptions.AutoMigrate, ct);
        await BootstrapPlatformAdminAsync(ct);
        var seed = seedOptions.Value;
        var developmentSeeding = environment.IsDevelopment() && seed.Enabled;
        if (developmentSeeding && seed.DefaultPassword is { Length: > 0 } && !await platformDb.PlatformUsers.AnyAsync(ct))
        {
            platformDb.PlatformUsers.Add(new PlatformUser
            {
                UserName = (seed.PlatformAdminUserName ?? "platform.admin").ToLowerInvariant(), FullName = "Platform Administrator",
                PasswordHash = hasher.Hash(seed.DefaultPassword), CreatedAt = clock.UtcNow
            });
            await platformDb.SaveChangesAsync(ct);
            logger.LogWarning("Development platform administrator seeded. Never enable seeding in production.");
        }

        var root = platformOptions.Value.ConfigurationRoot;
        if (platformOptions.Value.ImportTenantsOnStartup)
            foreach (var dir in ConfigurationFileLoader.TenantDirectories(root))
            {
                var package = ConfigurationFileLoader.LoadPackage(dir);
                var (config, _) = TenantConfigurationFactory.Build(package, Guid.Empty, 0);
                if (string.IsNullOrWhiteSpace(config.TenantId) || await platformDb.Tenants.AnyAsync(t => t.Id == config.TenantId, ct)) continue;
                try
                {
                    var users = developmentSeeding ? LoadSeedUsers(root, config.TenantId) : [];
                    var tenant = await provisioning.ProvisionAsync(package, null, users, developmentSeeding ? seed.DefaultPassword : null, "system", ct);
                    if (developmentSeeding && seed.SampleData && tenant.Status == TenantStatus.Active) await demoData.SeedAsync(tenant.Id, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One tenant that cannot be provisioned (e.g. its dedicated connection string is missing) must not stop the others.
                    logger.LogError(ex, "Tenant package {Tenant} could not be imported.", config.TenantId);
                    platformDb.ChangeTracker.Clear();
                }
            }

        foreach (var tenant in await platformDb.Tenants.AsNoTracking().Where(t => t.Status != TenantStatus.Onboarding).ToListAsync(ct))
        {
            try
            {
                await databases.EnsureDatabaseAsync(tenant.Id, ct);
                if (tenant.ActiveConfigurationVersionId is not null) await SeedRolesAsync(tenant.Id, ct);
            }
            catch (Exception ex) { logger.LogError(ex, "Database for tenant {Tenant} is not available.", tenant.Id); }
        }

        await BootstrapTenantAdminAsync(ct);
    }

    /// <summary>
    /// One-time first administrator of a tenant imported from disk, which starts without users in production.
    /// Misconfiguration stops the start-up, like the platform administrator bootstrap; an existing user makes it a no-op.
    /// </summary>
    private async Task BootstrapTenantAdminAsync(CancellationToken ct)
    {
        var options = tenantAdminBootstrapOptions.Value;
        if (!options.Enabled) return;
        if (environment.IsDevelopment())
            throw new InvalidOperationException("Bootstrap:TenantAdmin is only supported outside Development.");

        var tenantId = options.TenantId?.Trim().ToLowerInvariant();
        var tenant = string.IsNullOrEmpty(tenantId) ? null : await platformDb.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || tenant.Status != TenantStatus.Active || tenant.ActiveConfigurationVersionId is null)
            throw new InvalidOperationException($"Bootstrap:TenantAdmin:TenantId must name an active tenant; '{options.TenantId}' is not one.");

        await using var scope = scopes.CreateScope(tenant.Id);
        if (await scope.Services.GetRequiredService<ITenantDbContext>().Users.AnyAsync(ct))
        {
            logger.LogWarning("Tenant administrator bootstrap for {Tenant} was skipped because the tenant already has users. Remove Bootstrap:TenantAdmin settings.", tenant.Id);
            return;
        }

        var userName = options.UserName?.Trim().ToLowerInvariant();
        if (userName is null || !Regex.IsMatch(userName, "^[a-z0-9][a-z0-9._-]{2,49}$") || string.IsNullOrWhiteSpace(options.Password))
            throw new InvalidOperationException("Bootstrap:TenantAdmin requires a username (3 to 50 lowercase letters, digits, '.', '_' or '-') and a password.");
        var email = string.IsNullOrWhiteSpace(options.Email) ? null : options.Email.Trim();
        if (email is not null && !Gcmp.Application.Common.FieldValidator.IsEmail(email))
            throw new InvalidOperationException("Bootstrap:TenantAdmin:Email is not a valid email address.");
        var passwordErrors = AuthService.PasswordPolicyErrors(options.Password, platform.Security.Password);
        if (passwordErrors.Count > 0)
            throw new InvalidOperationException($"Bootstrap:TenantAdmin password does not meet the configured policy: {string.Join(", ", passwordErrors)}.");

        // The same role a tenant created at Platform → Tenants gives its first administrator.
        var config = await scope.Services.GetRequiredService<ITenantConfigurationProvider>().GetActiveAsync(tenant.Id, ct);
        var adminRole = config.Permissions.Assignments.FirstOrDefault(a => a.Value.Contains("admin.users") && a.Value.Contains("admin.configuration")).Key
                        ?? throw new InvalidOperationException($"Bootstrap:TenantAdmin: the configuration of tenant '{tenant.Id}' has no administrator role.");
        var fullName = string.IsNullOrWhiteSpace(options.FullName) ? "Tenant Administrator" : options.FullName.Trim();
        if (!await provisioning.AddFirstAdministratorAsync(tenant.Id, new AdminSeed(userName, fullName, email, options.Password, [adminRole], null), "system", ct))
            return;

        platformDb.PlatformAudit.Add(new PlatformAuditRecord
        {
            OccurredAt = clock.UtcNow,
            UserName = "system",
            Action = "tenant.admin.bootstrapped",
            TenantId = tenant.Id,
            Details = $"First tenant administrator '{userName}' created through the one-time environment bootstrap."
        });
        await platformDb.SaveChangesAsync(ct);
        logger.LogWarning("Initial administrator of tenant {Tenant} created. Remove Bootstrap:TenantAdmin settings now.", tenant.Id);
    }

    private async Task BootstrapPlatformAdminAsync(CancellationToken ct)
    {
        var options = adminBootstrapOptions.Value;
        if (!options.Enabled) return;
        if (environment.IsDevelopment())
            throw new InvalidOperationException("Bootstrap:PlatformAdmin is only supported outside Development.");
        if (await platformDb.PlatformUsers.AnyAsync(ct))
        {
            logger.LogWarning("Platform administrator bootstrap was skipped because an administrator already exists. Remove Bootstrap:PlatformAdmin settings.");
            return;
        }

        var userName = options.UserName?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(userName) || userName.Length > 100 || string.IsNullOrWhiteSpace(options.Password))
            throw new InvalidOperationException("Bootstrap:PlatformAdmin requires a username (up to 100 characters) and password.");
        var passwordErrors = AuthService.PasswordPolicyErrors(options.Password, platform.Security.Password);
        if (passwordErrors.Count > 0)
            throw new InvalidOperationException($"Bootstrap:PlatformAdmin password does not meet the configured policy: {string.Join(", ", passwordErrors)}.");

        platformDb.PlatformUsers.Add(new PlatformUser
        {
            UserName = userName,
            FullName = string.IsNullOrWhiteSpace(options.FullName) ? "Platform Administrator" : options.FullName.Trim(),
            Email = string.IsNullOrWhiteSpace(options.Email) ? null : options.Email.Trim(),
            PasswordHash = hasher.Hash(options.Password),
            CreatedAt = clock.UtcNow
        });
        platformDb.PlatformAudit.Add(new PlatformAuditRecord
        {
            OccurredAt = clock.UtcNow,
            UserName = userName,
            Action = "platform.admin.bootstrapped",
            Details = "Initial platform administrator created through the one-time environment bootstrap."
        });
        await platformDb.SaveChangesAsync(ct);
        logger.LogWarning("Initial platform administrator created. Remove Bootstrap:PlatformAdmin settings now.");
    }

    /// <summary>Adds configuration roles and notification templates that are not in the database yet (for example after an upgrade). Existing ones are never changed.</summary>
    private async Task SeedRolesAsync(string tenantId, CancellationToken ct)
    {
        await using var scope = scopes.CreateScope(tenantId);
        var db = scope.Services.GetRequiredService<ITenantDbContext>();
        var config = await scope.Services.GetRequiredService<ITenantConfigurationProvider>().GetActiveAsync(tenantId, ct);
        var added = await RoleSeeder.SeedMissingAsync(db, config, platform, "system", clock.UtcNow, ct);
        if (added > 0) logger.LogInformation("Seeded {Count} roles from configuration for tenant {Tenant}.", added, tenantId);
        var granted = await RoleSeeder.GrantIntroducedPermissionsAsync(db, config, platform, clock.UtcNow, ct);
        if (granted > 0) logger.LogInformation("Granted {Count} newly introduced permissions to built-in roles of tenant {Tenant}.", granted, tenantId);
        var templates = await TenantProvisioningService.SeedMissingTemplatesAsync(db, config, "system", clock.UtcNow, ct);
        if (templates > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Imported {Count} notification templates from the active configuration for tenant {Tenant}.", templates, tenantId);
        }
    }

    /// <summary>
    /// Server texts for languages added from translation workbooks (configuration/platform/server-translations/&lt;lang&gt;.json,
    /// written by scripts/translations.py import).
    /// </summary>
    public static void LoadServerTranslations(string configurationRoot, ILogger logger)
    {
        var folder = Path.Combine(configurationRoot, "platform", "server-translations");
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            var language = Path.GetFileNameWithoutExtension(file);
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? [];
            var applied = ServerMessages.AddLanguage(language, texts) + ClientConfigurationService.AddLanguage(language, texts)
                          + Gcmp.Application.Complaints.ComplaintFormService.AddLanguage(language, texts);
            logger.LogInformation("Loaded {Count} server texts for language {Language}.", applied, language);
        }
    }

    private static List<SeedUserDef> LoadSeedUsers(string root, string tenantId)
    {
        var file = Path.Combine(root, "dev-seed", $"{tenantId}.users.json");
        return File.Exists(file) ? JsonSerializer.Deserialize<List<SeedUserDef>>(File.ReadAllText(file), JsonDefaults.Options) ?? [] : [];
    }
}
