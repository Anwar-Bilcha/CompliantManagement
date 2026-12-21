using System.Text.Json;
using System.Text.Json.Nodes;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Platform;
using Gcmp.Application.Common;
using Gcmp.Application.Complaints;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Validation;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Administration;

// =========================================================================
// Users
// =========================================================================
public sealed class UserListQuery : ListQuery
{
    public string? Role { get; set; }
    public string? Unit { get; set; }
    public bool? Active { get; set; }
}

public sealed record AdminUser(Guid Id, string UserName, string FullName, string? Email, string? Phone, CodeLabel? Unit, IReadOnlyList<CodeLabel> Roles,
    bool IsActive, string? PreferredLanguage, DateTimeOffset? LastLoginAt, DateTimeOffset CreatedAt, bool MfaEnabled = false, string? MfaMethod = null,
    bool MfaRequired = false);
public sealed record CreateUserRequest(string? UserName, string? FullName, string? Email, string? Phone, string? Unit, List<string>? Roles, string? PreferredLanguage, string? Password);
public sealed record UpdateUserRequest(string? FullName, string? Email, string? Phone, string? Unit, List<string>? Roles, string? PreferredLanguage, bool IsActive,
    bool? MfaRequired = null);
public sealed record ResetPasswordRequest(string? NewPassword);

