using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Identity;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Validation;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gcmp.Application.Platform;

public sealed class PlatformOptions
{
    /// <summary>Root of the configuration directory (platform/, tenants/, templates/).</summary>
    public string ConfigurationRoot { get; set; } = "configuration";
    /// <summary>Import tenant packages found under configuration/tenants at start-up.</summary>
    public bool ImportTenantsOnStartup { get; set; } = true;
}

public sealed class SeedOptions
{
    public bool Enabled { get; set; }
    public string? DefaultPassword { get; set; }
    public string? PlatformAdminUserName { get; set; }
    public bool SampleData { get; set; }
}

public sealed class PlatformAdminBootstrapOptions
{
    public bool Enabled { get; set; }
    public string? UserName { get; set; }
    public string? FullName { get; set; }
    public string? Email { get; set; }
    public string? Password { get; set; }
}

/// <summary>
/// One-time creation of the first administrator of a tenant whose package was imported from disk (production imports
/// create no users). Used once from the host's secure settings, then removed.
/// </summary>
public sealed class TenantAdminBootstrapOptions
{
    public bool Enabled { get; set; }
    public string? TenantId { get; set; }
    public string? UserName { get; set; }
    public string? FullName { get; set; }
    public string? Email { get; set; }
    public string? Password { get; set; }
}

public sealed record AdminSeed(string UserName, string FullName, string? Email, string Password, List<string> Roles, string? UnitCode);

