using System.Text.Json;
using System.Text.Json.Nodes;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Validation;
using Gcmp.SharedKernel;

namespace Gcmp.Configuration;

/// <summary>
/// The effective, typed configuration of one tenant at one configuration version.
/// Instances are immutable snapshots and are safe to cache and share between requests.
/// </summary>
public sealed class TenantConfiguration
{
    public required Guid VersionId { get; init; }
    public required int VersionNumber { get; init; }
    public required ConfigurationPackage Package { get; init; }

    public TenantSection Tenant { get; init; } = new();
    public BrandingSection Branding { get; init; } = new();
    public LocalizationSection Localization { get; init; } = new();
    public OrganizationSection Organization { get; init; } = new();
    public ModulesSection Modules { get; init; } = new();
    public ReferenceDataSection ReferenceData { get; init; } = new();
    public ComplaintCategoriesSection ComplaintCategories { get; init; } = new();
    public WorkflowsSection Workflows { get; init; } = new();
    public LegalFrameworkSection LegalFramework { get; init; } = new();
    public AppealRulesSection AppealRules { get; init; } = new();
    public RolesSection Roles { get; init; } = new();
    public PermissionsSection Permissions { get; init; } = new();
    public SlaRulesSection SlaRules { get; init; } = new();
    public NotificationsSection Notifications { get; init; } = new();
    public DocumentTemplatesSection DocumentTemplates { get; init; } = new();
    public CalendarsSection Calendars { get; init; } = new();
    public IntegrationsSection Integrations { get; init; } = new();
    public DataRetentionSection DataRetention { get; init; } = new();
    public ReportingSection Reporting { get; init; } = new();
    public UiConfigurationSection Ui { get; init; } = new();

    public string TenantId => Tenant.TenantId;

    // ---- lookups ---------------------------------------------------------
    public OrganizationUnitDef? Unit(string? code) => code is null ? null : Organization.Units.FirstOrDefault(u => u.Code == code);
    public ReferenceListDef? List(string code) => ReferenceData.Lists.FirstOrDefault(l => l.Code == code);
    public ReferenceItemDef? ListItem(string list, string? code) => code is null ? null : List(list)?.Items.FirstOrDefault(i => i.Code == code);
    public ComplaintTypeDef? ComplaintType(string? code) => ComplaintCategories.ComplaintTypes.FirstOrDefault(t => t.Code == code);
    public CategoryDef? Category(string? code) => ComplaintCategories.Categories.FirstOrDefault(c => c.Code == code);
    public WorkflowDef? Workflow(string? code) => Workflows.Workflows.FirstOrDefault(w => w.Code == code);
    public StatusDef? Status(string? code) => Workflows.Statuses.FirstOrDefault(s => s.Code == code);
    public RoleDef? Role(string? code) => Roles.Roles.FirstOrDefault(r => r.Code == code);
    public SlaRuleDef? Sla(string? code) => SlaRules.Rules.FirstOrDefault(r => r.Code == code);
    public ChecklistDef? Checklist(string? code) => LegalFramework.Checklists.FirstOrDefault(c => c.Code == code);
    public AppealLevelDef? AppealLevel(int level) => AppealRules.Levels.FirstOrDefault(l => l.Level == level);
    public bool IsModuleEnabled(string module) => Modules.Enabled.Contains(module);
    public bool Feature(string code) => Modules.Features.TryGetValue(code, out var on) && on;

    /// <summary>The unit and all of its descendants.</summary>
    public IReadOnlySet<string> UnitSubtree(string? code)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (code is null) return result;
        var queue = new Queue<string>([code]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!result.Add(current)) continue;
            foreach (var child in Organization.Units.Where(u => u.Parent == current)) queue.Enqueue(child.Code);
        }
        return result;
    }

    /// <summary>Effective permissions of a set of roles, restricted to the platform catalog and tenant scope.</summary>
    public IReadOnlySet<string> PermissionsFor(IEnumerable<string> roles, PlatformConfiguration platform)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in roles)
            if (Permissions.Assignments.TryGetValue(role, out var perms))
                foreach (var p in perms)
                {
                    var def = platform.Permissions.Permissions.FirstOrDefault(d => d.Code.Equals(p, StringComparison.OrdinalIgnoreCase));
                    if (def is not null && def.Scope != "platform") result.Add(def.Code);
                }
        return result;
    }

    /// <summary>Language resolution chain: requested → configured fallbacks → tenant default → English.</summary>
    public IReadOnlyList<string> LanguageChain(string? requested)
    {
        var chain = new List<string>();
        void Add(string? l) { if (!string.IsNullOrWhiteSpace(l) && !chain.Contains(l, StringComparer.OrdinalIgnoreCase)) chain.Add(l); }
        Add(requested);
        if (requested is not null && Localization.Fallback.TryGetValue(requested, out var fb)) fb.ForEach(Add);
        Add(Tenant.DefaultLanguage);
        if (Localization.Fallback.TryGetValue(Tenant.DefaultLanguage, out var dfb)) dfb.ForEach(Add);
        Add("en");
        return chain;
    }

    public string ResolveLanguage(string? requested) =>
        requested is not null && Tenant.SupportedLanguages.Contains(requested, StringComparer.OrdinalIgnoreCase)
            ? Tenant.SupportedLanguages.First(l => l.Equals(requested, StringComparison.OrdinalIgnoreCase))
            : Tenant.DefaultLanguage;
}