public sealed class UserAdminService(ITenantDbContext db, IPlatformDbContext platformDb, IUserContextAccessor users, LabelsFactory labelsFactory, IPasswordHasher hasher,
    PlatformConfiguration platform, AuditService audit, IExportService exporter, IClock clock)
{
    private static readonly string[] SortFields = ["userName", "fullName", "email", "unit", "isActive", "lastLoginAt", "createdAt"];

    private async Task<(UserContext U, Labels L)> AdminAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("admin.users");
        return (u, labelsFactory.For(u.Config));
    }

    private IQueryable<User> Filter(UserListQuery q)
    {
        var users1 = db.Users.AsNoTracking().Include(x => x.Roles).Where(x => !x.IsCitizen).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            users1 = users1.Where(x => x.UserName.Contains(s) || x.FullName.ToLower().Contains(s) || (x.Email != null && x.Email.ToLower().Contains(s)));
        }
        if (!string.IsNullOrWhiteSpace(q.Role)) users1 = users1.Where(x => x.Roles.Any(r => r.RoleCode == q.Role));
        if (!string.IsNullOrWhiteSpace(q.Unit)) users1 = users1.Where(x => x.UnitCode == q.Unit);
        if (q.Active is { } active) users1 = users1.Where(x => x.IsActive == active);
        var sort = q.ParseSort(SortFields).FirstOrDefault();
        return sort?.Field switch
        {
            "userName" => sort.Descending ? users1.OrderByDescending(x => x.UserName) : users1.OrderBy(x => x.UserName),
            "email" => sort.Descending ? users1.OrderByDescending(x => x.Email) : users1.OrderBy(x => x.Email),
            "unit" => sort.Descending ? users1.OrderByDescending(x => x.UnitCode) : users1.OrderBy(x => x.UnitCode),
            "isActive" => sort.Descending ? users1.OrderByDescending(x => x.IsActive) : users1.OrderBy(x => x.IsActive),
            "lastLoginAt" => sort.Descending ? users1.OrderByDescending(x => x.LastLoginAt) : users1.OrderBy(x => x.LastLoginAt),
            "createdAt" => sort.Descending ? users1.OrderByDescending(x => x.CreatedAt) : users1.OrderBy(x => x.CreatedAt),
            "fullName" when sort.Descending => users1.OrderByDescending(x => x.FullName),
            _ => users1.OrderBy(x => x.FullName)
        };
    }

    public async Task<PagedResult<AdminUser>> ListAsync(UserListQuery q, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var (page, size) = q.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
        var query = Filter(q);
        var total = await query.CountAsync(ct);
        var rows = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<AdminUser>(rows.Select(x => Map(x, l)).ToList(), page, size, total);
    }

    public async Task<ExportFile> ExportAsync(UserListQuery q, string format, string scope, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var query = Filter(q);
        if (scope == "page")
        {
            var (page, size) = q.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
            query = query.Skip((page - 1) * size).Take(size);
        }
        var rows = (await query.Take(u.Config.Ui.Listing.MaxExportRows).ToListAsync(ct)).Select(x => Map(x, l)).Select(x => new object?[]
        {
            x.UserName, x.FullName, x.Email, x.Unit?.Label, string.Join(", ", x.Roles.Select(r => r.Label)), x.IsActive ? l.Message("yes") : l.Message("no")
        }).ToList();
        var columns = new[] { "col.userName", "col.fullName", "col.email", "col.unit", "col.roles", "col.active" }.Select(k => new ExportColumn(l.Message(k))).ToList();
        return exporter.Export(ExportBuilder.Document(l, u, l.Message("export.users"), columns, rows, clock.UtcNow), format);
    }

    public async Task<AdminUser> CreateAsync(CreateUserRequest r, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var errors = new List<FieldError>();
        var userName = (r.UserName ?? "").Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(userName, "^[a-z0-9][a-z0-9._-]{2,49}$")) errors.Add(l.Error("userName", "pattern"));
        else if (await db.Users.AnyAsync(x => x.UserName == userName, ct)) errors.Add(l.Error("userName", "duplicateUserName"));
        ValidateProfile(r.FullName, r.Email, r.Phone, r.Unit, r.Roles, r.PreferredLanguage, u, l, errors);
        ValidatePassword(r.Password, l, errors);
        if (errors.Count > 0) throw new ValidationFailedException(errors, l.Message("validationFailed"));
        var user = new User
        {
            UserName = userName, FullName = FieldValidator.Sanitize(r.FullName!, false), Email = Clean(r.Email), Phone = Clean(r.Phone),
            UnitCode = r.Unit, PreferredLanguage = r.PreferredLanguage, PasswordHash = hasher.Hash(r.Password!), CreatedAt = clock.UtcNow,
            Roles = r.Roles!.Distinct().Select(code => new UserRole { RoleCode = code }).ToList()
        };
        user.Roles.ForEach(x => x.UserId = user.Id);
        db.Users.Add(user);
        audit.Record("user.created", "User", user.Id.ToString(), new { user.UserName, roles = r.Roles });
        await db.SaveChangesAsync(ct);
        return Map(user, l);
    }

    public async Task<AdminUser> UpdateAsync(Guid id, UpdateUserRequest r, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var user = await db.Users.Include(x => x.Roles).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        var errors = new List<FieldError>();
        ValidateProfile(r.FullName, r.Email, r.Phone, r.Unit, r.Roles, r.PreferredLanguage, u, l, errors);
        if (id == u.UserId && (!r.IsActive || !u.RoleSet.PermissionsFor(r.Roles ?? [], platform).Contains("admin.users")))
            errors.Add(new FieldError("roles", "selfLockout", "You cannot remove your own administration access or deactivate yourself."));
        if (errors.Count > 0) throw new ValidationFailedException(errors, l.Message("validationFailed"));
        user.FullName = FieldValidator.Sanitize(r.FullName!, false);
        user.Email = Clean(r.Email);
        user.Phone = Clean(r.Phone);
        user.UnitCode = r.Unit;
        user.PreferredLanguage = r.PreferredLanguage;
        user.IsActive = r.IsActive;
        if (r.MfaRequired is { } required && required != user.MfaRequired)
        {
            user.MfaRequired = required;
            audit.Record(required ? "user.mfa-required" : "user.mfa-optional", "User", user.Id.ToString(), new { user.UserName });
        }
        var wanted = r.Roles!.Distinct().ToList();
        db.UserRoles.RemoveRange(user.Roles.Where(x => !wanted.Contains(x.RoleCode)));
        foreach (var code in wanted.Where(code => user.Roles.All(x => x.RoleCode != code)))
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleCode = code });
        audit.Record("user.updated", "User", user.Id.ToString(), new { user.UserName, roles = wanted, r.IsActive });
        await db.SaveChangesAsync(ct);
        user = await db.Users.AsNoTracking().Include(x => x.Roles).FirstAsync(x => x.Id == id, ct);
        return Map(user, l);
    }

    public async Task ResetPasswordAsync(Guid id, ResetPasswordRequest r, CancellationToken ct)
    {
        var (_, l) = await AdminAsync(ct);
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        var errors = new List<FieldError>();
        ValidatePassword(r.NewPassword, l, errors, "newPassword");
        if (errors.Count > 0) throw new ValidationFailedException(errors, l.Message("validationFailed"));
        user.PasswordHash = hasher.Hash(r.NewPassword!);
        user.LockoutEnd = null;
        user.FailedLoginCount = 0;
        var now = clock.UtcNow;
        var refreshTokens = await platformDb.RefreshTokens
            .Where(t => t.TenantId == user.TenantId && t.UserId == user.Id && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var token in refreshTokens)
        {
            token.RevokedAt = now;
            token.RevokedReason = "password-reset";
        }
        audit.Record("user.password-reset", "User", user.Id.ToString());
        await db.SaveChangesAsync(ct);
        await platformDb.SaveChangesAsync(ct);
    }

    /// <summary>Switches two-step verification off for a user who lost their device; they enrol again at the next sign-in if it is required.</summary>
    public async Task<AdminUser> ResetMfaAsync(Guid id, CancellationToken ct)
    {
        var (_, l) = await AdminAsync(ct);
        var user = await db.Users.Include(x => x.Roles).FirstOrDefaultAsync(x => x.Id == id && !x.IsCitizen, ct) ?? throw new NotFoundException();
        MfaService.Disable(user);
        audit.Record("user.mfa-reset", "User", user.Id.ToString(), new { user.UserName });
        await db.SaveChangesAsync(ct);
        return Map(user, l);
    }

    private void ValidatePassword(string? password, Labels l, List<FieldError> errors, string field = "password")
    {
        var issues = AuthService.PasswordPolicyErrors(password ?? "", platform.Security.Password);
        if (issues.Count > 0) errors.Add(new FieldError(field, "passwordPolicy", $"{l.Message("passwordPolicy")} ({string.Join(", ", issues)})"));
    }

    private static void ValidateProfile(string? fullName, string? email, string? phone, string? unit, List<string>? roles, string? language,
        UserContext u, Labels l, List<FieldError> errors)
    {
        var c = u.Config;
        var name = FieldValidator.Sanitize(fullName ?? "", false);
        if (name.Length < 2) errors.Add(l.Error("fullName", "required"));
        if (name.Length > 200) errors.Add(l.Error("fullName", "maxLength", new Dictionary<string, object?> { ["max"] = 200 }));
        if (!string.IsNullOrWhiteSpace(email) && !FieldValidator.IsEmail(email.Trim())) errors.Add(l.Error("email", "invalidEmail"));
        if (!string.IsNullOrWhiteSpace(phone) && !FieldValidator.IsPhone(phone.Trim())) errors.Add(l.Error("phone", "invalidPhone"));
        if (unit is not null && c.Unit(unit) is not { Active: true }) errors.Add(l.Error("unit", "invalidOption"));
        if (roles is null || roles.Count == 0) errors.Add(l.Error("roles", "required"));
        else if (roles.Any(r => u.RoleSet.Active(r) is null)) errors.Add(l.Error("roles", "invalidOption"));
        if (language is not null && !c.Tenant.SupportedLanguages.Contains(language)) errors.Add(l.Error("preferredLanguage", "invalidOption"));
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static AdminUser Map(User x, Labels l) => new(x.Id, x.UserName, x.FullName, x.Email, x.Phone, l.Unit(x.UnitCode),
        x.Roles.Select(r => l.Role(r.RoleCode)!).ToList(), x.IsActive, x.PreferredLanguage, x.LastLoginAt, x.CreatedAt, x.MfaEnabled, x.MfaEnabled ? x.MfaMethod : null,
        x.MfaRequired);
}

