using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Application.Localization;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gcmp.Application.Identity;

public sealed record LoginRequest(string UserName, string Password);

public sealed record CurrentUserDto(
    Guid Id, string UserName, string FullName, string? Email, string? Phone, string? TenantId, bool IsPlatformAdmin,
    string? PreferredLanguage, int? PreferredPageSize, IReadOnlyList<CodeLabel> Roles, IReadOnlyList<string> Permissions, CodeLabel? Unit);

public sealed record LoginResult(string AccessToken, DateTimeOffset ExpiresAt, CurrentUserDto User, string RefreshToken, DateTimeOffset RefreshExpiresAt,
    IReadOnlyList<string>? RecoveryCodes = null);

public sealed record PreferencesRequest(string? PreferredLanguage, int? PreferredPageSize);

public sealed class AuthService(
    ITenantContext tenant, ITenantDbContext db, IPlatformDbContext platformDb, IPasswordHasher hasher, ITokenService tokens,
    PlatformConfiguration platform, ITenantConfigurationProvider configs, IUserContextAccessor userContext, ICurrentUser currentUser,
    LabelsFactory labelsFactory, IRoleDirectory roleDirectory, AuditService audit, MfaService mfa, IRequestLanguage requestLanguage,
    Microsoft.Extensions.Logging.ILogger<AuthService> logger, IClock clock)
{
    private const string MfaPurpose = "mfa-login";
    private const string PlatformIssuer = "GCMP Platform";

    public async Task<LoginOutcome> LoginTenantUserAsync(LoginRequest request, CancellationToken ct)
    {
        var tenantId = tenant.TenantId ?? throw new BusinessRuleException("tenant.required", "Tenant is required.");
        var config = await configs.GetActiveAsync(tenantId, ct);
        var labels = labelsFactory.For(config);
        var name = request.UserName.Trim().ToLowerInvariant();
        var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.UserName == name, ct);
        var now = clock.UtcNow;

        if (user is null || !user.IsActive || user.IsCitizen) throw new UnauthorizedException(labels.Message("invalidCredentials"), "auth.invalid");
        if (user.LockoutEnd > now) throw new UnauthorizedException(labels.Message("accountLocked"), "auth.locked");
        if (!hasher.Verify(user.PasswordHash, request.Password))
        {
            user.FailedLoginCount++;
            if (user.FailedLoginCount >= platform.Security.Lockout.MaxFailedAttempts)
            {
                user.LockoutEnd = now.AddMinutes(platform.Security.Lockout.LockoutMinutes);
                user.FailedLoginCount = 0;
                audit.Record("auth.lockout", "User", user.Id.ToString(), null, user.Id, user.UserName);
                logger.LogWarning("Account {User} of tenant {Tenant} locked after repeated failed sign-ins.", user.UserName, tenantId);
            }
            audit.Record("auth.failed", "User", user.Id.ToString(), null, user.Id, user.UserName);
            await db.SaveChangesAsync(ct);
            throw new UnauthorizedException(labels.Message("invalidCredentials"), "auth.invalid");
        }

        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        if (user.MfaEnabled || user.MfaRequired)
        {
            audit.Record("auth.password-verified", "User", user.Id.ToString(), new { mfa = user.MfaEnabled ? user.MfaMethod : "setup" }, user.Id, user.UserName);
            await db.SaveChangesAsync(ct);
            return new LoginOutcome(null, Challenge(user, "tenant", tenantId));
        }
        user.LastLoginAt = now;
        audit.Record("auth.login", "User", user.Id.ToString(), null, user.Id, user.UserName);
        await db.SaveChangesAsync(ct);

        var dto = await BuildTenantUserDtoAsync(user, config, labels.Language, ct);
        return new LoginOutcome(await IssueAsync(new TokenSubject(user.Id, user.UserName, user.FullName, tenantId, false), dto, ct), null);
    }

    public async Task<LoginOutcome> LoginPlatformUserAsync(LoginRequest request, CancellationToken ct)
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
                platformDb.PlatformAudit.Add(new PlatformAuditRecord { OccurredAt = now, UserName = user.UserName, Action = "platform.lockout", IpAddress = currentUser.IpAddress });
                logger.LogWarning("Platform administrator account {User} locked after repeated failed sign-ins.", user.UserName);
            }
            await platformDb.SaveChangesAsync(ct);
            throw new UnauthorizedException("The user name or password is incorrect.", "auth.invalid");
        }
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        if (user.MfaEnabled || user.MfaRequired)
        {
            await platformDb.SaveChangesAsync(ct);
            return new LoginOutcome(null, Challenge(user, "platform", null));
        }
        user.LastLoginAt = now;
        platformDb.PlatformAudit.Add(new PlatformAuditRecord { OccurredAt = now, UserName = user.UserName, Action = "platform.login", IpAddress = currentUser.IpAddress });
        await platformDb.SaveChangesAsync(ct);
        return new LoginOutcome(await IssueAsync(new TokenSubject(user.Id, user.UserName, user.FullName, null, true), PlatformDto(user), ct), null);
    }

    // ---------------------------------------------------------------- two-step sign-in

    private MfaChallenge Challenge(IMfaAccount a, string kind, string? tenantId)
    {
        var expires = clock.UtcNow.AddMinutes(MfaService.CodeMinutes);
        var token = tokens.CreatePurposeToken(MfaPurpose, $"{kind}|{tenantId}|{a.Id:N}|{a.LastLoginAt?.UtcTicks ?? 0}", expires);
        var setup = !a.MfaEnabled;
        IReadOnlyList<string> methods = setup ? MfaService.AvailableMethods(a) : [a.MfaMethod!, "recovery"];
        return new MfaChallenge(token, setup, methods, setup ? null : a.MfaMethod, OneTimeCode.Mask(a.Email), OneTimeCode.Mask(a.Phone), expires);
    }

    private sealed record MfaAccountContext(IMfaAccount Account, string Kind, string? TenantId, TenantConfiguration? Config, string Language, string Institution,
        Func<CancellationToken, Task> SaveAsync);

    private UnauthorizedException ChallengeExpired(string language) =>
        new(ServerMessages.Get("mfa.challengeExpired", [language, "en"]), "auth.mfaExpired");

    private string PlatformLanguage => requestLanguage.Requested is { Length: > 0 } l ? l : "en";

    private async Task<MfaAccountContext> ResolveChallengeAsync(string kind, string? token, CancellationToken ct)
    {
        var subject = string.IsNullOrEmpty(token) ? null : tokens.ReadPurposeToken(MfaPurpose, token, clock.UtcNow);
        var parts = subject?.Split('|');
        if (parts is not { Length: 4 } || parts[0] != kind || !Guid.TryParseExact(parts[2], "N", out var id)) throw ChallengeExpired(PlatformLanguage);
        if (kind == "tenant")
        {
            if (tenant.TenantId != parts[1]) throw ChallengeExpired(PlatformLanguage);
            var config = await configs.GetActiveAsync(parts[1], ct);
            var labels = labelsFactory.For(config);
            var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id, ct);
            if (user is null || !user.IsActive || (user.LastLoginAt?.UtcTicks ?? 0).ToString() != parts[3]) throw ChallengeExpired(labels.Language);
            if (user.LockoutEnd > clock.UtcNow) throw new UnauthorizedException(labels.Message("accountLocked"), "auth.locked");
            return new MfaAccountContext(user, kind, parts[1], config, labels.Language, labels.T(config.Tenant.Name), db.SaveChangesAsync);
        }
        var pu = await platformDb.PlatformUsers.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (pu is null || !pu.IsActive || (pu.LastLoginAt?.UtcTicks ?? 0).ToString() != parts[3]) throw ChallengeExpired(PlatformLanguage);
        if (pu.LockoutEnd > clock.UtcNow) throw new UnauthorizedException(ServerMessages.Get("accountLocked", [PlatformLanguage, "en"]), "auth.locked");
        return new MfaAccountContext(pu, kind, null, null, PlatformLanguage, PlatformIssuer, platformDb.SaveChangesAsync);
    }

    /// <summary>Sends the sign-in code for an email or SMS method.</summary>
    public async Task MfaSendAsync(string kind, MfaChallengeRequest request, CancellationToken ct)
    {
        var c = await ResolveChallengeAsync(kind, request.ChallengeToken, ct);
        var method = c.Account.MfaEnabled ? c.Account.MfaMethod : null;
        if (method is not ("email" or "sms"))
            throw new BusinessRuleException("mfa.methodUnavailable", ServerMessages.Get("mfa.methodUnavailable", [c.Language, "en"]));
        await mfa.SendCodeAsync(c.Account, method, c.Institution, c.Language, c.TenantId, c.Config, ct);
        await c.SaveAsync(ct);
    }

    /// <summary>Starts enrolment during sign-in for a user whose administrator requires two-step verification.</summary>
    public async Task<MfaSetupResult> MfaSetupAsync(string kind, MfaChallengeRequest request, CancellationToken ct)
    {
        var c = await ResolveChallengeAsync(kind, request.ChallengeToken, ct);
        if (c.Account.MfaEnabled) throw new BusinessRuleException("mfa.alreadyEnabled", ServerMessages.Get("mfa.alreadyEnabled", [c.Language, "en"]));
        var result = await mfa.BeginSetupAsync(c.Account, request.Method, c.Institution, c.Language, c.TenantId, c.Config, ct);
        await c.SaveAsync(ct);
        return result;
    }

    /// <summary>Completes a two-step sign-in (and enrolment, when it was required) and starts the session.</summary>
    public async Task<LoginResult> MfaVerifyAsync(string kind, MfaVerifyRequest request, CancellationToken ct)
    {
        var c = await ResolveChallengeAsync(kind, request.ChallengeToken, ct);
        var a = c.Account;
        var enrolling = !a.MfaEnabled;
        if (enrolling && a.MfaPendingMethod is null) throw new BusinessRuleException("mfa.noSetup", ServerMessages.Get("mfa.noSetup", [c.Language, "en"]));
        var now = clock.UtcNow;
        if (!mfa.Verify(a, request.Method, request.Code, enrolling))
        {
            var locked = mfa.RegisterFailure(a);
            if (locked) logger.LogWarning("Account {User} locked after repeated wrong verification codes.", a.UserName);
            RecordAuth(c, locked ? "auth.lockout" : "auth.mfa-failed", null);
            await c.SaveAsync(ct);
            throw locked
                ? new UnauthorizedException(ServerMessages.Get("accountLocked", [c.Language, "en"]), "auth.locked")
                : new UnauthorizedException(ServerMessages.Get("mfa.invalidCode", [c.Language, "en"]), "auth.mfaInvalid");
        }
        MfaService.RegisterSuccess(a);
        var recovery = enrolling ? mfa.CompleteEnrolment(a) : null;
        a.LastLoginAt = now;
        RecordAuth(c, enrolling ? "auth.mfa-enrolled" : "auth.login", new { mfa = request.Method ?? a.MfaMethod });
        await c.SaveAsync(ct);
        LoginResult session;
        if (c.Kind == "tenant")
        {
            var user = (User)a;
            var dto = await BuildTenantUserDtoAsync(user, c.Config!, c.Language, ct);
            session = await IssueAsync(new TokenSubject(user.Id, user.UserName, user.FullName, c.TenantId, false), dto, ct);
        }
        else
        {
            var pu = (PlatformUser)a;
            session = await IssueAsync(new TokenSubject(pu.Id, pu.UserName, pu.FullName, null, true), PlatformDto(pu), ct);
        }
        return session with { RecoveryCodes = recovery };
    }

    private void RecordAuth(MfaAccountContext c, string action, object? details)
    {
        if (c.Kind == "tenant") audit.Record(action, "User", c.Account.Id.ToString(), details, c.Account.Id, c.Account.UserName);
        else platformDb.PlatformAudit.Add(new PlatformAuditRecord
        {
            OccurredAt = clock.UtcNow, UserName = c.Account.UserName, Action = $"platform.{action}", IpAddress = currentUser.IpAddress,
            Details = details is null ? null : System.Text.Json.JsonSerializer.Serialize(details)
        });
    }

    // ---------------------------------------------------------------- two-step verification settings (signed-in user)

    private async Task<MfaAccountContext> CurrentAccountAsync(CancellationToken ct)
    {
        if (currentUser.IsPlatformAdmin)
        {
            var pu = await platformDb.PlatformUsers.FirstOrDefaultAsync(u => u.Id == currentUser.UserId, ct) ?? throw new UnauthorizedException();
            return new MfaAccountContext(pu, "platform", null, null, PlatformLanguage, PlatformIssuer, platformDb.SaveChangesAsync);
        }
        var ctx = await userContext.GetAsync(ct);
        var labels = labelsFactory.For(ctx.Config);
        var user = await db.Users.FirstAsync(u => u.Id == ctx.UserId, ct);
        return new MfaAccountContext(user, "tenant", ctx.Config.TenantId, ctx.Config, labels.Language, labels.T(ctx.Config.Tenant.Name), db.SaveChangesAsync);
    }

    public async Task<MfaStatus> GetMfaAsync(CancellationToken ct) => MfaService.Status((await CurrentAccountAsync(ct)).Account);

    public async Task<MfaSetupResult> BeginMfaSetupAsync(MfaSetupRequest request, CancellationToken ct)
    {
        var c = await CurrentAccountAsync(ct);
        var result = await mfa.BeginSetupAsync(c.Account, request.Method, c.Institution, c.Language, c.TenantId, c.Config, ct);
        await c.SaveAsync(ct);
        return result;
    }

    public async Task<MfaEnabledResult> ConfirmMfaAsync(MfaCodeRequest request, CancellationToken ct)
    {
        var c = await CurrentAccountAsync(ct);
        if (c.Account.MfaPendingMethod is null) throw new BusinessRuleException("mfa.noSetup", ServerMessages.Get("mfa.noSetup", [c.Language, "en"]));
        await RequireCodeAsync(c, request with { Method = c.Account.MfaPendingMethod }, enrolling: true, ct);
        var codes = mfa.CompleteEnrolment(c.Account);
        RecordAuth(c, "mfa.enabled", new { method = c.Account.MfaMethod });
        await c.SaveAsync(ct);
        return new MfaEnabledResult(MfaService.Status(c.Account), codes);
    }

    public async Task SendMfaCodeAsync(CancellationToken ct)
    {
        var c = await CurrentAccountAsync(ct);
        if (!c.Account.MfaEnabled || c.Account.MfaMethod is not ("email" or "sms"))
            throw new BusinessRuleException("mfa.methodUnavailable", ServerMessages.Get("mfa.methodUnavailable", [c.Language, "en"]));
        await mfa.SendCodeAsync(c.Account, c.Account.MfaMethod, c.Institution, c.Language, c.TenantId, c.Config, ct);
        await c.SaveAsync(ct);
    }

    public async Task<MfaStatus> DisableMfaAsync(MfaCodeRequest request, CancellationToken ct)
    {
        var c = await CurrentAccountAsync(ct);
        if (!c.Account.MfaEnabled) throw new BusinessRuleException("mfa.notEnabled", ServerMessages.Get("mfa.notEnabled", [c.Language, "en"]));
        if (c.Account.MfaRequired) throw new BusinessRuleException("mfa.required", ServerMessages.Get("mfa.required", [c.Language, "en"]));
        await RequireCodeAsync(c, request, enrolling: false, ct);
        MfaService.Disable(c.Account);
        RecordAuth(c, "mfa.disabled", null);
        await c.SaveAsync(ct);
        return MfaService.Status(c.Account);
    }

    public async Task<MfaEnabledResult> RegenerateRecoveryCodesAsync(MfaCodeRequest request, CancellationToken ct)
    {
        var c = await CurrentAccountAsync(ct);
        if (!c.Account.MfaEnabled) throw new BusinessRuleException("mfa.notEnabled", ServerMessages.Get("mfa.notEnabled", [c.Language, "en"]));
        await RequireCodeAsync(c, request, enrolling: false, ct);
        var codes = mfa.NewRecoveryCodes(c.Account);
        RecordAuth(c, "mfa.recovery-codes", null);
        await c.SaveAsync(ct);
        return new MfaEnabledResult(MfaService.Status(c.Account), codes);
    }

    private async Task RequireCodeAsync(MfaAccountContext c, MfaCodeRequest request, bool enrolling, CancellationToken ct)
    {
        if (mfa.Verify(c.Account, request.Method, request.Code, enrolling))
        {
            MfaService.RegisterSuccess(c.Account);
            return;
        }
        mfa.RegisterFailure(c.Account);
        await c.SaveAsync(ct);
        throw new ValidationFailedException([new FieldError("code", "mfa.invalidCode", ServerMessages.Get("mfa.invalidCode", [c.Language, "en"]))]);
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
        return await IssueAsync(new TokenSubject(user.Id, user.UserName, user.FullName, stored.TenantId, false, user.IsCitizen), dto, ct);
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

    internal async Task<LoginResult> IssueAsync(TokenSubject subject, CurrentUserDto dto, CancellationToken ct)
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
