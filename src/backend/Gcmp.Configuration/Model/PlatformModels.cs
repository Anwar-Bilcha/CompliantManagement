namespace Gcmp.Configuration.Model;

public sealed class PlatformSection
{
    public string ProductName { get; set; } = "";
    public string ConfigurationSchemaVersion { get; set; } = "1.0";
    public string DefaultLanguage { get; set; } = "en";
    public string DefaultTimezone { get; set; } = "UTC";
    public List<string> Calendars { get; set; } = [];
    public List<LanguageDef> Languages { get; set; } = [];
    public List<SectionDef> Sections { get; set; } = [];
}

public sealed class LanguageDef
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string NativeName { get; set; } = "";
    public string Direction { get; set; } = "ltr";
    public string Script { get; set; } = "Latn";
    public string Locale { get; set; } = "";
    public bool UiResources { get; set; }
}

public sealed class SectionDef
{
    public string Code { get; set; } = "";
    public bool Required { get; set; }
}

public sealed class FeatureCatalog
{
    public List<ModuleDef> Modules { get; set; } = [];
    public List<FeatureDef> Features { get; set; } = [];
}

public sealed class ModuleDef
{
    public string Code { get; set; } = "";
    /// <summary>Display name shown to end users, for example as the heading of a permission group.</summary>
    public LocalizedText Name { get; set; } = new();
    public List<string> DependsOn { get; set; } = [];
    public bool Mandatory { get; set; }
}

public sealed class FeatureDef
{
    public string Code { get; set; } = "";
    public string Module { get; set; } = "";
}

public sealed class PermissionCatalog
{
    public List<PermissionDef> Permissions { get; set; } = [];
}

public sealed class PermissionDef
{
    public string Code { get; set; } = "";
    public string Module { get; set; } = "";
    /// <summary>Short name shown to end users when they choose the permissions of a role.</summary>
    public LocalizedText Name { get; set; } = new();
    public LocalizedText? Description { get; set; }
    /// <summary>tenant (grantable to tenant roles) | platform (platform administrators only).</summary>
    public string Scope { get; set; } = "tenant";
    /// <summary>
    /// Set for permissions added after tenants went live: once per tenant, they are granted to the built-in roles that the
    /// tenant's configuration assigns them to. Later changes made on the Roles screen are never overridden.
    /// </summary>
    public string? IntroducedIn { get; set; }
}

public sealed class SecurityDefaults
{
    public PasswordPolicy Password { get; set; } = new();
    public LockoutPolicy Lockout { get; set; } = new();
    public SessionPolicy Session { get; set; } = new();
    public UploadPolicy Uploads { get; set; } = new();
    public RateLimitPolicy RateLimits { get; set; } = new();
    public int PublicUploadTokenMinutes { get; set; } = 60;
}

public sealed class PasswordPolicy
{
    public int MinLength { get; set; } = 10;
    public bool RequireUppercase { get; set; } = true;
    public bool RequireLowercase { get; set; } = true;
    public bool RequireDigit { get; set; } = true;
    public bool RequireSymbol { get; set; }
}

public sealed class LockoutPolicy
{
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
}

public sealed class SessionPolicy
{
    public int AccessTokenMinutes { get; set; } = 30;
    public int RefreshTokenHours { get; set; } = 12;
}

public sealed class UploadPolicy
{
    public int MaxFileSizeMb { get; set; } = 20;
    public int MaxFilesPerSubmission { get; set; } = 10;
    public List<AllowedFileType> AllowedTypes { get; set; } = [];