public sealed class SeedUserDef
{
    public string UserName { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Unit { get; set; }
    public string? PreferredLanguage { get; set; }
    public List<string> Roles { get; set; } = [];
}

/// <summary>
/// Onboards tenants without code changes: register the tenant, store and validate its configuration package,
/// create its database (shared or dedicated), seed its notification templates and its first administrator.
/// </summary>
public sealed class TenantProvisioningService(
    IPlatformDbContext platformDb, ITenantDatabaseManager databases, ITenantScopeFactory scopes, ConfigurationValidator validator,
    IPasswordHasher hasher, PlatformConfiguration platform, IClock clock, ILogger<TenantProvisioningService> logger)
{
    public async Task<Tenant> ProvisionAsync(ConfigurationPackage package, AdminSeed? admin, IReadOnlyList<SeedUserDef> extraUsers, string? password,
        string createdBy, CancellationToken ct)
    {
        var (config, _) = TenantConfigurationFactory.Build(package, Guid.Empty, 0);
        var tenantId = config.TenantId;
        var report = validator.Validate(package);
        var now = clock.UtcNow;
        var version = new ConfigurationVersion
        {
            TenantId = tenantId, VersionNumber = 1, ContentJson = package.Serialize(), Checksum = package.Checksum(),
            ChangeDescription = "Initial configuration package", CreatedBy = createdBy, CreatedAt = now,
            IsValid = report.IsValid, ValidationJson = JsonSerializer.Serialize(report, JsonDefaults.Options),
            Status = report.IsValid ? ConfigurationStatus.Active : ConfigurationStatus.Draft,
            ActivatedAt = report.IsValid ? now : null, ApprovedBy = report.IsValid ? createdBy : null, ApprovedAt = report.IsValid ? now : null,
            EffectiveDate = report.IsValid ? DateOnly.FromDateTime(now.UtcDateTime) : null
        };
        var tenant = new Tenant
        {
            Id = tenantId, Name = LocalizedTextResolver.Resolve(config.Tenant.Name, config.LanguageChain("en")),
            DeploymentMode = Enum.TryParse<DeploymentMode>(config.Tenant.DeploymentMode, out var mode) ? mode : DeploymentMode.SharedDatabase,
            ConnectionStringName = config.Tenant.ConnectionStringName, CreatedAt = now, CreatedBy = createdBy,
            Status = report.IsValid ? TenantStatus.Active : TenantStatus.Onboarding,
            ActiveConfigurationVersionId = report.IsValid ? version.Id : null
        };
        platformDb.Tenants.Add(tenant);
        platformDb.ConfigurationVersions.Add(version);
        platformDb.PlatformAudit.Add(new PlatformAuditRecord { OccurredAt = now, UserName = createdBy, Action = "tenant.provisioned", TenantId = tenantId });
        await platformDb.SaveChangesAsync(ct);

        if (!report.IsValid)
        {
            logger.LogWarning("Tenant {Tenant} registered in onboarding status: configuration has {Count} validation errors (first: {First}).",
                tenantId, report.Errors.Count, report.Errors.FirstOrDefault()?.Message);
            return tenant;
        }

        await databases.EnsureDatabaseAsync(tenantId, ct);
        await using var scope = scopes.CreateScope(tenantId);
        var db = scope.Services.GetRequiredService<ITenantDbContext>();
        await RoleSeeder.SeedMissingAsync(db, config, platform, createdBy, now, ct);
        await SeedMissingTemplatesAsync(db, config, createdBy, now, ct);
        if (admin is not null) AddUser(db, admin.UserName, admin.FullName, admin.Email, null, admin.UnitCode, null, admin.Roles, admin.Password, now);
        if (password is not null)
            foreach (var u in extraUsers.Where(u => u.Roles.All(r => config.Role(r) is not null)))
                AddUser(db, u.UserName, u.FullName, u.Email, u.Phone, u.Unit, u.PreferredLanguage, u.Roles, password, now);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Tenant {Tenant} provisioned ({Mode}).", tenantId, tenant.DeploymentMode);
        return tenant;
    }

    /// <summary>
    /// Creates the first administrator of a tenant that has no users yet (a package imported in production starts
    /// without users) and records it in the tenant's audit trail. Returns false, changing nothing, when the tenant
    /// already has users.
    /// </summary>
    public async Task<bool> AddFirstAdministratorAsync(string tenantId, AdminSeed admin, string createdBy, CancellationToken ct)
    {
        await using var scope = scopes.CreateScope(tenantId);
        var db = scope.Services.GetRequiredService<ITenantDbContext>();
        if (await db.Users.AnyAsync(ct)) return false;
        var now = clock.UtcNow;
        var user = AddUser(db, admin.UserName, admin.FullName, admin.Email, null, admin.UnitCode, null, admin.Roles, admin.Password, now);
        db.AuditRecords.Add(new AuditRecord
        {
            OccurredAt = now, UserName = createdBy, Action = "user.created", EntityType = "User", EntityId = user.Id.ToString(),
            Details = JsonSerializer.Serialize(new { user.UserName, roles = admin.Roles, bootstrap = true }, JsonDefaults.Options)
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    private User AddUser(ITenantDbContext db, string userName, string fullName, string? email, string? phone, string? unit, string? language,
        List<string> roles, string password, DateTimeOffset now)
    {
        var user = new User
        {
            UserName = userName.ToLowerInvariant(), FullName = fullName, Email = email, Phone = phone, UnitCode = unit, PreferredLanguage = language,
            PasswordHash = hasher.Hash(password), CreatedAt = now
        };
        user.Roles = roles.Distinct().Select(r => new UserRole { UserId = user.Id, RoleCode = r }).ToList();
        db.Users.Add(user);
        return user;
    }

    /// <summary>
    /// Imports the package's notification templates that the tenant does not have yet (matched by code). Templates the
    /// tenant already has are never overwritten, so edits made on the templates screen are kept.
    /// </summary>
    public static async Task<int> SeedMissingTemplatesAsync(ITenantDbContext db, TenantConfiguration config, string createdBy, DateTimeOffset now, CancellationToken ct)
    {
        var existing = (await db.NotificationTemplates.Select(t => t.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var added = 0;
        foreach (var seed in config.Notifications.Templates.Where(t => !existing.Contains(t.Code)))
        {
            added++;
            var t = new NotificationTemplate
            {
                Code = seed.Code, Name = seed.Name, EventCode = seed.Event, Channel = seed.Channel, Language = seed.Language,
                Recipients = string.Join(',', seed.Recipients), Subject = seed.Subject, Body = seed.Body, IsActive = true,
                CurrentVersion = 1, CreatedAt = now, ModifiedBy = createdBy, ModifiedAt = now
            };
            db.NotificationTemplates.Add(t);
            db.NotificationTemplateVersions.Add(new NotificationTemplateVersion
            {
                TemplateId = t.Id, Version = 1, Subject = t.Subject, Body = t.Body, Recipients = t.Recipients, ModifiedBy = createdBy, ModifiedAt = now,
                ChangeNote = "Imported from configuration package"
            });
        }
        return added;
    }
}

public sealed record TenantSummary(string TenantId, string Name, string Status, string DeploymentMode, int? ActiveConfigurationVersion, DateTimeOffset CreatedAt);
public sealed record TemplateInfo(string Code, string Name, string Description);
public sealed record CreateTenantAdmin(string? UserName, string? FullName, string? Email, string? Password);
public sealed record CreateTenantRequest(string? TenantId, string? Name, string? DefaultLanguage, string? DeploymentMode, string? ConnectionStringName, string? TemplateCode, CreateTenantAdmin? Admin);

/// <summary>Platform administration. Platform administrators manage tenants but never see tenant case records.</summary>
public sealed partial class PlatformTenantService(
    IPlatformDbContext db, ICurrentUser user, TenantProvisioningService provisioning, ConfigurationValidator validator, PlatformConfiguration platform,
    ITenantConfigurationProvider configs, ITenantDatabaseManager databases, IOptions<PlatformOptions> options, IRequestLanguage language, IClock clock)
{
    [GeneratedRegex("^[a-z][a-z0-9-]{2,40}$")]
    private static partial Regex TenantIdRegex();

    private void RequirePlatformAdmin()
    {
        if (!user.IsAuthenticated || !user.IsPlatformAdmin) throw new ForbiddenException();
    }

    private string M(string key, Dictionary<string, object?>? args = null) => Localization.ServerMessages.Get(key, Localization.ServerMessages.Chain(language.Requested), args);

    /// <summary>Re-computes the platform audit hash chain.</summary>
    public async Task<Administration.AuditChain.Verification> VerifyAuditAsync(CancellationToken ct)
    {
        RequirePlatformAdmin();
        var unchained = await db.PlatformAudit.LongCountAsync(a => a.Sequence == 0, ct);
        var head = await db.PlatformAuditChainHeads.AsNoTracking().FirstOrDefaultAsync(ct);
        var verifier = new Administration.AuditChain.Verifier();
        long after = 0;
        while (true)
        {
            var batch = await db.PlatformAudit.AsNoTracking().Where(a => a.Sequence > after).OrderBy(a => a.Sequence).Take(2000).ToListAsync(ct);
            if (batch.Count == 0) break;
            foreach (var r in batch)
                if (!verifier.Add(r.Sequence, r.PreviousHash, r.Hash, Administration.AuditChain.Compute(r))) return verifier.Result(unchained, head?.Sequence ?? 0, head?.LastHash);
            after = batch[^1].Sequence;
        }
        return verifier.Result(unchained, head?.Sequence ?? 0, head?.LastHash);
    }

    public async Task<PagedResult<TenantSummary>> ListAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        RequirePlatformAdmin();
        page = Math.Max(1, page);
        pageSize = pageSize is <= 0 or > 100 ? 25 : pageSize;
        var q = db.Tenants.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) { var s = search.Trim().ToLower(); q = q.Where(t => t.Id.Contains(s) || t.Name.ToLower().Contains(s)); }
        var total = await q.CountAsync(ct);
        var tenants = await q.OrderBy(t => t.Name).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var versionIds = tenants.Where(t => t.ActiveConfigurationVersionId != null).Select(t => t.ActiveConfigurationVersionId).ToList();
        var versions = await db.ConfigurationVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.VersionNumber, ct);
        return new PagedResult<TenantSummary>(tenants.Select(t => Map(t, t.ActiveConfigurationVersionId is { } id && versions.TryGetValue(id, out var n) ? n : null)).ToList(), page, pageSize, total);
    }

    public List<TemplateInfo> Templates()
    {
        RequirePlatformAdmin();
        return ConfigurationFileLoader.TemplateDirectories(options.Value.ConfigurationRoot).Select(dir =>
        {
            var package = ConfigurationFileLoader.LoadPackage(dir);
            var (c, _) = TenantConfigurationFactory.Build(package, Guid.Empty, 0);
            var chain = c.LanguageChain("en");
            return new TemplateInfo(Path.GetFileName(dir), LocalizedTextResolver.Resolve(c.Tenant.Name, chain),
                LocalizedTextResolver.Resolve(c.Branding.Header.Title, chain));
        }).ToList();
    }

    public async Task<TenantSummary> CreateAsync(CreateTenantRequest r, CancellationToken ct)
    {
        RequirePlatformAdmin();
        var errors = new List<FieldError>();
        var tenantId = (r.TenantId ?? "").Trim().ToLowerInvariant();
        if (!TenantIdRegex().IsMatch(tenantId)) errors.Add(new FieldError("tenantId", "pattern", M("tenant.idPattern")));
        else if (await db.Tenants.AnyAsync(t => t.Id == tenantId, ct) || tenantId == "platform") errors.Add(new FieldError("tenantId", "duplicate", M("tenant.idDuplicate")));
        var name = (r.Name ?? "").Trim();
        if (name.Length < 3 || name.Length > 200) errors.Add(new FieldError("name", "required", M("tenant.nameRequired")));
        if (r.DefaultLanguage is null || platform.FindLanguage(r.DefaultLanguage) is null) errors.Add(new FieldError("defaultLanguage", "invalidOption", M("invalidOption")));
        var mode = r.DeploymentMode is "SharedDatabase" or "DedicatedDatabase" ? r.DeploymentMode : null;
        if (mode is null) errors.Add(new FieldError("deploymentMode", "invalidOption", M("invalidOption")));
        if (mode == "DedicatedDatabase" && (string.IsNullOrWhiteSpace(r.ConnectionStringName) || !databases.HasConnectionString(r.ConnectionStringName)))
            errors.Add(new FieldError("connectionStringName", "invalidOption", M("tenant.connectionUnknown")));
        var templateDir = ConfigurationFileLoader.TemplateDirectories(options.Value.ConfigurationRoot).FirstOrDefault(d => Path.GetFileName(d) == r.TemplateCode);
        if (templateDir is null) errors.Add(new FieldError("templateCode", "invalidOption", M("tenant.templateUnknown")));
        var admin = r.Admin;
        var adminUser = (admin?.UserName ?? "").Trim().ToLowerInvariant();
        if (!Regex.IsMatch(adminUser, "^[a-z0-9][a-z0-9._-]{2,49}$")) errors.Add(new FieldError("admin.userName", "pattern", M("tenant.adminUserPattern")));
        if (string.IsNullOrWhiteSpace(admin?.FullName)) errors.Add(new FieldError("admin.fullName", "required", M("required")));
        if (!string.IsNullOrWhiteSpace(admin?.Email) && !Common.FieldValidator.IsEmail(admin.Email.Trim())) errors.Add(new FieldError("admin.email", "invalidEmail", M("invalidEmail")));
        var pwIssues = Identity.AuthService.PasswordPolicyErrors(admin?.Password ?? "", platform.Security.Password);
        if (pwIssues.Count > 0) errors.Add(new FieldError("admin.password", "passwordPolicy", M("passwordPolicyIssues", new() { ["issues"] = string.Join(", ", pwIssues) })));
        if (errors.Count > 0) throw new ValidationFailedException(errors);

        var package = ConfigurationFileLoader.LoadPackage(templateDir!);
        var tenantNode = package.Sections["tenant"].AsObject();
        tenantNode["tenantId"] = tenantId;
        tenantNode["name"] = new JsonObject { [r.DefaultLanguage!] = name, ["en"] = name };
        tenantNode["shortName"] = new JsonObject { [r.DefaultLanguage!] = name, ["en"] = name };
        tenantNode["defaultLanguage"] = r.DefaultLanguage;
        var langs = tenantNode["supportedLanguages"]?.AsArray().Select(n => n!.GetValue<string>()).ToList() ?? [];
        if (!langs.Contains(r.DefaultLanguage!)) langs.Insert(0, r.DefaultLanguage!);
        tenantNode["supportedLanguages"] = new JsonArray(langs.Select(x => (JsonNode)x).ToArray());
        tenantNode["deploymentMode"] = mode;
        tenantNode["connectionStringName"] = mode == "DedicatedDatabase" ? r.ConnectionStringName : null;
        tenantNode["hosts"] = new JsonArray();
        var prefix = new string(tenantId.Where(char.IsLetterOrDigit).Take(5).ToArray()).ToUpperInvariant();
        foreach (var key in new[] { "referenceNumber", "decisionNumber" })
            if (tenantNode[key] is JsonObject fmt) fmt["tenantPrefix"] = prefix;

        var (cfg, _) = TenantConfigurationFactory.Build(package, Guid.Empty, 0);
        var adminRole = cfg.Permissions.Assignments.FirstOrDefault(a => a.Value.Contains("admin.users") && a.Value.Contains("admin.configuration")).Key
                        ?? throw new BusinessRuleException("template.noAdminRole", "The template has no tenant administrator role.");
        var tenant = await provisioning.ProvisionAsync(package,
            new AdminSeed(adminUser, admin!.FullName!.Trim(), admin.Email?.Trim(), admin.Password!, [adminRole], null), [], null, user.UserName ?? "platform", ct);
        return Map(tenant, tenant.ActiveConfigurationVersionId is null ? null : 1);
    }

    public async Task<TenantSummary> SetStatusAsync(string tenantId, TenantStatus status, CancellationToken ct)
    {
        RequirePlatformAdmin();
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, ct) ?? throw new NotFoundException();
        if (status == TenantStatus.Active && tenant.ActiveConfigurationVersionId is null)
            throw new BusinessRuleException("tenant.noConfiguration", "A tenant can only be activated with a valid active configuration.");
        tenant.Status = status;
        db.PlatformAudit.Add(new PlatformAuditRecord { OccurredAt = clock.UtcNow, UserName = user.UserName, Action = $"tenant.{status.ToString().ToLowerInvariant()}", TenantId = tenantId, IpAddress = user.IpAddress });
        await db.SaveChangesAsync(ct);
        var version = tenant.ActiveConfigurationVersionId is { } vid ? (await configs.GetVersionAsync(vid, ct)).VersionNumber : (int?)null;
        return Map(tenant, version);
    }

    public async Task<ValidationReport> ValidateActiveAsync(string tenantId, CancellationToken ct)
    {
        RequirePlatformAdmin();
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct) ?? throw new NotFoundException();
        var version = await db.ConfigurationVersions.AsNoTracking()
            .Where(v => v.TenantId == tenantId).OrderByDescending(v => v.Id == tenant.ActiveConfigurationVersionId).ThenByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException();
        return validator.Validate(ConfigurationPackage.Deserialize(version.ContentJson), tenantId);
    }

    private static TenantSummary Map(Tenant t, int? version) =>
        new(t.Id, t.Name, t.Status.ToString(), t.DeploymentMode.ToString(), version, t.CreatedAt);
}
