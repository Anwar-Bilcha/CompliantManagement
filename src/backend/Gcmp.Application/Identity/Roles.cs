using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Identity;

/// <summary>A tenant role as loaded from the database.</summary>
public sealed record RoleInfo(
    Guid Id, string Code, LocalizedText Name, LocalizedText? Description, string Scope, bool IsSystem, bool IsActive,
    IReadOnlySet<string> Permissions);

/// <summary>
/// The tenant's roles at one point in time. Roles live in the tenant database: system roles are seeded from the
/// configuration package, the others are created by administrators.
/// </summary>
public sealed class TenantRoleSet(IEnumerable<RoleInfo> roles)
{
    private readonly Dictionary<string, RoleInfo> _byCode = roles.ToDictionary(r => r.Code, StringComparer.Ordinal);

    public IReadOnlyCollection<RoleInfo> All => _byCode.Values;
    public RoleInfo? Get(string? code) => code is not null && _byCode.TryGetValue(code, out var r) ? r : null;
    public RoleInfo? Active(string? code) => Get(code) is { IsActive: true } r ? r : null;

    /// <summary>Effective permissions of a set of roles: active roles only, restricted to tenant permissions in the platform catalog.</summary>
    public IReadOnlySet<string> PermissionsFor(IEnumerable<string> roleCodes, PlatformConfiguration platform)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in roleCodes)
            if (Active(code) is { } role)
                foreach (var p in role.Permissions)
                    if (platform.Permissions.Permissions.FirstOrDefault(d => d.Code == p) is { Scope: not "platform" }) result.Add(p);
        return result;
    }
}

/// <summary>Loads the current tenant's roles once per request (or job scope).</summary>
public interface IRoleDirectory
{
    /// <summary>The roles if they have already been loaded in this scope; otherwise null.</summary>
    TenantRoleSet? Loaded { get; }
    Task<TenantRoleSet> GetAsync(CancellationToken ct = default);
    /// <summary>Forget the loaded roles after a change so the next read sees it.</summary>
    void Invalidate();
}

public sealed class RoleDirectory(ITenantDbContext db) : IRoleDirectory
{
    public TenantRoleSet? Loaded { get; private set; }

    public async Task<TenantRoleSet> GetAsync(CancellationToken ct = default)
    {
        if (Loaded is not null) return Loaded;
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).ToListAsync(ct);
        Loaded = new TenantRoleSet(roles.Select(ToInfo));
        return Loaded;
    }

    public void Invalidate() => Loaded = null;

    public static RoleInfo ToInfo(Role r) => new(
        r.Id, r.Code, LocalizedJson.Read(r.NameJson) ?? new LocalizedText(), LocalizedJson.Read(r.DescriptionJson), r.Scope, r.IsSystem, r.IsActive,
        r.Permissions.Select(p => p.PermissionCode).ToHashSet(StringComparer.Ordinal));
}

/// <summary>Stores localized text (language code → text) in a single text column.</summary>
public static class LocalizedJson
{
    public static string Write(LocalizedText text) =>
        JsonSerializer.Serialize(text.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .ToDictionary(kv => kv.Key.ToLowerInvariant(), kv => kv.Value.Trim()), JsonDefaults.Options);

    public static string? WriteOrNull(LocalizedText? text) => text is null || text.Values.All(string.IsNullOrWhiteSpace) ? null : Write(text);

    public static LocalizedText? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonDefaults.Options);
        return values is null ? null : new LocalizedText(values);
    }
}