    /// <summary>The limits that apply to one tenant: the platform limits, tightened (never loosened) by the tenant's own.</summary>
    public UploadPolicy EffectiveFor(TenantUploadPolicyDef? tenant)
    {
        if (tenant is null) return this;
        return new UploadPolicy
        {
            MaxFileSizeMb = tenant.MaxFileSizeMb is { } size && size > 0 ? Math.Min(size, MaxFileSizeMb) : MaxFileSizeMb,
            MaxFilesPerSubmission = tenant.MaxFiles is { } files && files > 0 ? Math.Min(files, MaxFilesPerSubmission) : MaxFilesPerSubmission,
            AllowedTypes = tenant.AllowedExtensions is { Count: > 0 } extensions
                ? AllowedTypes.Where(t => extensions.Contains(t.Extension, StringComparer.OrdinalIgnoreCase)).ToList()
                : AllowedTypes
        };
    }
}

public sealed class AllowedFileType
{
    public string Extension { get; set; } = "";
    public string ContentType { get; set; } = "";
    /// <summary>Hex magic-byte signatures. "@4:66747970" means the signature starts at byte offset 4.</summary>
    public List<string> Signatures { get; set; } = [];
}

public sealed class RateLimitPolicy
{
    public int PublicSubmissionsPerHour { get; set; } = 20;
    public int LoginAttemptsPerMinute { get; set; } = 10;
    public int TrackingRequestsPerMinute { get; set; } = 30;
}

public sealed class NotificationCatalog
{
    public List<ChannelDef> Channels { get; set; } = [];
    public List<RecipientTypeDef> RecipientTypes { get; set; } = [];
    public List<PlaceholderGroupDef> PlaceholderGroups { get; set; } = [];
    public Dictionary<string, List<string>> SensitivityRules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<NotificationEventDef> Events { get; set; } = [];
    public SmsLimits Sms { get; set; } = new();

    public IEnumerable<PlaceholderDef> AllPlaceholders => PlaceholderGroups.SelectMany(g => g.Placeholders);
}

public sealed class ChannelDef
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool External { get; set; }
    public bool RequiresSubject { get; set; }
}

public sealed class RecipientTypeDef
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class PlaceholderGroupDef
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public List<PlaceholderDef> Placeholders { get; set; } = [];
}

public sealed class PlaceholderDef
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Sensitivity { get; set; } = "public";
    public string Sample { get; set; } = "";
}

public sealed class NotificationEventDef
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> PlaceholderGroups { get; set; } = [];
    public List<string> MandatoryPlaceholders { get; set; } = [];
}

public sealed class SmsLimits
{
    public int Gsm7SingleSegment { get; set; } = 160;
    public int Gsm7MultiSegment { get; set; } = 153;
    public int Ucs2SingleSegment { get; set; } = 70;
    public int Ucs2MultiSegment { get; set; } = 67;
}

/// <summary>All platform-level configuration, loaded once at start-up.</summary>
public sealed class PlatformConfiguration
{
    public PlatformSection Platform { get; init; } = new();
    public FeatureCatalog Features { get; init; } = new();
    public PermissionCatalog Permissions { get; init; } = new();
    public SecurityDefaults Security { get; init; } = new();
    public NotificationCatalog Notifications { get; init; } = new();

    public LanguageDef? FindLanguage(string code) =>
        Platform.Languages.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    public bool IsKnownPermission(string code) =>
        Permissions.Permissions.Any(p => p.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>Placeholders allowed for an event and channel, honouring sensitivity rules.</summary>
    public IReadOnlyList<PlaceholderDef> PlaceholdersFor(string eventCode, string? channel)
    {
        var ev = Notifications.Events.FirstOrDefault(e => e.Code == eventCode);
        if (ev is null) return [];
        var groups = Notifications.PlaceholderGroups.Where(g => ev.PlaceholderGroups.Contains(g.Code));
        return groups.SelectMany(g => g.Placeholders)
            .Where(p => channel is null || AllowedOnChannel(p, channel))
            .GroupBy(p => p.Key).Select(g => g.First())
            .ToList();
    }

    public bool AllowedOnChannel(PlaceholderDef placeholder, string channel) =>
        Notifications.SensitivityRules.TryGetValue(placeholder.Sensitivity, out var channels) && channels.Contains(channel);
}
