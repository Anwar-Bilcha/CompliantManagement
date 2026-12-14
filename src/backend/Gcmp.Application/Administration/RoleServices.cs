using System.Text.RegularExpressions;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Common;
using Gcmp.Application.Complaints;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Administration;

// =========================================================================
// Roles: administrators create roles by choosing permissions from the seeded catalog
// =========================================================================
public sealed class RoleListQuery : ListQuery
{
    public bool? Active { get; set; }
    /// <summary>system | custom</summary>
    public string? Type { get; set; }
}

public sealed record RoleSummary(Guid Id, string Code, string Name, string? Description, string Scope, bool IsSystem, bool IsActive,
    int PermissionCount, int UserCount, DateTimeOffset CreatedAt, DateTimeOffset? ModifiedAt);

public sealed record RoleDetail(Guid Id, string Code, string DisplayName, IReadOnlyDictionary<string, string> Name, IReadOnlyDictionary<string, string>? Description,
    string Scope, bool IsSystem, bool IsActive, IReadOnlyList<string> Permissions, int UserCount, string ConcurrencyStamp,
    DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy);

public sealed record SaveRoleRequest(string? Code, Dictionary<string, string>? Name, Dictionary<string, string>? Description, string? Scope,
    List<string>? Permissions, string? ConcurrencyStamp);

public sealed record PermissionItem(string Code, string Label, string? Description);
public sealed record PermissionGroup(CodeLabel Module, IReadOnlyList<PermissionItem> Permissions);

