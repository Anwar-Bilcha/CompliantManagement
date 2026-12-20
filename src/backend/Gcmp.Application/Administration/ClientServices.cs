using Gcmp.Application.Abstractions;
using Gcmp.Application.Common;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Validation;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Administration;

public sealed record LanguageInfo(string Code, string Name, string NativeName, string Direction, string Script, string Locale, IReadOnlyList<string> UiFallback);
public sealed record ContactInfo(string? Address, string? Phone, string? Email, string? Website);
public sealed record BrandingInfo(
    string? LogoUrl, string? FaviconUrl, string PrimaryColor, string SecondaryColor, string AccentColor, string? FontFamily,
    string HeaderTitle, string? HeaderSubtitle, string? FooterText, string? LoginTitle, string? LoginMessage, ContactInfo Contact);
public sealed record PublicPortalInfo(bool Enabled, bool AnonymousSubmission, bool ConfidentialSubmission, bool CitizenRegistration, bool Tracking, string? IntroText,
    bool Drafts = false, bool Rating = false);
public sealed record PublicTenantProfile(
    string TenantId, string Name, string ShortName, string DefaultLanguage, IReadOnlyList<LanguageInfo> Languages, string Calendar, string Timezone,
    BrandingInfo Branding, PublicPortalInfo PublicPortal, IReadOnlyDictionary<string, string> Terminology, int ConfigurationVersion);

public sealed record NavItem(string Key, string Label, string Path, string Icon, int Order, string Group, string? Badge);
public sealed record ListingSettings(IReadOnlyList<int> PageSizeOptions, int DefaultPageSize, int MaxPageSize);
public sealed record ClientConfiguration(
    int ConfigurationVersion, IReadOnlyList<string> Modules, IReadOnlyDictionary<string, bool> Features, IReadOnlyList<NavItem> Navigation,
    IReadOnlyList<StatusRef> Statuses, IReadOnlyList<PriorityRef> Priorities, ListingSettings Listing,
    IReadOnlyDictionary<string, string> Terminology, string Calendar, string Timezone);