/// <summary>Deserializes a configuration package into a typed <see cref="TenantConfiguration"/>.</summary>
public static class TenantConfigurationFactory
{
    public static readonly IReadOnlyDictionary<string, Type> SectionTypes = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
    {
        ["tenant"] = typeof(TenantSection),
        ["branding"] = typeof(BrandingSection),
        ["localization"] = typeof(LocalizationSection),
        ["organization"] = typeof(OrganizationSection),
        ["modules"] = typeof(ModulesSection),
        ["reference-data"] = typeof(ReferenceDataSection),
        ["complaint-categories"] = typeof(ComplaintCategoriesSection),
        ["workflows"] = typeof(WorkflowsSection),
        ["legal-framework"] = typeof(LegalFrameworkSection),
        ["appeal-rules"] = typeof(AppealRulesSection),
        ["roles"] = typeof(RolesSection),
        ["permissions"] = typeof(PermissionsSection),
        ["sla-rules"] = typeof(SlaRulesSection),
        ["notifications"] = typeof(NotificationsSection),
        ["document-templates"] = typeof(DocumentTemplatesSection),
        ["calendars"] = typeof(CalendarsSection),
        ["integrations"] = typeof(IntegrationsSection),
        ["data-retention"] = typeof(DataRetentionSection),
        ["reporting"] = typeof(ReportingSection),
        ["ui-configuration"] = typeof(UiConfigurationSection)
    };

    public static (TenantConfiguration Configuration, List<ValidationIssue> Errors) Build(ConfigurationPackage package, Guid versionId, int versionNumber)
    {
        var errors = new List<ValidationIssue>();
        var sections = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, type) in SectionTypes)
        {
            if (!package.Sections.TryGetValue(name, out var node))
            {
                sections[name] = Activator.CreateInstance(type)!;
                continue;
            }
            try
            {
                sections[name] = node.Deserialize(type, JsonDefaults.Options) ?? Activator.CreateInstance(type)!;
            }
            catch (JsonException ex)
            {
                errors.Add(new ValidationIssue(name, ex.Path ?? "$", "schema.invalid", $"The section has an invalid structure: {ex.Message}"));
                sections[name] = Activator.CreateInstance(type)!;
            }
        }
        foreach (var unknown in package.Sections.Keys.Where(k => !SectionTypes.ContainsKey(k)))
            errors.Add(new ValidationIssue(unknown, "$", "section.unknown", $"Unknown configuration section '{unknown}'."));

        T S<T>(string name) => (T)sections[name];
        var config = new TenantConfiguration
        {
            VersionId = versionId,
            VersionNumber = versionNumber,
            Package = package,
            Tenant = S<TenantSection>("tenant"),
            Branding = S<BrandingSection>("branding"),
            Localization = S<LocalizationSection>("localization"),
            Organization = S<OrganizationSection>("organization"),
            Modules = S<ModulesSection>("modules"),
            ReferenceData = S<ReferenceDataSection>("reference-data"),
            ComplaintCategories = S<ComplaintCategoriesSection>("complaint-categories"),
            Workflows = S<WorkflowsSection>("workflows"),
            LegalFramework = S<LegalFrameworkSection>("legal-framework"),
            AppealRules = S<AppealRulesSection>("appeal-rules"),
            Roles = S<RolesSection>("roles"),
            Permissions = S<PermissionsSection>("permissions"),
            SlaRules = S<SlaRulesSection>("sla-rules"),
            Notifications = S<NotificationsSection>("notifications"),
            DocumentTemplates = S<DocumentTemplatesSection>("document-templates"),
            Calendars = S<CalendarsSection>("calendars"),
            Integrations = S<IntegrationsSection>("integrations"),
            DataRetention = S<DataRetentionSection>("data-retention"),
            Reporting = S<ReportingSection>("reporting"),
            Ui = S<UiConfigurationSection>("ui-configuration")
        };
        return (config, errors);
    }
}

public static class LocalizedTextResolver
{
    public static string Resolve(LocalizedText? text, IReadOnlyList<string> chain)
    {
        if (text is null || text.Count == 0) return "";
        foreach (var lang in chain)
            if (text.TryGetValue(lang, out var value) && !string.IsNullOrWhiteSpace(value)) return value;
        return text.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
    }

    public static string? ResolveOrNull(LocalizedText? text, IReadOnlyList<string> chain)
    {
        var value = Resolve(text, chain);
        return value.Length == 0 ? null : value;
    }
}

public static class JsonNodeExtensions
{
    public static JsonNode ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, JsonDefaults.Options)!;
}
