using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Identity;

public sealed record LoginRequest(string UserName, string Password);

public sealed record CurrentUserDto(
    Guid Id, string UserName, string FullName, string? Email, string? Phone, string? TenantId, bool IsPlatformAdmin,
    string? PreferredLanguage, int? PreferredPageSize, IReadOnlyList<CodeLabel> Roles, IReadOnlyList<string> Permissions, CodeLabel? Unit);

public sealed record LoginResult(string AccessToken, DateTimeOffset ExpiresAt, CurrentUserDto User, string RefreshToken, DateTimeOffset RefreshExpiresAt);

public sealed record PreferencesRequest(string? PreferredLanguage, int? PreferredPageSize);

public sealed class AuthService(
    ITenantContext tenant, ITenantDbContext db, IPlatformDbContext platformDb, IPasswordHasher hasher, ITokenService tokens,
    PlatformConfiguration platform, ITenantConfigurationProvider configs, IUserContextAccessor userContext, ICurrentUser currentUser,
    LabelsFactory labelsFactory, IRoleDirectory roleDirectory, AuditService audit, IClock clock)
{
    public async Task<LoginResult> LoginTenantUserAsync(LoginRequest request, CancellationToken ct)
    {
        var tenantId = tenant.TenantId ?? throw new BusinessRuleException("tenant.required", "Tenant is required.");
        var config = await configs.GetActiveAsync(tenantId, ct);
        var labels = labelsFactory.For(config);
        var name = request.UserName.Trim().ToLowerInvariant();
        var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.UserName == name, ct);
        var now = clock.UtcNow;

        if (user is null || !user.IsActive) throw new UnauthorizedException(labels.Message("invalidCredentials"), "auth.invalid");
        if (user.LockoutEnd > now) throw new UnauthorizedException(labels.Message("accountLocked"), "auth.locked");
        if (!hasher.Verify(user.PasswordHash, request.Password))
        {
            user.FailedLoginCount++;
            if (user.FailedLoginCount >= platform.Security.Lockout.MaxFailedAttempts)
            {
                user.LockoutEnd = now.AddMinutes(platform.Security.Lockout.LockoutMinutes);
                user.FailedLoginCount = 0;
                audit.Record("auth.lockout", "User", user.Id.ToString(), null, user.Id, user.UserName);
            }
            audit.Record("auth.failed", "User", user.Id.ToString(), null, user.Id, user.UserName);
            await db.SaveChangesAsync(ct);
            throw new UnauthorizedException(labels.Message("invalidCredentials"), "auth.invalid");
        }

        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        user.LastLoginAt = now;
        audit.Record("auth.login", "User", user.Id.ToString(), null, user.Id, user.UserName);
        await db.SaveChangesAsync(ct);

        var dto = await BuildTenantUserDtoAsync(user, config, labels.Language, ct);
        return await IssueAsync(new TokenSubject(user.Id, user.UserName, user.FullName, tenantId, false), dto, ct);
    }

    public async Task<LoginResult> LoginPlatformUserAsync(LoginRequest request, CancellationToken ct)
    {
        var name = request.UserName.Trim().ToLowerInvariant();
        var user = await platformDb.PlatformUsers.FirstOrDefaultAsync(u => u.UserName == name, ct);
        var now = clock.UtcNow;
        if (user is null || !user.IsActive) throw new UnauthorizedException("The user name or password is incorrect.", "auth.invalid");
        if (user.LockoutEnd > now) throw new UnauthorizedException("The account is temporarily locked. Try again later.", "auth.locked");
        if (!hasher.Verify(user.PasswordHash, request.Password))
        {
            user.FailedLoginCount++;
            if (user.FailedLoginCount >= platform.Security.Lockout.MaxFailedAttempts)
            {
                user.LockoutEnd = now.AddMinutes(platform.Security.Lockout.LockoutMinutes);
                user.FailedLoginCount = 0;
            }
            await platformDb.SaveChangesAsync(ct);
            throw new UnauthorizedException("The user name or password is incorrect.", "auth.invalid");
        }
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        user.LastLoginAt = now;
        platformDb.PlatformAudit.Add(new PlatformAuditRecord { OccurredAt = now, UserName = user.UserName, Action = "platform.login", IpAddress = currentUser.IpAddress });
        await platformDb.SaveChangesAsync(ct);
        return await IssueAsync(new TokenSubject(user.Id, user.UserName, user.FullName, null, true), PlatformDto(user), ct);
    }

    private static readonly TimeSpan RotationGrace = TimeSpan.FromSeconds(30);

    public async Task<LoginResult> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var hash = tokens.Hash(refreshToken);
        var now = clock.UtcNow;
        var stored = await platformDb.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        // Rotation: each refresh token is single-use. A short grace window tolerates parallel refreshes
        // (several open tabs) that present the token that was just rotated; logout revocations get no grace.
        var inGrace = stored is { RevokedReason: "rotated" } && stored.RevokedAt > now - RotationGrace;
        if (stored is null || (stored.RevokedAt is not null && !inGrace) || stored.ExpiresAt <= now) throw new UnauthorizedException("The session has expired.", "auth.expired");
        if (stored.RevokedAt is null) { stored.RevokedAt = now; stored.RevokedReason = "rotated"; }

        if (stored.TenantId is null)
        {
            var pu = await platformDb.PlatformUsers.FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);
            if (pu is null || !pu.IsActive) throw new UnauthorizedException("The session has expired.", "auth.expired");
            return await IssueAsync(new TokenSubject(pu.Id, pu.UserName, pu.FullName, null, true), PlatformDto(pu), ct);
        }

        if (tenant.TenantId != stored.TenantId) throw new ForbiddenException("The request tenant does not match your session.", "tenant.mismatch");
        var user = await db.Users.AsNoTracking().Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);
        if (user is null || !user.IsActive) throw new UnauthorizedException("The session has expired.", "auth.expired");
        var config = await configs.GetActiveAsync(stored.TenantId, ct);
        var dto = await BuildTenantUserDtoAsync(user, config, labelsFactory.For(config).Language, ct);
        return await IssueAsync(new TokenSubject(user.Id, user.UserName, user.FullName, stored.TenantId, false), dto, ct);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) return;
        var hash = tokens.Hash(refreshToken);
        var stored = await platformDb.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null) return;
        if (stored.RevokedAt is null) { stored.RevokedAt = clock.UtcNow; stored.RevokedReason = "logout"; }
        else stored.RevokedReason = "logout";
        await platformDb.SaveChangesAsync(ct);
    }

    public async Task<CurrentUserDto> GetCurrentUserAsync(CancellationToken ct)
    {
        if (currentUser.IsPlatformAdmin)
        {
            var pu = await platformDb.PlatformUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == currentUser.UserId, ct)
                     ?? throw new UnauthorizedException();
            return PlatformDto(pu);
        }
        var ctx = await userContext.GetAsync(ct);
        var user = await db.Users.AsNoTracking().Include(u => u.Roles).FirstAsync(u => u.Id == ctx.UserId, ct);
        return await BuildTenantUserDtoAsync(user, ctx.Config, labelsFactory.For(ctx.Config).Language, ct);
    }

    public async Task<CurrentUserDto> UpdatePreferencesAsync(PreferencesRequest request, CancellationToken ct)
    {
        var ctx = await userContext.GetAsync(ct);
        var user = await db.Users.Include(u => u.Roles).FirstAsync(u => u.Id == ctx.UserId, ct);
        if (request.PreferredLanguage is not null)
        {
            if (!ctx.Config.Tenant.SupportedLanguages.Contains(request.PreferredLanguage))
                throw new BusinessRuleException("language.notSupported", "The language is not enabled for this institution.");
            user.PreferredLanguage = request.PreferredLanguage;
        }
        if (request.PreferredPageSize is { } size)
        {
            if (!ctx.Config.Ui.Listing.PageSizeOptions.Contains(size))
                throw new BusinessRuleException("pageSize.invalid", "The page size is not one of the allowed options.");
            user.PreferredPageSize = size;
        }
        await db.SaveChangesAsync(ct);
        return await BuildTenantUserDtoAsync(user, ctx.Config, labelsFactory.For(ctx.Config).Language, ct);
    }

    public static IReadOnlyList<string> PasswordPolicyErrors(string password, PasswordPolicy policy)
    {
        var errors = new List<string>();
        if (password.Length < policy.MinLength) errors.Add($"at least {policy.MinLength} characters");
        if (policy.RequireUppercase && !password.Any(char.IsUpper)) errors.Add("an uppercase letter");
        if (policy.RequireLowercase && !password.Any(char.IsLower)) errors.Add("a lowercase letter");
        if (policy.RequireDigit && !password.Any(char.IsDigit)) errors.Add("a digit");
        if (policy.RequireSymbol && password.All(char.IsLetterOrDigit)) errors.Add("a symbol");
        return errors;
    }

    private async Task<CurrentUserDto> BuildTenantUserDtoAsync(User user, TenantConfiguration config, string language, CancellationToken ct)
    {
        var chain = config.LanguageChain(language);
        var roleSet = await roleDirectory.GetAsync(ct);
        var roles = user.Roles.Select(r => r.RoleCode).Where(r => roleSet.Active(r) is not null).ToList();
        var unit = config.Unit(user.UnitCode);
        return new CurrentUserDto(user.Id, user.UserName, user.FullName, user.Email, user.Phone, user.TenantId, false,
            user.PreferredLanguage, user.PreferredPageSize,
            roles.Select(r => new CodeLabel(r, LocalizedTextResolver.Resolve(roleSet.Get(r)!.Name, chain))).ToList(),
            roleSet.PermissionsFor(roles, platform).OrderBy(p => p, StringComparer.Ordinal).ToList(),
            unit is null ? null : new CodeLabel(unit.Code, LocalizedTextResolver.Resolve(unit.Name, chain)));
    }

    private static CurrentUserDto PlatformDto(PlatformUser u) =>
        new(u.Id, u.UserName, u.FullName, u.Email, null, null, true, "en", null, [], ["platform.tenants"], null);

    private async Task<LoginResult> IssueAsync(TokenSubject subject, CurrentUserDto dto, CancellationToken ct)
    {
        var (access, expires) = tokens.CreateAccessToken(subject, platform.Security.Session.AccessTokenMinutes);
        var refresh = tokens.CreateOpaqueToken();
        var refreshExpires = clock.UtcNow.AddHours(platform.Security.Session.RefreshTokenHours);
        platformDb.RefreshTokens.Add(new RefreshToken
        {
            TokenHash = tokens.Hash(refresh), UserId = subject.UserId, TenantId = subject.TenantId,
            CreatedAt = clock.UtcNow, ExpiresAt = refreshExpires
        });
        await platformDb.SaveChangesAsync(ct);
        return new LoginResult(access, expires, dto, refresh, refreshExpires);
    }
}