// =========================================================================
// Audit
// =========================================================================
public sealed class AuditListQuery : ListQuery
{
    public string? Action { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public sealed record AuditEntry(Guid Id, DateTimeOffset At, string? User, string Action, string EntityType, string? EntityId, string? Details, string? IpAddress);

public sealed class AuditQueryService(ITenantDbContext db, IUserContextAccessor users, LabelsFactory labelsFactory, IExportService exporter, IClock clock)
{
    /// <summary>Re-computes the tenant's audit hash chain and reports the first break, if any.</summary>
    public async Task<AuditChain.Verification> VerifyAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("audit.view");
        var unchained = await db.AuditRecords.LongCountAsync(a => a.Sequence == 0, ct);
        var head = await db.AuditChainHeads.AsNoTracking().FirstOrDefaultAsync(ct);
        var verifier = new AuditChain.Verifier();
        long after = 0;
        while (true)
        {
            var batch = await db.AuditRecords.AsNoTracking().Where(a => a.Sequence > after).OrderBy(a => a.Sequence).Take(2000).ToListAsync(ct);
            if (batch.Count == 0) break;
            foreach (var r in batch)
                if (!verifier.Add(r.Sequence, r.PreviousHash, r.Hash, AuditChain.Compute(r))) return verifier.Result(unchained, head?.Sequence ?? 0, head?.LastHash);
            after = batch[^1].Sequence;
        }
        return verifier.Result(unchained, head?.Sequence ?? 0, head?.LastHash);
    }

    private IQueryable<AuditRecord> Filter(AuditListQuery q)
    {
        var a = db.AuditRecords.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            a = a.Where(x => x.Action.ToLower().Contains(s) || (x.UserName != null && x.UserName.ToLower().Contains(s)) || (x.EntityId != null && x.EntityId.Contains(s)));
        }
        if (!string.IsNullOrWhiteSpace(q.Action)) a = a.Where(x => x.Action.StartsWith(q.Action));
        if (q.From is { } from) { var f = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); a = a.Where(x => x.OccurredAt >= f); }
        if (q.To is { } to) { var t = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); a = a.Where(x => x.OccurredAt < t); }
        var sort = q.ParseSort(["at", "action", "user", "entityType"]).FirstOrDefault();
        return sort?.Field switch
        {
            "action" => sort.Descending ? a.OrderByDescending(x => x.Action) : a.OrderBy(x => x.Action),
            "user" => sort.Descending ? a.OrderByDescending(x => x.UserName) : a.OrderBy(x => x.UserName),
            "entityType" => sort.Descending ? a.OrderByDescending(x => x.EntityType) : a.OrderBy(x => x.EntityType),
            "at" when !sort.Descending => a.OrderBy(x => x.OccurredAt),
            _ => a.OrderByDescending(x => x.OccurredAt)
        };
    }

    public async Task<PagedResult<AuditEntry>> ListAsync(AuditListQuery q, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("audit.view");
        var (page, size) = q.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
        var query = Filter(q);
        var total = await query.CountAsync(ct);
        var rows = await query.Skip((page - 1) * size).Take(size)
            .Select(x => new AuditEntry(x.Id, x.OccurredAt, x.UserName, x.Action, x.EntityType, x.EntityId, x.Details, x.IpAddress)).ToListAsync(ct);
        return new PagedResult<AuditEntry>(rows, page, size, total);
    }

    public async Task<ExportFile> ExportAsync(AuditListQuery q, string format, string scope, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("audit.view");
        var l = labelsFactory.For(u.Config);
        var query = Filter(q);
        if (scope == "page")
        {
            var (page, size) = q.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
            query = query.Skip((page - 1) * size).Take(size);
        }
        var rows = await query.Take(u.Config.Ui.Listing.MaxExportRows).ToListAsync(ct);
        var columns = new[] { "col.at", "col.user", "col.action", "col.entity", "col.details" }.Select(k => new ExportColumn(l.Message(k))).ToList();
        return exporter.Export(ExportBuilder.Document(l, u, l.Message("export.audit"), columns,
            rows.Select(x => new object?[] { DateText.Format(x.OccurredAt, u.Config.Tenant.Timezone, "gregory", l.Language, true), x.UserName, x.Action, $"{x.EntityType} {x.EntityId}", x.Details }).ToList(),
            clock.UtcNow), format);
    }
}

// =========================================================================
// Configuration lifecycle
// =========================================================================
public sealed record ConfigVersionSummary(Guid Id, int VersionNumber, string Status, string? ChangeDescription, string CreatedBy, DateTimeOffset CreatedAt,
    string? ModifiedBy, DateTimeOffset? ModifiedAt, string? ApprovedBy, DateTimeOffset? ApprovedAt, DateTimeOffset? ActivatedAt, DateOnly? EffectiveDate, bool? IsValid);
public sealed record ConfigVersionDetail(Guid Id, int VersionNumber, string Status, string? ChangeDescription, string CreatedBy, DateTimeOffset CreatedAt,
    string? ModifiedBy, DateTimeOffset? ModifiedAt, string? ApprovedBy, DateTimeOffset? ApprovedAt, DateTimeOffset? ActivatedAt, DateOnly? EffectiveDate, bool? IsValid,
    IReadOnlyList<string> Sections, ValidationReport? Validation);
public sealed record ConfigSection(string Section, JsonNode? Content);
public sealed record UpdateSectionRequest(JsonElement Content);
public sealed record CreateDraftRequest(Guid? BaseVersionId, string? ChangeDescription);