public sealed class RoleAdminService(
    ITenantDbContext db, IUserContextAccessor users, IRoleDirectory roleDirectory, LabelsFactory labelsFactory, PlatformConfiguration platform,
    AuditService audit, IExportService exporter, IClock clock)
{
    /// <summary>Scopes an administrator can give a role (the configuration may also use "own" for system roles).</summary>
    public static readonly string[] AssignableScopes = ["assigned", "unit", "tenant"];

    private static readonly string[] SortFields = ["name", "code", "scope", "isActive", "isSystem", "permissionCount", "userCount", "createdAt", "modifiedAt"];
    private static readonly Regex CodePattern = new("^[a-z][a-z0-9-]{2,49}$", RegexOptions.CultureInvariant);
    private const int NameMax = 100;
    private const int DescriptionMax = 300;

    private async Task<(UserContext U, Labels L)> AdminAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("admin.roles");
        return (u, labelsFactory.For(u.Config));
    }

    // ------------------------------------------------------------------ Permission catalog

    /// <summary>The seeded permissions a tenant role can grant, grouped by module, in the user's language.</summary>
    public async Task<IReadOnlyList<PermissionGroup>> PermissionGroupsAsync(CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var permissions = await GrantableAsync(u.Config, ct);
        return Group(permissions, l);
    }

    private async Task<List<Permission>> GrantableAsync(TenantConfiguration config, CancellationToken ct) =>
        (await db.Permissions.AsNoTracking().Where(p => p.IsActive && p.Scope != "platform").OrderBy(p => p.SortOrder).ToListAsync(ct))
        .Where(p => config.IsModuleEnabled(p.Module)).ToList();

    private IReadOnlyList<PermissionGroup> Group(IEnumerable<Permission> permissions, Labels l)
    {
        var moduleOrder = platform.Features.Modules.Select((m, i) => (m.Code, i)).ToDictionary(x => x.Code, x => x.i);
        return permissions
            .GroupBy(p => p.Module)
            .OrderBy(g => moduleOrder.GetValueOrDefault(g.Key, int.MaxValue))
            .Select(g =>
            {
                var module = platform.Features.Modules.FirstOrDefault(m => m.Code == g.Key);
                var label = module is null ? g.Key : l.T(module.Name);
                return new PermissionGroup(new CodeLabel(g.Key, label.Length > 0 ? label : g.Key),
                    g.OrderBy(p => p.SortOrder).Select(p => new PermissionItem(p.Code, PermissionLabel(p, l), l.TOrNull(LocalizedJson.Read(p.DescriptionJson)))).ToList());
            })
            .ToList();
    }

    private static string PermissionLabel(Permission p, Labels l) => l.T(LocalizedJson.Read(p.NameJson)) is { Length: > 0 } s ? s : p.Code;

    // ------------------------------------------------------------------ Listing

    private async Task<List<RoleSummary>> SummariesAsync(RoleListQuery q, Labels l, CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).ToListAsync(ct);
        var counts = await UserCountsAsync(ct);
        IEnumerable<RoleSummary> rows = roles.Select(r => Summary(r, l, counts.GetValueOrDefault(r.Code)));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            rows = rows.Where(r => r.Name.Contains(s, StringComparison.CurrentCultureIgnoreCase) || r.Code.Contains(s, StringComparison.OrdinalIgnoreCase));
        }
        if (q.Active is { } active) rows = rows.Where(r => r.IsActive == active);
        if (q.Type == "system") rows = rows.Where(r => r.IsSystem);
        else if (q.Type == "custom") rows = rows.Where(r => !r.IsSystem);

        var sort = q.ParseSort(SortFields).FirstOrDefault() ?? new SortSpec("name", false);
        Func<RoleSummary, object?> key = sort.Field switch
        {
            "code" => r => r.Code,
            "scope" => r => r.Scope,
            "isActive" => r => r.IsActive,
            "isSystem" => r => r.IsSystem,
            "permissionCount" => r => r.PermissionCount,
            "userCount" => r => r.UserCount,
            "createdAt" => r => r.CreatedAt,
            "modifiedAt" => r => r.ModifiedAt,
            _ => r => r.Name
        };
        var comparer = Comparer<object?>.Create((a, b) => a is string sa && b is string sb
            ? string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase)
            : Comparer<object?>.Default.Compare(a, b));
        var ordered = sort.Descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);
        return ordered.ThenBy(r => r.Code, StringComparer.Ordinal).ToList();
    }

    public async Task<PagedResult<RoleSummary>> ListAsync(RoleListQuery q, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var (page, size) = q.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
        var all = await SummariesAsync(q, l, ct);
        return new PagedResult<RoleSummary>(all.Skip((page - 1) * size).Take(size).ToList(), page, size, all.Count);
    }

    public async Task<ExportFile> ExportAsync(RoleListQuery q, string format, string scope, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        IEnumerable<RoleSummary> rows = await SummariesAsync(q, l, ct);
        if (scope == "page")
        {
            var (page, size) = q.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
            rows = rows.Skip((page - 1) * size).Take(size);
        }
        var data = rows.Take(u.Config.Ui.Listing.MaxExportRows).Select(r => new object?[]
        {
            r.Name, r.Code, l.Message($"roleScope.{r.Scope}"), l.Message(r.IsSystem ? "roleType.system" : "roleType.custom"),
            r.PermissionCount, r.UserCount, r.IsActive ? l.Message("yes") : l.Message("no")
        }).ToList();
        var columns = new[] { "col.role", "col.code", "col.scope", "col.roleType", "col.permissionCount", "col.userCount", "col.active" }
            .Select(k => new ExportColumn(l.Message(k))).ToList();
        return exporter.Export(ExportBuilder.Document(l, u, l.Message("export.roles"), columns, data, clock.UtcNow), format);
    }

    // ------------------------------------------------------------------ Detail and changes

    public async Task<RoleDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var (_, l) = await AdminAsync(ct);
        var role = await db.Roles.AsNoTracking().Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException();
        return await DetailAsync(role, l, ct);
    }

    public async Task<RoleDetail> CreateAsync(SaveRoleRequest r, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var errors = new List<FieldError>();
        var code = (r.Code ?? "").Trim().ToLowerInvariant();
        if (code.Length == 0) errors.Add(l.Error("code", "required"));
        else if (!CodePattern.IsMatch(code)) errors.Add(l.Error("code", "roleCodePattern"));
        else if (await db.Roles.AnyAsync(x => x.Code == code, ct)) errors.Add(l.Error("code", "duplicateRoleCode"));
        var (name, description, scopeValue, permissions) = await ValidateAsync(r, null, u, l, errors, ct);
        if (errors.Count > 0) throw new ValidationFailedException(errors, l.Message("validationFailed"));

        var now = clock.UtcNow;
        var role = new Role
        {
            Code = code, NameJson = LocalizedJson.Write(name), DescriptionJson = LocalizedJson.WriteOrNull(description), Scope = scopeValue,
            IsSystem = false, IsActive = true, CreatedAt = now, CreatedBy = u.UserName
        };
        role.Permissions = permissions.Select(p => new RolePermission { RoleId = role.Id, PermissionCode = p }).ToList();
        db.Roles.Add(role);
        audit.Record("role.created", "Role", role.Id.ToString(), new { role.Code, scope = scopeValue, permissions });
        await db.SaveChangesAsync(ct);
        roleDirectory.Invalidate();
        return await DetailAsync(role, l, ct);
    }

    public async Task<RoleDetail> UpdateAsync(Guid id, SaveRoleRequest r, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var role = await db.Roles.Include(x => x.Permissions).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (r.ConcurrencyStamp is null || r.ConcurrencyStamp != role.ConcurrencyStamp)
            throw new ConflictException("role.stale", l.Message("roleStale"));
        var errors = new List<FieldError>();
        if (r.Code is not null && !string.Equals(r.Code.Trim(), role.Code, StringComparison.OrdinalIgnoreCase))
            errors.Add(l.Error("code", "roleCodeFixed"));
        var (name, description, scopeValue, permissions) = await ValidateAsync(r, role, u, l, errors, ct);
        if (errors.Count == 0 && LosesRoleManagement(u, role.Code, permissions))
            errors.Add(l.Error("permissions", "roleSelfLockout"));
        if (errors.Count > 0) throw new ValidationFailedException(errors, l.Message("validationFailed"));

        var before = role.Permissions.Select(p => p.PermissionCode).ToHashSet(StringComparer.Ordinal);
        var added = permissions.Where(p => !before.Contains(p)).ToList();
        var removed = before.Where(p => !permissions.Contains(p)).OrderBy(p => p, StringComparer.Ordinal).ToList();
        db.RolePermissions.RemoveRange(role.Permissions.Where(p => removed.Contains(p.PermissionCode)));
        foreach (var p in added) db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = p });
        role.NameJson = LocalizedJson.Write(name);
        role.DescriptionJson = LocalizedJson.WriteOrNull(description);
        var scopeChanged = role.Scope != scopeValue;
        role.Scope = scopeValue;
        Touch(role, u);
        audit.Record("role.updated", "Role", role.Id.ToString(), new { role.Code, added, removed, scope = scopeChanged ? scopeValue : null });
        await db.SaveChangesAsync(ct);
        roleDirectory.Invalidate();
        var saved = await db.Roles.AsNoTracking().Include(x => x.Permissions).FirstAsync(x => x.Id == id, ct);
        return await DetailAsync(saved, l, ct);
    }

    public async Task<RoleDetail> SetActiveAsync(Guid id, bool active, string? concurrencyStamp, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var role = await db.Roles.Include(x => x.Permissions).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (concurrencyStamp is not null && concurrencyStamp != role.ConcurrencyStamp)
            throw new ConflictException("role.stale", l.Message("roleStale"));
        if (role.IsActive == active) return await DetailAsync(role, l, ct);
        if (!active && role.IsSystem) throw new BusinessRuleException("role.system", l.Message("systemRoleDeactivate"));
        if (!active && LosesRoleManagement(u, role.Code, [])) throw new BusinessRuleException("role.selfLockout", l.Message("roleSelfLockout"));
        role.IsActive = active;
        Touch(role, u);
        audit.Record(active ? "role.activated" : "role.deactivated", "Role", role.Id.ToString(), new { role.Code });
        await db.SaveChangesAsync(ct);
        roleDirectory.Invalidate();
        return await DetailAsync(role, l, ct);
    }

    // ------------------------------------------------------------------ Helpers

    private async Task<(LocalizedText Name, LocalizedText? Description, string Scope, List<string> Permissions)> ValidateAsync(
        SaveRoleRequest r, Role? existing, UserContext u, Labels l, List<FieldError> errors, CancellationToken ct)
    {
        var languages = u.Config.Tenant.SupportedLanguages;
        var defaultLanguage = u.Config.Tenant.DefaultLanguage;

        var name = CleanTexts(r.Name, languages, "name", NameMax, l, errors);
        if (!name.TryGetValue(defaultLanguage, out var defaultName) || defaultName.Length < 2)
            errors.Add(l.Error($"name.{defaultLanguage}", "required"));
        else
        {
            var others = await db.Roles.AsNoTracking().Where(x => existing == null || x.Id != existing.Id).Select(x => x.NameJson).ToListAsync(ct);
            if (others.Select(LocalizedJson.Read).Any(n => n is not null && n.TryGetValue(defaultLanguage, out var v)
                    && string.Equals(v.Trim(), defaultName, StringComparison.CurrentCultureIgnoreCase)))
                errors.Add(l.Error($"name.{defaultLanguage}", "duplicateRoleName"));
        }
        var description = CleanTexts(r.Description, languages, "description", DescriptionMax, l, errors);

        var scope = (r.Scope ?? "").Trim();
        var allowedScopes = existing is not null && !AssignableScopes.Contains(existing.Scope) ? [.. AssignableScopes, existing.Scope] : AssignableScopes;
        if (scope.Length == 0) errors.Add(l.Error("scope", "required"));
        else if (!allowedScopes.Contains(scope)) errors.Add(l.Error("scope", "invalidOption"));

        var requested = (r.Permissions ?? []).Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var grantable = (await GrantableAsync(u.Config, ct)).Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        // A permission the role already has stays allowed even if its module was switched off since.
        var kept = existing?.Permissions.Select(p => p.PermissionCode).ToHashSet(StringComparer.Ordinal) ?? [];
        var known = await db.Permissions.AsNoTracking().Where(p => p.Scope != "platform").Select(p => p.Code).ToListAsync(ct);
        if (requested.Count == 0) errors.Add(l.Error("permissions", "permissionsRequired"));
        else if (requested.Any(p => !grantable.Contains(p) && !(kept.Contains(p) && known.Contains(p))))
            errors.Add(l.Error("permissions", "invalidOption"));

        return (name, description.Count == 0 ? null : description, scope, requested);
    }

    private static LocalizedText CleanTexts(Dictionary<string, string>? input, IReadOnlyList<string> languages, string field, int max, Labels l, List<FieldError> errors)
    {
        var result = new LocalizedText();
        foreach (var (language, raw) in input ?? [])
        {
            var lang = language.Trim().ToLowerInvariant();
            if (!languages.Contains(lang, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add(l.Error($"{field}.{lang}", "invalidOption"));
                continue;
            }
            var text = FieldValidator.Sanitize(raw ?? "", false).Trim();
            if (text.Length == 0) continue;
            if (text.Length > max) errors.Add(l.Error($"{field}.{lang}", "maxLength", new Dictionary<string, object?> { ["max"] = max }));
            result[lang] = text;
        }
        return result;
    }

    /// <summary>True when the change would leave the current user without the right to manage roles.</summary>
    private bool LosesRoleManagement(UserContext u, string roleCode, IReadOnlyCollection<string> newPermissions)
    {
        if (!u.Roles.Contains(roleCode)) return false;
        var remaining = u.RoleSet.All.Where(x => u.Roles.Contains(x.Code))
            .Select(x => x.Code == roleCode ? x with { Permissions = newPermissions.ToHashSet(StringComparer.Ordinal), IsActive = newPermissions.Count > 0 } : x);
        return !new TenantRoleSet(remaining).PermissionsFor(u.Roles, platform).Contains("admin.roles");
    }

    private void Touch(Role role, UserContext u)
    {
        role.ModifiedAt = clock.UtcNow;
        role.ModifiedBy = u.UserName;
        role.ConcurrencyStamp = Guid.NewGuid().ToString("N");
    }

    private async Task<Dictionary<string, int>> UserCountsAsync(CancellationToken ct) =>
        await db.UserRoles.AsNoTracking().GroupBy(x => x.RoleCode).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, StringComparer.Ordinal, ct);

    private static RoleSummary Summary(Role r, Labels l, int userCount)
    {
        var name = LocalizedJson.Read(r.NameJson);
        return new RoleSummary(r.Id, r.Code, l.T(name) is { Length: > 0 } n ? n : r.Code, l.TOrNull(LocalizedJson.Read(r.DescriptionJson)), r.Scope,
            r.IsSystem, r.IsActive, r.Permissions.Count, userCount, r.CreatedAt, r.ModifiedAt);
    }

    private async Task<RoleDetail> DetailAsync(Role r, Labels l, CancellationToken ct)
    {
        var userCount = await db.UserRoles.CountAsync(x => x.RoleCode == r.Code, ct);
        var name = LocalizedJson.Read(r.NameJson) ?? new LocalizedText();
        return new RoleDetail(r.Id, r.Code, l.T(name) is { Length: > 0 } n ? n : r.Code, name, LocalizedJson.Read(r.DescriptionJson), r.Scope, r.IsSystem,
            r.IsActive, r.Permissions.Select(p => p.PermissionCode).OrderBy(p => p, StringComparer.Ordinal).ToList(), userCount, r.ConcurrencyStamp,
            r.CreatedAt, r.CreatedBy, r.ModifiedAt, r.ModifiedBy);
    }
}