/// <summary>Keeps the seeded permission table of a tenant database in step with the platform permission catalog.</summary>
public static class PermissionSeeder
{
    public static async Task<int> SyncAsync(ITenantDbContext db, PlatformConfiguration platform, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Permissions.ToDictionaryAsync(p => p.Code, StringComparer.Ordinal, ct);
        var catalog = platform.Permissions.Permissions;
        var changes = 0;
        for (var i = 0; i < catalog.Count; i++)
        {
            var def = catalog[i];
            var name = LocalizedJson.Write(def.Name);
            var description = LocalizedJson.WriteOrNull(def.Description);
            if (!existing.TryGetValue(def.Code, out var row))
            {
                db.Permissions.Add(new Permission
                {
                    Code = def.Code, Module = def.Module, Scope = def.Scope, NameJson = name, DescriptionJson = description, SortOrder = i,
                    IsActive = true, UpdatedAt = now
                });
                changes++;
            }
            else if (row.Module != def.Module || row.Scope != def.Scope || row.NameJson != name || row.DescriptionJson != description
                     || row.SortOrder != i || !row.IsActive)
            {
                (row.Module, row.Scope, row.NameJson, row.DescriptionJson, row.SortOrder, row.IsActive, row.UpdatedAt) =
                    (def.Module, def.Scope, name, description, i, true, now);
                changes++;
            }
        }
        foreach (var removed in existing.Values.Where(p => p.IsActive && catalog.All(d => d.Code != p.Code)))
        {
            removed.IsActive = false;
            removed.UpdatedAt = now;
            changes++;
        }
        if (changes > 0) await db.SaveChangesAsync(ct);
        return changes;
    }
}

/// <summary>
/// Seeds the roles of a configuration package as system roles. Only roles that do not exist yet are added:
/// once seeded, roles are managed in the application and configuration changes never overwrite them.
/// </summary>
public static class RoleSeeder
{
    /// <summary>
    /// Grants newly introduced catalog permissions (PermissionDef.IntroducedIn) to the tenant's built-in roles as its
    /// configuration assigns them. Each permission is handled once per tenant (recorded in the audit trail), so permissions
    /// an administrator removes later are not added back.
    /// </summary>
    public static async Task<int> GrantIntroducedPermissionsAsync(ITenantDbContext db, TenantConfiguration config, PlatformConfiguration platform,
        DateTimeOffset now, CancellationToken ct)
    {
        var introduced = platform.Permissions.Permissions.Where(p => p.IntroducedIn is not null && p.Scope != "platform").Select(p => p.Code).ToList();
        if (introduced.Count == 0) return 0;
        var handled = (await db.AuditRecords.Where(a => a.Action == "permission.introduced" && a.EntityId != null && introduced.Contains(a.EntityId))
            .Select(a => a.EntityId!).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var pending = introduced.Where(c => !handled.Contains(c)).ToList();
        if (pending.Count == 0) return 0;
        var roles = await db.Roles.Include(r => r.Permissions).Where(r => r.IsSystem).ToListAsync(ct);
        var granted = 0;
        foreach (var code in pending)
        {
            var to = new List<string>();
            foreach (var role in roles)
                if (config.Permissions.Assignments.TryGetValue(role.Code, out var list) && list.Contains(code) && role.Permissions.All(p => p.PermissionCode != code))
                {
                    role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = code });
                    to.Add(role.Code);
                    granted++;
                }
            db.AuditRecords.Add(new AuditRecord
            {
                OccurredAt = now, UserName = "System", Action = "permission.introduced", EntityType = "Permission", EntityId = code,
                Details = System.Text.Json.JsonSerializer.Serialize(new { roles = to })
            });
        }
        await db.SaveChangesAsync(ct);
        return granted;
    }

    public static async Task<int> SeedMissingAsync(ITenantDbContext db, TenantConfiguration config, PlatformConfiguration platform,
        string actor, DateTimeOffset now, CancellationToken ct)
    {
        var existing = (await db.Roles.Select(r => r.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var grantable = platform.Permissions.Permissions.Where(p => p.Scope != "platform").Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        var added = 0;
        foreach (var def in config.Roles.Roles.Where(r => !existing.Contains(r.Code)))
        {
            var role = new Role
            {
                Code = def.Code, NameJson = LocalizedJson.Write(def.Name), DescriptionJson = LocalizedJson.WriteOrNull(def.Description),
                Scope = def.Scope, IsSystem = true, IsActive = true, CreatedAt = now, CreatedBy = actor
            };
            var permissions = config.Permissions.Assignments.TryGetValue(def.Code, out var list) ? list : [];
            role.Permissions = permissions.Where(grantable.Contains).Distinct().Select(p => new RolePermission { RoleId = role.Id, PermissionCode = p }).ToList();
            db.Roles.Add(role);
            added++;
        }
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }
}