/// <summary>
/// Versioned configuration change management: draft → validated → (pending approval → approved) → active → archived.
/// Invalid configuration can never be activated; activation affects new cases only because every case is pinned
/// to the configuration version it started with.
/// </summary>
public sealed class ConfigurationAdminService(
    ITenantContext tenant, IPlatformDbContext platformDb, ITenantDbContext db, IUserContextAccessor users, ConfigurationValidator validator,
    ITenantConfigurationProvider provider, PlatformConfiguration platform, AuditService audit, IClock clock)
{
    private async Task<UserContext> RequireAsync(string permission, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require(permission);
        return u;
    }

    private async Task<UserContext> RequireAnyAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        if (!u.Has("admin.configuration") && !u.Has("admin.configuration.approve")) throw new ForbiddenException();
        return u;
    }

    private async Task<ConfigurationVersion> VersionAsync(Guid id, CancellationToken ct) =>
        await platformDb.ConfigurationVersions.FirstOrDefaultAsync(v => v.Id == id && v.TenantId == tenant.TenantId, ct) ?? throw new NotFoundException();

    public async Task<PagedResult<ConfigVersionSummary>> ListAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        await RequireAnyAsync(ct);
        page = Math.Max(page, 1);
        pageSize = pageSize is <= 0 or > 100 ? 25 : pageSize;
        var q = platformDb.ConfigurationVersions.AsNoTracking().Where(v => v.TenantId == tenant.TenantId);
        if (Enum.TryParse<ConfigurationStatus>(status, true, out var st)) q = q.Where(v => v.Status == st);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(v => v.VersionNumber).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<ConfigVersionSummary>(rows.Select(Summary).ToList(), page, pageSize, total);
    }

    public async Task<ConfigVersionDetail> GetAsync(Guid id, CancellationToken ct)
    {
        await RequireAnyAsync(ct);
        return Detail(await VersionAsync(id, ct));
    }

    public async Task<ConfigSection> GetSectionAsync(Guid id, string section, CancellationToken ct)
    {
        await RequireAnyAsync(ct);
        var package = ConfigurationPackage.Deserialize((await VersionAsync(id, ct)).ContentJson);
        return package.Sections.TryGetValue(section, out var node) ? new ConfigSection(section, node) : throw new NotFoundException();
    }

    public async Task<ConfigVersionDetail> UpdateSectionAsync(Guid id, string section, UpdateSectionRequest request, CancellationToken ct)
    {
        var u = await RequireAsync("admin.configuration", ct);
        var version = await VersionAsync(id, ct);
        if (version.Status is not (ConfigurationStatus.Draft or ConfigurationStatus.Validated))
            throw new BusinessRuleException("configuration.notDraft", "Only draft versions can be edited. Create a new draft to make changes.");
        if (!TenantConfigurationFactory.SectionTypes.ContainsKey(section)) throw new NotFoundException("Unknown configuration section.");
        if (section == "tenant" && request.Content.TryGetProperty("tenantId", out var tid) && tid.GetString() != tenant.TenantId)
            throw new BusinessRuleException("configuration.tenantId", "The tenant identifier cannot be changed.");
        var package = ConfigurationPackage.Deserialize(version.ContentJson);
        package.Sections[section] = JsonNode.Parse(request.Content.GetRawText())!;
        version.ContentJson = package.Serialize();
        version.Checksum = package.Checksum();
        version.Status = ConfigurationStatus.Draft;
        version.IsValid = null;
        version.ValidationJson = null;
        version.ModifiedBy = u.UserName;
        version.ModifiedAt = clock.UtcNow;
        audit.Record("configuration.section-updated", "ConfigurationVersion", version.Id.ToString(), new { version.VersionNumber, section });
        await db.SaveChangesAsync(ct);
        await platformDb.SaveChangesAsync(ct);
        return Detail(version);
    }

    public async Task<ConfigVersionDetail> CreateDraftAsync(CreateDraftRequest request, CancellationToken ct)
    {
        var u = await RequireAsync("admin.configuration", ct);
        var description = FieldValidator.Sanitize(request.ChangeDescription ?? "", true);
        if (description.Length < 5) throw new ValidationFailedException([new FieldError("changeDescription", "minLength", "Describe the change in at least 5 characters.")]);
        var baseVersion = request.BaseVersionId is { } bid ? await VersionAsync(bid, ct)
            : await platformDb.ConfigurationVersions.FirstOrDefaultAsync(v => v.TenantId == tenant.TenantId && v.Status == ConfigurationStatus.Active, ct)
              ?? throw new NotFoundException("No active configuration to base the draft on.");
        var next = await platformDb.ConfigurationVersions.Where(v => v.TenantId == tenant.TenantId).MaxAsync(v => v.VersionNumber, ct) + 1;
        var draft = new ConfigurationVersion
        {
            TenantId = tenant.TenantId!, VersionNumber = next, Status = ConfigurationStatus.Draft, ContentJson = baseVersion.ContentJson,
            Checksum = baseVersion.Checksum, ChangeDescription = description, BasedOnVersionId = baseVersion.Id,
            CreatedBy = u.UserName, CreatedAt = clock.UtcNow
        };
        platformDb.ConfigurationVersions.Add(draft);
        audit.Record("configuration.draft-created", "ConfigurationVersion", draft.Id.ToString(), new { next, basedOn = baseVersion.VersionNumber });
        await platformDb.SaveChangesAsync(ct);
        await db.SaveChangesAsync(ct);
        return Detail(draft);
    }

    public async Task<ValidationReport> ValidateAsync(Guid id, CancellationToken ct)
    {
        await RequireAnyAsync(ct);
        var version = await VersionAsync(id, ct);
        var report = validator.Validate(ConfigurationPackage.Deserialize(version.ContentJson), tenant.TenantId);
        version.IsValid = report.IsValid;
        version.ValidationJson = JsonSerializer.Serialize(report, JsonDefaults.Options);
        if (version.Status == ConfigurationStatus.Draft && report.IsValid) version.Status = ConfigurationStatus.Validated;
        if (version.Status == ConfigurationStatus.Validated && !report.IsValid) version.Status = ConfigurationStatus.Draft;
        await platformDb.SaveChangesAsync(ct);
        return report;
    }

    public async Task<List<ConfigDiffEntry>> DiffAsync(Guid id, string? against, CancellationToken ct)
    {
        await RequireAnyAsync(ct);
        var version = await VersionAsync(id, ct);
        var other = Guid.TryParse(against, out var otherId) ? await VersionAsync(otherId, ct)
            : await platformDb.ConfigurationVersions.AsNoTracking().FirstOrDefaultAsync(v => v.TenantId == tenant.TenantId && v.Status == ConfigurationStatus.Active, ct)
              ?? throw new NotFoundException();
        return ConfigurationDiff.Compare(ConfigurationPackage.Deserialize(other.ContentJson), ConfigurationPackage.Deserialize(version.ContentJson));
    }

    public async Task<ConfigVersionDetail> SubmitAsync(Guid id, CancellationToken ct)
    {
        var u = await RequireAsync("admin.configuration", ct);
        await ValidateAsync(id, ct);
        var version = await VersionAsync(id, ct);
        if (version.IsValid != true) throw new BusinessRuleException("configuration.invalid", "The configuration has validation errors and cannot be submitted.");
        version.Status = ConfigurationStatus.PendingApproval;
        version.ModifiedBy = u.UserName;
        version.ModifiedAt = clock.UtcNow;
        audit.Record("configuration.submitted", "ConfigurationVersion", id.ToString(), new { version.VersionNumber });
        await platformDb.SaveChangesAsync(ct);
        await db.SaveChangesAsync(ct);
        return Detail(version);
    }

    public async Task<ConfigVersionDetail> ApproveAsync(Guid id, CancellationToken ct)
    {
        var u = await RequireAsync("admin.configuration.approve", ct);
        var version = await VersionAsync(id, ct);
        if (version.Status != ConfigurationStatus.PendingApproval) throw new BusinessRuleException("configuration.notPending", "Only versions pending approval can be approved.");
        if (version.ModifiedBy == u.UserName || (version.ModifiedBy is null && version.CreatedBy == u.UserName))
            throw new BusinessRuleException("configuration.fourEyes", "A configuration change must be approved by a different person than its author.");
        version.Status = ConfigurationStatus.Approved;
        version.ApprovedBy = u.UserName;
        version.ApprovedAt = clock.UtcNow;
        audit.Record("configuration.approved", "ConfigurationVersion", id.ToString(), new { version.VersionNumber });
        await platformDb.SaveChangesAsync(ct);
        await db.SaveChangesAsync(ct);
        return Detail(version);
    }

    public async Task<ConfigVersionDetail> ActivateAsync(Guid id, CancellationToken ct)
    {
        var u = await RequireAsync("admin.configuration.approve", ct);
        var version = await VersionAsync(id, ct);
        if (version.Status != ConfigurationStatus.Approved) throw new BusinessRuleException("configuration.notApproved", "Only approved versions can be activated.");
        var report = validator.Validate(ConfigurationPackage.Deserialize(version.ContentJson), tenant.TenantId);
        if (!report.IsValid) throw new BusinessRuleException("configuration.invalid", "The configuration no longer passes validation and cannot be activated.");
        var now = clock.UtcNow;
        foreach (var active in await platformDb.ConfigurationVersions.Where(v => v.TenantId == tenant.TenantId && v.Status == ConfigurationStatus.Active).ToListAsync(ct))
            active.Status = ConfigurationStatus.Archived;
        version.Status = ConfigurationStatus.Active;
        version.ActivatedAt = now;
        version.EffectiveDate = DateOnly.FromDateTime(now.UtcDateTime);
        var t = await platformDb.Tenants.FirstAsync(x => x.Id == tenant.TenantId, ct);
        t.ActiveConfigurationVersionId = version.Id;
        audit.Record("configuration.activated", "ConfigurationVersion", id.ToString(), new { version.VersionNumber });
        await platformDb.SaveChangesAsync(ct);
        await db.SaveChangesAsync(ct);
        provider.InvalidateActive(tenant.TenantId!);
        var (activated, _) = TenantConfigurationFactory.Build(ConfigurationPackage.Deserialize(version.ContentJson), version.Id, version.VersionNumber);
        var seeded = await RoleSeeder.SeedMissingAsync(db, activated, platform, u.UserName, now, ct);
        if (seeded > 0)
        {
            audit.Record("roles.seeded", "ConfigurationVersion", id.ToString(), new { count = seeded });
            await db.SaveChangesAsync(ct);
        }
        var templates = await TenantProvisioningService.SeedMissingTemplatesAsync(db, activated, u.UserName, now, ct);
        if (templates > 0)
        {
            audit.Record("notification-templates.imported", "ConfigurationVersion", id.ToString(), new { count = templates });
            await db.SaveChangesAsync(ct);
        }
        return Detail(version);
    }

    public async Task DeleteDraftAsync(Guid id, CancellationToken ct)
    {
        await RequireAsync("admin.configuration", ct);
        var version = await VersionAsync(id, ct);
        if (version.Status is not (ConfigurationStatus.Draft or ConfigurationStatus.Validated))
            throw new BusinessRuleException("configuration.notDraft", "Only drafts can be deleted.");
        platformDb.ConfigurationVersions.Remove(version);
        audit.Record("configuration.draft-deleted", "ConfigurationVersion", id.ToString(), new { version.VersionNumber });
        await platformDb.SaveChangesAsync(ct);
        await db.SaveChangesAsync(ct);
    }

    private static ConfigVersionSummary Summary(ConfigurationVersion v) => new(v.Id, v.VersionNumber, v.Status.ToString(), v.ChangeDescription, v.CreatedBy,
        v.CreatedAt, v.ModifiedBy, v.ModifiedAt, v.ApprovedBy, v.ApprovedAt, v.ActivatedAt, v.EffectiveDate, v.IsValid);

    private static ConfigVersionDetail Detail(ConfigurationVersion v) => new(v.Id, v.VersionNumber, v.Status.ToString(), v.ChangeDescription, v.CreatedBy,
        v.CreatedAt, v.ModifiedBy, v.ModifiedAt, v.ApprovedBy, v.ApprovedAt, v.ActivatedAt, v.EffectiveDate, v.IsValid,
        ConfigurationPackage.Deserialize(v.ContentJson).Sections.Keys.OrderBy(k => k).ToList(),
        v.ValidationJson is null ? null : JsonSerializer.Deserialize<ValidationReport>(v.ValidationJson, JsonDefaults.Options));
}

