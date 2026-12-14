using Gcmp.Application.Abstractions;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Localization;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Identity;

/// <summary>The authenticated tenant user for the current request, with roles and effective permissions.</summary>
public sealed class UserContext
{
    public required Guid UserId { get; init; }
    public required string UserName { get; init; }
    public required string FullName { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? UnitCode { get; init; }
    public string? PreferredLanguage { get; init; }
    public int? PreferredPageSize { get; init; }
    public required IReadOnlySet<string> Roles { get; init; }
    public required IReadOnlySet<string> Permissions { get; init; }
    /// <summary>The user's unit and its descendants. Grants case visibility only for unit-scoped roles; always used for task pools.</summary>
    public required IReadOnlySet<string> UnitSubtree { get; init; }
    public required TenantConfiguration Config { get; init; }
    /// <summary>The tenant's roles (from the database) as loaded for this request.</summary>
    public required TenantRoleSet RoleSet { get; init; }

    public bool HasScope(string scope) => Roles.Any(r => RoleSet.Active(r)?.Scope == scope);
    public bool Has(string permission) => Permissions.Contains(permission);

    public void Require(string permission)
    {
        if (!Has(permission)) throw new ForbiddenException();
    }
}

public interface IUserContextAccessor
{
    Task<UserContext> GetAsync(CancellationToken ct = default);
}

public sealed class UserContextAccessor(
    ICurrentUser current, ITenantContext tenant, ITenantDbContext db,
    ITenantConfigurationProvider configs, IRoleDirectory roleDirectory, PlatformConfiguration platform) : IUserContextAccessor
{
    private UserContext? _context;

    public async Task<UserContext> GetAsync(CancellationToken ct = default)
    {
        if (_context is not null) return _context;
        if (!current.IsAuthenticated || current.IsPlatformAdmin || current.UserId is null || current.TenantId is null)
            throw new UnauthorizedException();
        if (tenant.TenantId != current.TenantId)
            throw new ForbiddenException("The request tenant does not match your account.", "tenant.mismatch");

        var user = await db.Users.AsNoTracking().Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == current.UserId, ct);
        if (user is null || !user.IsActive) throw new UnauthorizedException("The account is not active.", "account.inactive");

        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var roleSet = await roleDirectory.GetAsync(ct);
        var roles = user.Roles.Select(r => r.RoleCode).Where(r => roleSet.Active(r) is not null).ToHashSet(StringComparer.Ordinal);
        _context = new UserContext
        {
            UserId = user.Id,
            UserName = user.UserName,
            FullName = user.FullName,
            Email = user.Email,
            Phone = user.Phone,
            UnitCode = user.UnitCode,
            PreferredLanguage = user.PreferredLanguage,
            PreferredPageSize = user.PreferredPageSize,
            Roles = roles,
            Permissions = roleSet.PermissionsFor(roles, platform),
            UnitSubtree = config.UnitSubtree(user.UnitCode),
            Config = config,
            RoleSet = roleSet
        };
        return _context;
    }
}

/// <summary>Creates <see cref="Labels"/> for the language of the current request.</summary>
public sealed class LabelsFactory(IRequestLanguage language, IRoleDirectory roles)
{
    public string? Requested => language.Requested;
    public Labels For(TenantConfiguration config) => new(config, config.ResolveLanguage(language.Requested)) { RoleSet = roles.Loaded };
    public Labels For(TenantConfiguration config, string? preferredLanguage) =>
        new(config, config.ResolveLanguage(preferredLanguage)) { RoleSet = roles.Loaded };
}