/// <summary>Presentation configuration for the SPA. It informs the UI; the backend remains the authority for every rule.</summary>
public sealed class ClientConfigurationService(
    ITenantContext tenant, ITenantConfigurationProvider configs, LabelsFactory labelsFactory, PlatformConfiguration platform, IUserContextAccessor users)
{
    private sealed record NavDef(string Key, string Path, string Icon, string Group, string? Module, Func<UserContext, bool> Allowed, LocalizedText Label, string? Badge = null);

    private static LocalizedText T(string en, string am, string om) => new() { ["en"] = en, ["am"] = am, ["om"] = om };

    private static readonly NavDef[] Navigation =
    [
        new("dashboard", "/dashboard", "layout-dashboard", "main", null, _ => true, T("Dashboard", "ዳሽቦርድ", "Daashboordii")),
        new("tasks", "/tasks", "inbox", "main", "workflow", u => u.Has("tasks.view"), T("My work", "የእኔ ሥራዎች", "Hojii koo"), "tasks"),
        new("complaints", "/complaints", "file-text", "main", "complaint-registry", u => u.Has("complaints.view"), T("Complaints", "ቅሬታዎች", "Komiiwwan")),
        new("reports", "/reports", "bar-chart-3", "main", "reporting", u => u.Has("reports.view"), T("Reports", "ሪፖርቶች", "Gabaasota")),
        new("admin-users", "/admin/users", "users", "admin", "administration", u => u.Has("admin.users"), T("Users", "ተጠቃሚዎች", "Fayyadamtoota")),
        new("admin-roles", "/admin/roles", "key-round", "admin", "administration", u => u.Has("admin.roles"), T("Roles", "ሚናዎች", "Gaheewwan")),
        new("admin-configuration", "/admin/configuration", "settings", "admin", "administration", u => u.Has("admin.configuration") || u.Has("admin.configuration.approve"), T("Configuration", "ውቅረት", "Qindaa'ina")),
        new("admin-notification-templates", "/admin/notification-templates", "mail", "admin", "notifications", u => u.Has("admin.notifications"), T("Notification templates", "የማሳወቂያ አብነቶች", "Fakkiiwwan beeksisaa")),
        new("admin-notification-deliveries", "/admin/notification-deliveries", "send", "admin", "notifications", u => u.Has("admin.notifications"), T("Delivery log", "የመላኪያ መዝገብ", "Galmee ergaa")),
        new("admin-audit", "/admin/audit", "shield-check", "admin", "audit-management", u => u.Has("audit.view"), T("Audit trail", "የኦዲት መዝገብ", "Galmee odiitii")),
        new("admin-retention", "/admin/retention", "archive", "admin", "audit-management", u => u.Has("records.dispose"), T("Records retention", "የመዛግብት ማቆያ", "Kuusaa galmeewwanii"))
    ];

    /// <summary>Menu labels for a language added from a translation workbook (ids "navigation.&lt;key&gt;").</summary>
    public static int AddLanguage(string language, IReadOnlyDictionary<string, string> texts)
    {
        var applied = 0;
        foreach (var nav in Navigation)
            if (texts.TryGetValue($"navigation.{nav.Key}", out var text) && !string.IsNullOrWhiteSpace(text)) { nav.Label[language] = text; applied++; }
        return applied;
    }

    public async Task<PublicTenantProfile> PublicProfileAsync(string apiBase, CancellationToken ct)
    {
        var c = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var l = labelsFactory.For(c);
        string? Asset(string? path) => path is null || !c.Package.Assets.ContainsKey(path) ? null
            : $"{apiBase}/public/tenant/assets/{Uri.EscapeDataString(Path.GetFileName(path))}?tenant={Uri.EscapeDataString(c.TenantId)}&v={c.VersionNumber}";
        var b = c.Branding;
        return new PublicTenantProfile(
            c.TenantId, l.T(c.Tenant.Name), l.T(c.Tenant.ShortName) is { Length: > 0 } sn ? sn : l.T(c.Tenant.Name), c.Tenant.DefaultLanguage,
            Languages(c), c.Tenant.Calendar, c.Tenant.Timezone,
            new BrandingInfo(Asset(b.Logo), Asset(b.Favicon ?? b.Logo), b.Colors.Primary, b.Colors.Secondary, b.Colors.Accent, b.FontFamily,
                l.T(b.Header.Title), l.TOrNull(b.Header.Subtitle), l.TOrNull(b.Footer.Text), l.TOrNull(b.Login.Title), l.TOrNull(b.Login.Message),
                new ContactInfo(l.TOrNull(b.Contact.Address), b.Contact.Phone, b.Contact.Email, b.Contact.Website)),
            new PublicPortalInfo(c.IsModuleEnabled("public-portal"), c.Feature("anonymousSubmission"), c.Feature("confidentialSubmission"),
                c.Feature("citizenRegistration"), c.Feature("publicTracking"), l.TOrNull(c.Ui.PublicPortal.IntroText),
                c.Feature("submissionDrafts"), c.Feature("serviceRating")),
            Terminology(c, l), c.VersionNumber);
    }

    public async Task<ClientConfiguration> ClientAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var c = u.Config;
        var l = labelsFactory.For(c);
        var nav = Navigation
            .Where(n => n.Module is null || c.IsModuleEnabled(n.Module))
            .Where(n => n.Allowed(u))
            .Select(n =>
            {
                var cfg = c.Ui.Navigation.FirstOrDefault(x => x.Key == n.Key);
                var label = c.Ui.Labels.TryGetValue($"nav.{n.Key}", out var custom) ? l.T(custom) : l.T(n.Label);
                return (Item: new NavItem(n.Key, label, n.Path, n.Icon, cfg?.Order ?? 100, n.Group, n.Badge), Visible: cfg?.Visible ?? true);
            })
            .Where(x => x.Visible).Select(x => x.Item).OrderBy(n => n.Order).ToList();
        return new ClientConfiguration(
            c.VersionNumber, c.Modules.Enabled, c.Modules.Features, nav,
            c.Workflows.Statuses.Select(s => l.Status(s.Code)).ToList(),
            (c.List("priority")?.Items ?? []).OrderBy(i => i.Rank).Select(i => l.Priority(i.Code)).ToList(),
            new ListingSettings(c.Ui.Listing.PageSizeOptions, c.Ui.Listing.DefaultPageSize, c.Ui.Listing.MaxPageSize),
            Terminology(c, l), c.Tenant.Calendar, c.Tenant.Timezone);
    }

    public async Task<(byte[] Content, string ContentType)?> AssetAsync(string fileName, CancellationToken ct)
    {
        var c = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var asset = c.Package.Assets.FirstOrDefault(a => Path.GetFileName(a.Key).Equals(fileName, StringComparison.OrdinalIgnoreCase));
        return asset.Value is null ? null : (asset.Value.Bytes(), asset.Value.ContentType);
    }

    public async Task<object> ManifestAsync(string apiBase, CancellationToken ct)
    {
        var profile = await PublicProfileAsync(apiBase, ct);
        var c = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var icons = profile.Branding.LogoUrl is null ? Array.Empty<object>()
            : [new { src = profile.Branding.LogoUrl, sizes = "any", type = c.Package.Assets.GetValueOrDefault(c.Branding.Logo!)?.ContentType ?? "image/svg+xml", purpose = "any" }];
        return new
        {
            name = profile.Name,
            short_name = profile.ShortName,
            description = profile.Branding.HeaderTitle,
            start_url = $"/?tenant={Uri.EscapeDataString(profile.TenantId)}",
            scope = "/",
            display = "standalone",
            background_color = "#ffffff",
            theme_color = profile.Branding.PrimaryColor,
            lang = profile.DefaultLanguage,
            dir = profile.Languages.FirstOrDefault(x => x.Code == profile.DefaultLanguage)?.Direction ?? "ltr",
            icons
        };
    }

    private IReadOnlyList<LanguageInfo> Languages(TenantConfiguration c) =>
        c.Tenant.SupportedLanguages.Select(platform.FindLanguage).Where(x => x is not null)
            .Select(x => new LanguageInfo(x!.Code, x.Name, x.NativeName, x.Direction, x.Script,
                c.Localization.Formats.TryGetValue(x.Code, out var f) && f.Locale.Length > 0 ? f.Locale : x.Locale,
                c.LanguageChain(x.Code).Skip(1).ToList())).ToList();

    private static IReadOnlyDictionary<string, string> Terminology(TenantConfiguration c, Labels l) =>
        c.Localization.Terminology.ToDictionary(kv => kv.Key, kv => l.T(kv.Value));
}