// =========================================================================
// Notification templates (plain-text editor; the platform owns all rendering)
// =========================================================================
public sealed class TemplateListQuery : ListQuery
{
    public string? Event { get; set; }
    public string? Channel { get; set; }
    public string? Language { get; set; }
    public bool? Active { get; set; }
}

public sealed record PlaceholderInfo(string Key, string Label, string Group, string Sample, IReadOnlyList<string> Channels);
public sealed record CatalogEvent(string Code, string Label, bool Enabled, IReadOnlyList<string> MandatoryPlaceholders, IReadOnlyList<PlaceholderInfo> Placeholders);
public sealed record CatalogChannel(string Code, string Label, bool External, bool RequiresSubject);
public sealed record NotificationCatalogDto(IReadOnlyList<CatalogChannel> Channels, IReadOnlyList<OptionDto> RecipientTypes, IReadOnlyList<OptionDto> Languages, IReadOnlyList<CatalogEvent> Events);
public sealed record TemplateSummary(Guid Id, string Code, string Name, CodeLabel Event, CodeLabel Channel, CodeLabel Language, IReadOnlyList<CodeLabel> Recipients,
    bool IsActive, int Version, string? ModifiedBy, DateTimeOffset? ModifiedAt);
public sealed record TemplateVersionDto(int Version, string? Subject, string Body, string ModifiedBy, DateTimeOffset ModifiedAt, string? ChangeNote);
public sealed record TemplateDetail(Guid Id, string Code, string Name, CodeLabel Event, CodeLabel Channel, CodeLabel Language, IReadOnlyList<CodeLabel> Recipients,
    bool IsActive, int Version, string? ModifiedBy, DateTimeOffset? ModifiedAt, string? Subject, string Body, IReadOnlyList<TemplateVersionDto> Versions);
