using Gcmp.Application.Abstractions;
using Gcmp.Application.Common;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Lookups;

public sealed class LookupQuery : ListQuery
{
    public string? Parent { get; set; }
    public string? Role { get; set; }
    /// <summary>For organization-units: comma-separated unit types to offer (e.g. "branch-office").</summary>
    public string? Types { get; set; }
}

/// <summary>
/// The single source of selectable values for every categorical field. Values come only from
/// tenant configuration or controlled reference data — never from free text.
/// </summary>
public sealed class LookupService(
    ITenantContext tenant, ITenantConfigurationProvider configs, LabelsFactory labelsFactory,
    ITenantDbContext db, PlatformConfiguration platform, IUserContextAccessor userContext, IRoleDirectory roles)
{
    private static readonly string[] PublicSystemSources = ["complaint-types", "categories", "subcategories", "organization-units", "languages"];

    public async Task<PagedResult<OptionDto>> GetAsync(string list, LookupQuery query, bool publicOnly, CancellationToken ct)
    {
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var labels = labelsFactory.For(config);
        var (page, size) = query.Normalize(50, 500);

        if (publicOnly && !PublicSystemSources.Contains(list) && config.List(list) is not { Public: true })
            throw new NotFoundException("Unknown list.");
        if (!publicOnly) await userContext.GetAsync(ct);

        if (list == "users")
            return await UsersAsync(config, labels, query, page, size, ct);
        if (list == "roles")
        {
            // Roles are managed in the database: only active roles can be selected.
            var roleSet = await roles.GetAsync(ct);
            var roleOptions = roleSet.All.Where(r => r.IsActive)
                .Select(r => new OptionDto(r.Code, labels.T(r.Name), null, labels.TOrNull(r.Description)))
                .Where(o => string.IsNullOrWhiteSpace(query.Search) || o.Label.Contains(query.Search.Trim(), StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
            return new PagedResult<OptionDto>(roleOptions.Skip((page - 1) * size).Take(size).ToList(), page, size, roleOptions.Count);
        }

        var types = string.IsNullOrWhiteSpace(query.Types) ? null : query.Types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var options = Options(config, labels, list, query.Parent, types) ?? throw new NotFoundException("Unknown list.");
        if (!string.IsNullOrWhiteSpace(query.Search))
            options = options.Where(o => o.Label.Contains(query.Search.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        var total = options.Count;
        return new PagedResult<OptionDto>(options.Skip((page - 1) * size).Take(size).ToList(), page, size, total);
    }

    private List<OptionDto>? Options(TenantConfiguration c, Labels l, string list, string? parent, string[]? unitTypes) => list switch
    {
        "organization-units" when unitTypes is not null => c.Organization.Units.Where(u => u.Active && unitTypes.Contains(u.Type) && (parent is null || u.Parent == parent))
            .Select(u => new OptionDto(u.Code, l.T(u.Name), u.Parent)).ToList(),
        "complaint-types" => c.ComplaintCategories.ComplaintTypes.Where(t => t.Active)
            .Select(t => new OptionDto(t.Code, l.T(t.Label), null, l.TOrNull(t.Description))).ToList(),
        "categories" => c.ComplaintCategories.Categories.Where(x => x.Active && (parent is null || x.ComplaintType == parent))
            .Select(x => new OptionDto(x.Code, l.T(x.Label), x.ComplaintType, l.TOrNull(x.Description))).ToList(),
        "subcategories" => (c.Category(parent)?.Subcategories ?? []).Where(s => s.Active)
            .Select(s => new OptionDto(s.Code, l.T(s.Label), parent)).ToList(),
        "organization-units" => c.Organization.Units.Where(u => u.Active && (parent is null || u.Parent == parent))
            .Select(u => new OptionDto(u.Code, l.T(u.Name), u.Parent)).ToList(),
        "statuses" => c.Workflows.Statuses.Select(s => new OptionDto(s.Code, l.T(s.Label), null, null, s.Tone)).ToList(),
        "languages" => c.Tenant.SupportedLanguages.Select(code => platform.FindLanguage(code))
            .Where(x => x is not null).Select(x => new OptionDto(x!.Code, x.NativeName, null, x.Name)).ToList(),
        _ => c.List(list) is { } rl
            ? rl.Items.Where(i => i.Active && (parent is null || rl.ParentList is null || i.Parent == parent))
                .Select(i => new OptionDto(i.Code, l.T(i.Label), i.Parent, null, i.Tone)).ToList()
            : null
    };

    private async Task<PagedResult<OptionDto>> UsersAsync(TenantConfiguration c, Labels l, LookupQuery q, int page, int size, CancellationToken ct)
    {
        var users = db.Users.AsNoTracking().Where(u => u.IsActive && !u.IsCitizen);
        if (!string.IsNullOrWhiteSpace(q.Role)) users = users.Where(u => u.Roles.Any(r => r.RoleCode == q.Role));
        if (!string.IsNullOrWhiteSpace(q.Parent)) users = users.Where(u => u.UnitCode == q.Parent);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            users = users.Where(u => u.FullName.ToLower().Contains(s) || u.UserName.Contains(s));
        }
        var total = await users.CountAsync(ct);
        var items = await users.OrderBy(u => u.FullName).Skip((page - 1) * size).Take(size)
            .Select(u => new { u.Id, u.FullName, u.UnitCode }).ToListAsync(ct);
        return new PagedResult<OptionDto>(
            items.Select(u => new OptionDto(u.Id.ToString(), u.FullName, u.UnitCode, l.Unit(u.UnitCode)?.Label)).ToList(), page, size, total);
    }
}

/// <summary>Server-side check that a submitted categorical value belongs to the authorized option set.</summary>
public sealed class OptionValidator(ITenantDbContext db, IRoleDirectory roles)
{
    public async Task<bool> IsValidAsync(TenantConfiguration c, FieldOptionsDef options, string value, string? parent, CancellationToken ct)
    {
        switch (options.List)
        {
            case "users":
                if (!Guid.TryParse(value, out var id)) return false;
                var q = db.Users.AsNoTracking().Where(u => u.Id == id && u.IsActive);
                if (options.Role is not null) q = q.Where(u => u.Roles.Any(r => r.RoleCode == options.Role));
                return await q.AnyAsync(ct);
            case "organization-units":
                return c.Unit(value) is { Active: true } unit && (options.UnitTypes is not { Count: > 0 } types || types.Contains(unit.Type));
            case "complaint-types": return c.ComplaintType(value) is { Active: true };
            case "categories": return c.Category(value) is { Active: true } cat && (parent is null || cat.ComplaintType == parent);
            case "subcategories": return c.Category(parent)?.Subcategories.Any(s => s.Code == value && s.Active) == true;
            case "roles": return (await roles.GetAsync(ct)).Active(value) is not null;
            case "statuses": return c.Status(value) is not null;
            case "languages": return c.Tenant.SupportedLanguages.Contains(value);
            default:
                var list = c.List(options.List);
                var item = list?.Items.FirstOrDefault(i => i.Code == value && i.Active);
                if (item is null) return false;
                return list!.ParentList is null || options.DependsOn is null || item.Parent == parent;
        }
    }
}