public sealed record NotificationItem(Guid Id, string Subject, string Body, string EventCode, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt, string? Link);
public sealed record NotificationPage(IReadOnlyList<NotificationItem> Items, int Page, int PageSize, int TotalCount, int TotalPages, int UnreadCount);

public sealed class InAppNotificationService(ITenantDbContext db, IUserContextAccessor users, IClock clock)
{
    private IQueryable<NotificationMessage> Mine(Guid userId) =>
        db.NotificationMessages.Where(m => m.Channel == "in-app" && m.RecipientUserId == userId);

    public async Task<NotificationPage> ListAsync(bool unreadOnly, int page, int pageSize, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        page = Math.Max(1, page);
        pageSize = pageSize is <= 0 or > 100 ? 20 : pageSize;
        var q = Mine(u.UserId).AsNoTracking();
        if (unreadOnly) q = q.Where(m => m.ReadAt == null);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(m => m.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(m => new NotificationItem(m.Id, m.Subject ?? "", m.Body, m.EventCode, m.CreatedAt, m.ReadAt, m.Link)).ToListAsync(ct);
        var unread = await Mine(u.UserId).CountAsync(m => m.ReadAt == null, ct);
        return new NotificationPage(items, page, pageSize, total, (int)Math.Ceiling(total / (double)pageSize), unread);
    }

    public async Task<int> UnreadCountAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        return await Mine(u.UserId).CountAsync(m => m.ReadAt == null, ct);
    }

    public async Task MarkReadAsync(Guid? id, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var q = Mine(u.UserId).Where(m => m.ReadAt == null);
        if (id is not null) q = q.Where(m => m.Id == id);
        foreach (var m in await q.ToListAsync(ct)) m.ReadAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