public sealed record CreateTemplateRequest(string? Name, string? Event, string? Channel, string? Language, List<string>? Recipients, string? Subject, string? Body);
public sealed record UpdateTemplateRequest(string? Name, List<string>? Recipients, string? Subject, string? Body, string? ChangeNote);
public sealed record PreviewRequest(string? Event, string? Channel, string? Language, string? Subject, string? Body);
public sealed record PreviewIssue(string Code, string Message, string? Placeholder);
public sealed record PreviewValidation(bool IsValid, IReadOnlyList<PreviewIssue> Issues);
public sealed record TemplatePreview(string? Subject, string Body, string? Html, int CharacterCount, int? SmsSegments, string? Encoding, PreviewValidation Validation);
public sealed record TestSendResult(string SentTo, string Channel);

public sealed class NotificationTemplateAdminService(
    ITenantDbContext db, IUserContextAccessor users, LabelsFactory labelsFactory, PlatformConfiguration platform,
    ConfigurationValidator validator, AuditService audit, IClock clock)
{
    private async Task<(UserContext U, Labels L)> AdminAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("admin.notifications");
        return (u, labelsFactory.For(u.Config));
    }

    public async Task<NotificationCatalogDto> CatalogAsync(CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var cat = platform.Notifications;
        return new NotificationCatalogDto(
            cat.Channels.Select(c => new CatalogChannel(c.Code, c.Name, c.External, c.RequiresSubject)).ToList(),
            cat.RecipientTypes.Select(r => new OptionDto(r.Code, r.Name)).ToList(),
            u.Config.Tenant.SupportedLanguages.Select(platform.FindLanguage).Where(x => x is not null).Select(x => new OptionDto(x!.Code, x.NativeName, null, x.Name)).ToList(),
            cat.Events.Select(e => new CatalogEvent(e.Code, e.Name, u.Config.Notifications.Events.Any(x => x.Code == e.Code && x.Enabled), e.MandatoryPlaceholders,
                cat.PlaceholderGroups.Where(g => e.PlaceholderGroups.Contains(g.Code)).SelectMany(g => g.Placeholders.Select(p => new PlaceholderInfo(
                    p.Key, p.Name, g.Name, p.Sample, cat.SensitivityRules.TryGetValue(p.Sensitivity, out var chs) ? chs : []))).ToList())).ToList());
    }

    private IQueryable<NotificationTemplate> Filter(TemplateListQuery q)
    {
        var t = db.NotificationTemplates.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Search)) { var s = q.Search.Trim().ToLower(); t = t.Where(x => x.Name.ToLower().Contains(s) || x.Code.Contains(s)); }
        if (!string.IsNullOrWhiteSpace(q.Event)) t = t.Where(x => x.EventCode == q.Event);
        if (!string.IsNullOrWhiteSpace(q.Channel)) t = t.Where(x => x.Channel == q.Channel);
        if (!string.IsNullOrWhiteSpace(q.Language)) t = t.Where(x => x.Language == q.Language);
        if (q.Active is { } a) t = t.Where(x => x.IsActive == a);
        var sort = q.ParseSort(["name", "event", "channel", "language", "isActive", "modifiedAt"]).FirstOrDefault();
        return sort?.Field switch
        {
            "event" => sort.Descending ? t.OrderByDescending(x => x.EventCode) : t.OrderBy(x => x.EventCode),
            "channel" => sort.Descending ? t.OrderByDescending(x => x.Channel) : t.OrderBy(x => x.Channel),
            "language" => sort.Descending ? t.OrderByDescending(x => x.Language) : t.OrderBy(x => x.Language),
            "isActive" => sort.Descending ? t.OrderByDescending(x => x.IsActive) : t.OrderBy(x => x.IsActive),
            "modifiedAt" => sort.Descending ? t.OrderByDescending(x => x.ModifiedAt) : t.OrderBy(x => x.ModifiedAt),
            "name" when sort.Descending => t.OrderByDescending(x => x.Name),
            _ => t.OrderBy(x => x.EventCode).ThenBy(x => x.Channel).ThenBy(x => x.Language)
        };
    }

    public async Task<PagedResult<TemplateSummary>> ListAsync(TemplateListQuery q, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var (page, size) = q.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
        var query = Filter(q);
        var total = await query.CountAsync(ct);
        var rows = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<TemplateSummary>(rows.Select(t => Summary(t, l)).ToList(), page, size, total);
    }

    public async Task<TemplateDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var (_, l) = await AdminAsync(ct);
        var t = await db.NotificationTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        return await DetailAsync(t, l, ct);
    }

    public async Task<TemplateDetail> CreateAsync(CreateTemplateRequest r, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var name = FieldValidator.Sanitize(r.Name ?? "", false);
        Validate(name, r.Event ?? "", r.Channel ?? "", r.Language ?? "", r.Subject, r.Body ?? "", r.Recipients ?? [], u, l);
        var now = clock.UtcNow;
        var t = new NotificationTemplate
        {
            Code = $"{r.Event}-{r.Channel}-{r.Language}-{Guid.NewGuid().ToString("N")[..6]}", Name = name, EventCode = r.Event!, Channel = r.Channel!,
            Language = r.Language!, Recipients = string.Join(',', r.Recipients!), Subject = NullIfEmpty(r.Subject), Body = r.Body!.Trim(),
            IsActive = false, CurrentVersion = 1, CreatedAt = now, ModifiedBy = u.UserName, ModifiedAt = now
        };
        db.NotificationTemplates.Add(t);
        db.NotificationTemplateVersions.Add(new NotificationTemplateVersion
        {
            TemplateId = t.Id, Version = 1, Subject = t.Subject, Body = t.Body, Recipients = t.Recipients, ModifiedBy = u.UserName, ModifiedAt = now, ChangeNote = "Created"
        });
        audit.Record("notification-template.created", "NotificationTemplate", t.Id.ToString(), new { t.Name, t.EventCode, t.Channel, t.Language });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(t, l, ct);
    }

    public async Task<TemplateDetail> UpdateAsync(Guid id, UpdateTemplateRequest r, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var t = await db.NotificationTemplates.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        var name = FieldValidator.Sanitize(r.Name ?? "", false);
        Validate(name, t.EventCode, t.Channel, t.Language, r.Subject, r.Body ?? "", r.Recipients ?? [], u, l);
        await NewVersionAsync(t, name, r.Recipients!, NullIfEmpty(r.Subject), r.Body!.Trim(), u.UserName, r.ChangeNote, ct);
        audit.Record("notification-template.updated", "NotificationTemplate", t.Id.ToString(), new { t.Name, t.CurrentVersion });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(t, l, ct);
    }

    public async Task<TemplateDetail> SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var t = await db.NotificationTemplates.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (active) Validate(t.Name, t.EventCode, t.Channel, t.Language, t.Subject, t.Body, t.RecipientList.ToList(), u, l);
        t.IsActive = active;
        t.ModifiedBy = u.UserName;
        t.ModifiedAt = clock.UtcNow;
        audit.Record(active ? "notification-template.activated" : "notification-template.deactivated", "NotificationTemplate", t.Id.ToString());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(t, l, ct);
    }

    public async Task<TemplateDetail> DuplicateAsync(Guid id, CancellationToken ct)
    {
        var (_, l) = await AdminAsync(ct);
        var t = await db.NotificationTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        return await CreateAsync(new CreateTemplateRequest($"{t.Name} (copy)", t.EventCode, t.Channel, t.Language, t.RecipientList.ToList(), t.Subject, t.Body), ct);
    }

    public async Task<TemplateDetail> RestoreAsync(Guid id, int version, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var t = await db.NotificationTemplates.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        var v = await db.NotificationTemplateVersions.AsNoTracking().FirstOrDefaultAsync(x => x.TemplateId == id && x.Version == version, ct) ?? throw new NotFoundException();
        await NewVersionAsync(t, t.Name, v.Recipients.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(), v.Subject, v.Body, u.UserName, $"Restored version {version}", ct);
        audit.Record("notification-template.restored", "NotificationTemplate", t.Id.ToString(), new { version });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(t, l, ct);
    }

    public async Task<TemplatePreview> PreviewAsync(PreviewRequest r, CancellationToken ct)
    {
        var (u, _) = await AdminAsync(ct);
        var language = r.Language is not null && u.Config.Tenant.SupportedLanguages.Contains(r.Language) ? r.Language : u.Config.Tenant.DefaultLanguage;
        var l = new Labels(u.Config, language);
        var issues = validator.ValidateTemplate(r.Event ?? "", r.Channel ?? "", language, r.Subject, r.Body ?? "", ["complainant"], u.Config)
            .Where(i => i.Code != "recipients.required").Select(i => new PreviewIssue(i.Code, i.Message, i.Placeholder)).ToList();
        var samples = PlaceholderValues.Samples(platform, u.Config, l);
        var subject = r.Subject is null ? null : TemplateRenderer.Render(r.Subject, samples);
        var body = TemplateRenderer.Render(r.Body ?? "", samples);
        int? segments = null;
        string? encoding = null;
        if (r.Channel == "sms")
        {
            var m = SmsCalculator.Measure(body, platform.Notifications.Sms);
            segments = m.Segments;
            encoding = m.Encoding;
            if (m.Segments > u.Config.Notifications.Delivery.SmsMaxSegments)
                issues.Add(new PreviewIssue("sms.segments", $"The message needs {m.Segments} SMS segments; the maximum is {u.Config.Notifications.Delivery.SmsMaxSegments}.", null));
        }
        string? html = null;
        if (r.Channel == "email")
        {
            var direction = platform.FindLanguage(language)?.Direction ?? "ltr";
            html = EmailLayout.Render(subject ?? "", body, Branding(u.Config, l), language, direction);
        }
        return new TemplatePreview(subject, body, html, body.Length, segments, encoding, new PreviewValidation(issues.Count == 0, issues));
    }

    public async Task<TestSendResult> TestAsync(Guid id, CancellationToken ct)
    {
        var (u, l) = await AdminAsync(ct);
        var t = await db.NotificationTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        var address = t.Channel switch { "sms" => u.Phone, "email" => u.Email, _ => u.UserId.ToString() };
        if (string.IsNullOrWhiteSpace(address))
            throw new BusinessRuleException("test.noContact", "Your user profile has no contact details for this channel.");
        var samples = PlaceholderValues.Samples(platform, u.Config, new Labels(u.Config, t.Language));
        var now = clock.UtcNow;
        db.NotificationMessages.Add(new NotificationMessage
        {
            EventCode = t.EventCode, Channel = t.Channel, TemplateId = t.Id, TemplateVersion = t.CurrentVersion, Language = t.Language,
            RecipientUserId = t.Channel == "in-app" ? u.UserId : null, RecipientAddress = t.Channel == "in-app" ? null : address,
            Subject = $"[TEST] {TemplateRenderer.Render(t.Subject ?? t.Name, samples)}",
            Body = $"[TEST] {TemplateRenderer.Render(t.Body, samples)}",
            Status = t.Channel == "in-app" ? DeliveryStatus.Sent : DeliveryStatus.Pending, SentAt = t.Channel == "in-app" ? now : null,
            NextAttemptAt = t.Channel == "in-app" ? null : now, CreatedAt = now, IsTest = true
        });
        audit.Record("notification-template.test-sent", "NotificationTemplate", t.Id.ToString(), new { t.Channel });
        await db.SaveChangesAsync(ct);
        return new TestSendResult(t.Channel == "in-app" ? u.FullName : address, t.Channel);
    }

    public static EmailBranding Branding(TenantConfiguration c, Labels l) => new(
        l.T(c.Tenant.Name), c.Branding.Colors.Primary, l.TOrNull(c.Branding.Footer.Text),
        string.Join(" · ", new[] { l.TOrNull(c.Branding.Contact.Address), c.Branding.Contact.Phone, c.Branding.Contact.Email }.Where(x => !string.IsNullOrWhiteSpace(x))));

    private void Validate(string name, string ev, string channel, string language, string? subject, string body, List<string> recipients, UserContext u, Labels l)
    {
        var errors = new List<FieldError>();
        if (name.Length < 3) errors.Add(l.Error("name", "minLength", new Dictionary<string, object?> { ["min"] = 3 }));
        if (name.Length > 200) errors.Add(l.Error("name", "maxLength", new Dictionary<string, object?> { ["max"] = 200 }));
        if (body.Length > 5000) errors.Add(l.Error("body", "maxLength", new Dictionary<string, object?> { ["max"] = 5000 }));
        if (subject is { Length: > 300 }) errors.Add(l.Error("subject", "maxLength", new Dictionary<string, object?> { ["max"] = 300 }));
        foreach (var issue in validator.ValidateTemplate(ev, channel, language, subject, body, recipients, u.Config))
        {
            var field = issue.Code switch
            {
                "subject.required" => "subject", "recipients.required" or "recipient.unknown" => "recipients",
                "event.unknown" => "event", "channel.unknown" => "channel", "language.notSupported" => "language", _ => "body"
            };
            errors.Add(new FieldError(field, issue.Code, issue.Message));
        }
        if (channel == "sms")
        {
            var m = SmsCalculator.Measure(TemplateRenderer.Render(body, PlaceholderValues.Samples(platform, u.Config, l)), platform.Notifications.Sms);
            if (m.Segments > u.Config.Notifications.Delivery.SmsMaxSegments)
                errors.Add(new FieldError("body", "sms.segments", $"The message needs {m.Segments} SMS segments; the maximum is {u.Config.Notifications.Delivery.SmsMaxSegments}."));
        }
        if (errors.Count > 0) throw new ValidationFailedException(errors, l.Message("validationFailed"));
    }

    private async Task NewVersionAsync(NotificationTemplate t, string name, List<string> recipients, string? subject, string body, string user, string? note, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var next = await db.NotificationTemplateVersions.Where(v => v.TemplateId == t.Id).Select(v => (int?)v.Version).MaxAsync(ct) ?? 0;
        t.Name = name;
        t.Recipients = string.Join(',', recipients);
        t.Subject = subject;
        t.Body = body;
        t.CurrentVersion = next + 1;
        t.ModifiedBy = user;
        t.ModifiedAt = now;
        db.NotificationTemplateVersions.Add(new NotificationTemplateVersion
        {
            TemplateId = t.Id, Version = t.CurrentVersion, Subject = subject, Body = body, Recipients = t.Recipients, ModifiedBy = user, ModifiedAt = now,
            ChangeNote = note is null ? null : FieldValidator.Sanitize(note, false)
        });
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private TemplateSummary Summary(NotificationTemplate t, Labels l) => new(t.Id, t.Code, t.Name,
        new CodeLabel(t.EventCode, platform.Notifications.Events.FirstOrDefault(e => e.Code == t.EventCode)?.Name ?? t.EventCode),
        new CodeLabel(t.Channel, platform.Notifications.Channels.FirstOrDefault(c => c.Code == t.Channel)?.Name ?? t.Channel),
        new CodeLabel(t.Language, platform.FindLanguage(t.Language)?.NativeName ?? t.Language),
        t.RecipientList.Select(r => new CodeLabel(r, platform.Notifications.RecipientTypes.FirstOrDefault(x => x.Code == r)?.Name ?? r)).ToList(),
        t.IsActive, t.CurrentVersion, t.ModifiedBy, t.ModifiedAt);

    private async Task<TemplateDetail> DetailAsync(NotificationTemplate t, Labels l, CancellationToken ct)
    {
        var s = Summary(t, l);
        var versions = await db.NotificationTemplateVersions.AsNoTracking().Where(v => v.TemplateId == t.Id).OrderByDescending(v => v.Version)
            .Select(v => new TemplateVersionDto(v.Version, v.Subject, v.Body, v.ModifiedBy, v.ModifiedAt, v.ChangeNote)).ToListAsync(ct);
        return new TemplateDetail(s.Id, s.Code, s.Name, s.Event, s.Channel, s.Language, s.Recipients, s.IsActive, s.Version, s.ModifiedBy, s.ModifiedAt,
            t.Subject, t.Body, versions);
    }
}
