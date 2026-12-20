using System.Globalization;
using System.Text.RegularExpressions;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Rules;

namespace Gcmp.Configuration.Validation;

public sealed record ValidationIssue(string Section, string Path, string Code, string Message);

public sealed record ValidationReport(bool IsValid, IReadOnlyList<ValidationIssue> Errors, IReadOnlyList<ValidationIssue> Warnings);

/// <summary>
/// Validates a tenant configuration package before it can be approved or activated:
/// schema, required values, duplicate identifiers, reference integrity, workflow transitions,
/// permission references, organization hierarchy, languages, SLA rules, notification
/// placeholders, document templates and module dependencies.
/// </summary>
public sealed class ConfigurationValidator(PlatformConfiguration platform)
{
    private static readonly Regex Placeholder = new(@"\{([A-Za-z][A-Za-z0-9]*)\}", RegexOptions.Compiled);
    private static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);
    private static readonly string[] WeekDays = Enum.GetNames<DayOfWeek>();

    public ValidationReport Validate(ConfigurationPackage package, string? expectedTenantId = null)
    {
        var (config, schemaErrors) = TenantConfigurationFactory.Build(package, Guid.Empty, 0);
        var ctx = new Ctx();
        ctx.Errors.AddRange(schemaErrors);

        foreach (var section in platform.Platform.Sections.Where(s => s.Required))
            if (!package.Sections.ContainsKey(section.Code))
                ctx.Error(section.Code, "$", "section.missing", $"Required section '{section.Code}' is missing.");

        ValidateTenant(config, ctx, expectedTenantId);
        ValidateBranding(config, package, ctx);
        ValidateLocalization(config, ctx);
        ValidateOrganization(config, ctx);
        ValidateModules(config, ctx);
        ValidateReferenceData(config, ctx);
        ValidateRoles(config, ctx);
        ValidateComplaintCategories(config, ctx);
        ValidateSla(config, ctx);
        ValidateLegal(config, ctx);
        ValidateWorkflows(config, ctx);
        ValidateAppealRules(config, ctx);
        ValidateCalendars(config, ctx);
        ValidateNotifications(config, ctx);
        ValidateIntegrations(config, ctx);
        ValidateDocuments(config, ctx);
        ValidateReporting(config, ctx);
        ValidateUi(config, ctx);

        return new ValidationReport(ctx.Errors.Count == 0, ctx.Errors, ctx.Warnings);
    }

    private sealed class Ctx
    {
        public List<ValidationIssue> Errors { get; } = [];
        public List<ValidationIssue> Warnings { get; } = [];
        public void Error(string section, string path, string code, string message) => Errors.Add(new(section, path, code, message));
        public void Warn(string section, string path, string code, string message) => Warnings.Add(new(section, path, code, message));

        public void Unique<T>(string section, string path, IEnumerable<T> items, Func<T, string> key, string what)
        {
            foreach (var dup in items.GroupBy(key).Where(g => g.Count() > 1))
                Error(section, path, "duplicate.identifier", $"Duplicate {what} '{dup.Key}'.");
        }

        public void RequireText(string section, string path, LocalizedText? text, string defaultLanguage, string what)
        {
            if (text is null || text.Count == 0 || text.Values.All(string.IsNullOrWhiteSpace))
                Error(section, path, "required", $"{what} is required.");
            else if (!text.ContainsKey(defaultLanguage))
                Warn(section, path, "translation.missing", $"{what} has no text in the default language '{defaultLanguage}'.");
        }

        public void RequireCode(string section, string path, string? code, string what)
        {
            if (string.IsNullOrWhiteSpace(code)) Error(section, path, "required", $"{what} code is required.");
            else if (!Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9._-]*$"))
                Error(section, path, "code.invalid", $"{what} code '{code}' may only contain letters, digits, '.', '_' and '-'.");
        }
    }

    // ---- tenant ------------------------------------------------------------
    private void ValidateTenant(TenantConfiguration c, Ctx ctx, string? expectedTenantId)
    {
        const string s = "tenant";
        var t = c.Tenant;
        ctx.RequireCode(s, "tenantId", t.TenantId, "Tenant");
        if (expectedTenantId is not null && t.TenantId != expectedTenantId)
            ctx.Error(s, "tenantId", "tenant.mismatch", $"Tenant id '{t.TenantId}' does not match '{expectedTenantId}'.");
        ctx.RequireText(s, "name", t.Name, t.DefaultLanguage, "Institution name");
        if (t.SupportedLanguages.Count == 0) ctx.Error(s, "supportedLanguages", "required", "At least one language is required.");
        foreach (var lang in t.SupportedLanguages.Where(l => platform.FindLanguage(l) is null))
            ctx.Error(s, "supportedLanguages", "language.unknown", $"Language '{lang}' is not supported by the platform.");
        if (!t.SupportedLanguages.Contains(t.DefaultLanguage))
            ctx.Error(s, "defaultLanguage", "language.notSupported", $"Default language '{t.DefaultLanguage}' must be one of the supported languages.");
        if (!platform.Platform.Calendars.Contains(t.Calendar))
            ctx.Error(s, "calendar", "calendar.unknown", $"Calendar '{t.Calendar}' is not supported.");
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(t.Timezone, out _))
            ctx.Error(s, "timezone", "timezone.unknown", $"Time zone '{t.Timezone}' is not recognised.");
        if (!KnownCatalogs.DeploymentModes.Contains(t.DeploymentMode))
            ctx.Error(s, "deploymentMode", "value.invalid", $"Deployment mode must be one of {string.Join(", ", KnownCatalogs.DeploymentModes)}.");
        if (t.DeploymentMode == "DedicatedDatabase" && string.IsNullOrWhiteSpace(t.ConnectionStringName))
            ctx.Error(s, "connectionStringName", "required", "A dedicated database deployment requires a connection string name (the connection string itself is kept in secure configuration).");
        ValidateNumberFormat(t.ReferenceNumber, "referenceNumber", ctx);
        if (t.DecisionNumber is not null) ValidateNumberFormat(t.DecisionNumber, "decisionNumber", ctx);
        if (t.Uploads is { } up)
        {
            var limits = platform.Security.Uploads;
            if (up.MaxFileSizeMb is { } size && (size <= 0 || size > limits.MaxFileSizeMb))
                ctx.Error(s, "uploads.maxFileSizeMb", "range.invalid", $"The file size limit must be between 1 and the platform limit of {limits.MaxFileSizeMb} MB.");
            if (up.MaxFiles is { } files && (files <= 0 || files > limits.MaxFilesPerSubmission))
                ctx.Error(s, "uploads.maxFiles", "range.invalid", $"The file count limit must be between 1 and the platform limit of {limits.MaxFilesPerSubmission}.");
            foreach (var ext in (up.AllowedExtensions ?? []).Where(e => limits.AllowedTypes.All(a => !a.Extension.Equals(e, StringComparison.OrdinalIgnoreCase))))
                ctx.Error(s, "uploads.allowedExtensions", "value.invalid", $"'{ext}' is not allowed by the platform upload policy.");
            if (up.AllowedExtensions is { Count: 0 }) ctx.Error(s, "uploads.allowedExtensions", "required", "List at least one file type, or remove the setting.");
        }
    }

    private void ValidateNumberFormat(NumberFormatDef f, string path, Ctx ctx)
    {
        if (!Regex.IsMatch(f.Format, @"\{SEQUENCE(:\d)?\}"))
            ctx.Error("tenant", $"{path}.format", "format.invalid", "The number format must contain a {SEQUENCE} or {SEQUENCE:n} token.");
        var unknown = Regex.Matches(f.Format, @"\{([A-Z_]+)(:\d)?\}").Select(m => m.Groups[1].Value)
            .Where(tok => tok is not ("TENANT_PREFIX" or "YEAR" or "MONTH" or "CATEGORY" or "SEQUENCE"));
        foreach (var tok in unknown)
            ctx.Error("tenant", $"{path}.format", "format.token", $"Unknown number format token '{{{tok}}}'.");
        if (f.Format.Contains("{TENANT_PREFIX}") && string.IsNullOrWhiteSpace(f.TenantPrefix))
            ctx.Error("tenant", $"{path}.tenantPrefix", "required", "A tenant prefix is required by the number format.");
        if (!platform.Platform.Calendars.Contains(f.YearCalendar))
            ctx.Error("tenant", $"{path}.yearCalendar", "calendar.unknown", $"Calendar '{f.YearCalendar}' is not supported.");
        if (f.SequenceScope is not ("year" or "all"))
            ctx.Error("tenant", $"{path}.sequenceScope", "value.invalid", "Sequence scope must be 'year' or 'all'.");
    }

    // ---- branding ----------------------------------------------------------
    private static void ValidateBranding(TenantConfiguration c, ConfigurationPackage package, Ctx ctx)
    {
        const string s = "branding";
        foreach (var (name, value) in new[] { ("primary", c.Branding.Colors.Primary), ("secondary", c.Branding.Colors.Secondary), ("accent", c.Branding.Colors.Accent) })
        {
            if (!HexColor.IsMatch(value)) { ctx.Error(s, $"colors.{name}", "color.invalid", $"Color '{value}' must be a #RRGGBB value."); continue; }
            if (ContrastWithWhite(value) < 4.5)
                ctx.Warn(s, $"colors.{name}", "color.contrast", $"Color {value} has insufficient contrast against white text; the interface will darken it automatically to stay accessible.");
        }
        foreach (var (path, asset) in new[] { ("logo", c.Branding.Logo), ("favicon", c.Branding.Favicon) })
            if (asset is not null && !package.Assets.ContainsKey(asset))
                ctx.Error(s, path, "asset.missing", $"Asset '{asset}' is not part of the configuration package.");
        ctx.RequireText(s, "header.title", c.Branding.Header.Title, c.Tenant.DefaultLanguage, "Header title");
    }

    public static double ContrastWithWhite(string hex)
    {
        static double Channel(int v) { var c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        var r = int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber);
        var g = int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber);
        var b = int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber);
        var l = 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
        return 1.05 / (l + 0.05);
    }

    // ---- localization ------------------------------------------------------
    private void ValidateLocalization(TenantConfiguration c, Ctx ctx)
    {
        const string s = "localization";
        foreach (var (lang, chain) in c.Localization.Fallback)
        {
            if (platform.FindLanguage(lang) is null) ctx.Error(s, $"fallback.{lang}", "language.unknown", $"Language '{lang}' is not supported by the platform.");
            foreach (var fb in chain.Where(f => platform.FindLanguage(f) is null))
                ctx.Error(s, $"fallback.{lang}", "language.unknown", $"Fallback language '{fb}' is not supported by the platform.");
            if (chain.Contains(lang)) ctx.Error(s, $"fallback.{lang}", "fallback.cycle", $"Language '{lang}' cannot fall back to itself.");
        }
        foreach (var lang in c.Tenant.SupportedLanguages)
        {
            var def = platform.FindLanguage(lang);
            if (def is { UiResources: false } && !c.Localization.Fallback.ContainsKey(lang))
                ctx.Warn(s, $"fallback.{lang}", "fallback.missing", $"Language '{lang}' has no interface translations; configure a fallback language for it.");
        }
    }

    // ---- organization -----------------------------------------------------
    private static void ValidateOrganization(TenantConfiguration c, Ctx ctx)
    {
        const string s = "organization";
        var units = c.Organization.Units;
        ctx.Unique(s, "unitTypes", c.Organization.UnitTypes, t => t.Code, "unit type");
        ctx.Unique(s, "units", units, u => u.Code, "organizational unit");
        if (units.Count == 0) ctx.Error(s, "units", "required", "At least one organizational unit is required.");
        for (var i = 0; i < units.Count; i++)
        {
            var u = units[i];
            var p = $"units[{u.Code}]";
            ctx.RequireCode(s, p, u.Code, "Unit");
            ctx.RequireText(s, $"{p}.name", u.Name, c.Tenant.DefaultLanguage, "Unit name");
            if (c.Organization.UnitTypes.All(t => t.Code != u.Type)) ctx.Error(s, $"{p}.type", "reference.invalid", $"Unit type '{u.Type}' is not defined.");
            if (u.Parent is not null && units.All(x => x.Code != u.Parent)) ctx.Error(s, $"{p}.parent", "reference.invalid", $"Parent unit '{u.Parent}' does not exist.");
            if (u.HeadRole is not null && c.Role(u.HeadRole) is null) ctx.Error(s, $"{p}.headRole", "reference.invalid", $"Role '{u.HeadRole}' is not defined.");
        }
        foreach (var u in units)
        {
            var seen = new HashSet<string>();
            var cur = u;
            while (cur?.Parent is not null)
            {
                if (!seen.Add(cur.Code)) { ctx.Error(s, $"units[{u.Code}].parent", "hierarchy.cycle", $"Unit '{u.Code}' is part of a hierarchy cycle."); break; }
                cur = units.FirstOrDefault(x => x.Code == cur.Parent);
            }
        }
    }

    // ---- modules ----------------------------------------------------------
    private void ValidateModules(TenantConfiguration c, Ctx ctx)
    {
        const string s = "modules";
        var catalog = platform.Features;
        foreach (var m in c.Modules.Enabled)
        {
            var def = catalog.Modules.FirstOrDefault(x => x.Code == m);
            if (def is null) { ctx.Error(s, "enabled", "module.unknown", $"Module '{m}' is not provided by the platform."); continue; }
            foreach (var dep in def.DependsOn.Where(d => !c.Modules.Enabled.Contains(d)))
                ctx.Error(s, "enabled", "module.dependency", $"Module '{m}' requires module '{dep}' to be enabled.");
        }
        foreach (var mandatory in catalog.Modules.Where(m => m.Mandatory && !c.Modules.Enabled.Contains(m.Code)))
            ctx.Error(s, "enabled", "module.mandatory", $"Module '{mandatory.Code}' is mandatory.");
        foreach (var (feature, on) in c.Modules.Features)
        {
            var def = catalog.Features.FirstOrDefault(f => f.Code.Equals(feature, StringComparison.OrdinalIgnoreCase));
            if (def is null) ctx.Error(s, $"features.{feature}", "feature.unknown", $"Feature '{feature}' is not provided by the platform.");
            else if (on && !c.Modules.Enabled.Contains(def.Module))
                ctx.Error(s, $"features.{feature}", "module.dependency", $"Feature '{feature}' requires module '{def.Module}'.");
        }
    }

    // ---- reference data ---------------------------------------------------
    private static void ValidateReferenceData(TenantConfiguration c, Ctx ctx)
    {
        const string s = "reference-data";
        ctx.Unique(s, "lists", c.ReferenceData.Lists, l => l.Code, "list");
        foreach (var list in c.ReferenceData.Lists)
        {
            var p = $"lists[{list.Code}]";
            ctx.RequireCode(s, p, list.Code, "List");
            if (KnownCatalogs.SystemLookupSources.Contains(list.Code))
                ctx.Error(s, p, "code.reserved", $"List code '{list.Code}' is reserved by the platform.");
            ctx.Unique(s, $"{p}.items", list.Items, i => i.Code, "list item");
            var parent = list.ParentList is null ? null : c.List(list.ParentList);
            if (list.ParentList is not null && parent is null)
                ctx.Error(s, $"{p}.parentList", "reference.invalid", $"Parent list '{list.ParentList}' does not exist.");
            foreach (var item in list.Items)
            {
                ctx.RequireCode(s, $"{p}.items[{item.Code}]", item.Code, "Item");
                ctx.RequireText(s, $"{p}.items[{item.Code}].label", item.Label, c.Tenant.DefaultLanguage, "Item label");
                if (item.Tone is not null && !StatusDef.Tones.Contains(item.Tone))
                    ctx.Error(s, $"{p}.items[{item.Code}].tone", "value.invalid", $"Tone '{item.Tone}' is not supported.");
                if (parent is not null && (item.Parent is null || parent.Items.All(x => x.Code != item.Parent)))
                    ctx.Error(s, $"{p}.items[{item.Code}].parent", "reference.invalid", $"Item '{item.Code}' must reference an item of list '{parent.Code}'.");
            }
        }
        if (c.List("priority") is null) ctx.Error(s, "lists", "list.required", "A 'priority' list is required.");
        if (c.List("evidence-type") is null && c.IsModuleEnabled("evidence")) ctx.Error(s, "lists", "list.required", "An 'evidence-type' list is required when the evidence module is enabled.");
    }

    // ---- roles & permissions ----------------------------------------------
    private void ValidateRoles(TenantConfiguration c, Ctx ctx)
    {
        ctx.Unique("roles", "roles", c.Roles.Roles, r => r.Code, "role");
        foreach (var r in c.Roles.Roles)
        {
            ctx.RequireCode("roles", $"roles[{r.Code}]", r.Code, "Role");
            ctx.RequireText("roles", $"roles[{r.Code}].name", r.Name, c.Tenant.DefaultLanguage, "Role name");
            if (!RoleDef.Scopes.Contains(r.Scope)) ctx.Error("roles", $"roles[{r.Code}].scope", "value.invalid", $"Scope must be one of {string.Join(", ", RoleDef.Scopes)}.");
        }
        foreach (var (role, perms) in c.Permissions.Assignments)
        {
            if (c.Role(role) is null) ctx.Error("permissions", $"assignments.{role}", "reference.invalid", $"Role '{role}' is not defined.");
            foreach (var p in perms)
            {
                var def = platform.Permissions.Permissions.FirstOrDefault(x => x.Code.Equals(p, StringComparison.OrdinalIgnoreCase));
                if (def is null) ctx.Error("permissions", $"assignments.{role}", "permission.unknown", $"Permission '{p}' is not in the platform permission catalog.");
                else if (def.Scope == "platform") ctx.Error("permissions", $"assignments.{role}", "permission.platformOnly", $"Permission '{p}' is reserved for platform administrators.");
            }
        }
    }

    // ---- complaint categories ---------------------------------------------
    private static void ValidateComplaintCategories(TenantConfiguration c, Ctx ctx)
    {
        const string s = "complaint-categories";
        var cc = c.ComplaintCategories;
        if (cc.Description.MinLength < 0 || cc.Description.MaxLength < cc.Description.MinLength || cc.Description.MaxLength == 0)
            ctx.Error(s, "description", "range.invalid", "Description length limits are invalid.");
        if (cc.Subject.MaxLength < cc.Subject.MinLength || cc.Subject.MaxLength == 0)
            ctx.Error(s, "subject", "range.invalid", "Subject length limits are invalid.");
        ctx.Unique(s, "complaintTypes", cc.ComplaintTypes, t => t.Code, "complaint type");
        ctx.Unique(s, "categories", cc.Categories, x => x.Code, "category");
        ctx.Unique(s, "fieldGroups", cc.FieldGroups, g => g.Code, "field group");
        foreach (var g in cc.FieldGroups)
        {
            ctx.RequireCode(s, $"fieldGroups[{g.Code}]", g.Code, "Field group");
            ctx.RequireText(s, $"fieldGroups[{g.Code}].label", g.Label, c.Tenant.DefaultLanguage, "Field group label");
            if (!FieldGroupDef.Steps.Contains(g.Step)) ctx.Error(s, $"fieldGroups[{g.Code}].step", "value.invalid", $"Step must be one of {string.Join(", ", FieldGroupDef.Steps)}.");
        }
        var groups = cc.FieldGroups.Select(g => g.Code).ToHashSet();
        if (cc.ComplaintTypes.Count == 0) ctx.Error(s, "complaintTypes", "required", "At least one complaint type is required.");
        foreach (var t in cc.ComplaintTypes)
            ValidateComplaintType(c, t, ctx);
        ValidateFields(c, cc.CommonFields, s, "commonFields", ctx, CategoryFact, groups: groups, allowFiles: true);
        foreach (var cat in cc.Categories)
        {
            var p = $"categories[{cat.Code}]";
            ctx.RequireCode(s, p, cat.Code, "Category");
            ctx.RequireText(s, $"{p}.label", cat.Label, c.Tenant.DefaultLanguage, "Category label");
            if (c.ComplaintType(cat.ComplaintType) is null) ctx.Error(s, $"{p}.complaintType", "reference.invalid", $"Complaint type '{cat.ComplaintType}' is not defined.");
            if (c.ListItem("priority", cat.DefaultPriority) is null) ctx.Error(s, $"{p}.defaultPriority", "reference.invalid", $"Priority '{cat.DefaultPriority}' is not defined.");
            if (c.Unit(cat.RoutingUnit) is null) ctx.Error(s, $"{p}.routingUnit", "reference.invalid", $"Routing unit '{cat.RoutingUnit}' does not exist.");
            if (string.IsNullOrWhiteSpace(cat.ReferenceCode)) ctx.Error(s, $"{p}.referenceCode", "required", "A reference code is required.");
            ctx.Unique(s, $"{p}.subcategories", cat.Subcategories, x => x.Code, "subcategory");
            foreach (var att in cat.RequiredAttachments.Where(a => c.ListItem("evidence-type", a) is null))
                ctx.Error(s, $"{p}.requiredAttachments", "reference.invalid", $"Evidence type '{att}' is not defined.");
            var all = cc.CommonFields.Concat(cat.Fields).ToList();
            ctx.Unique(s, $"{p}.fields", all, f => f.Key, "field key (category fields must not reuse common field keys)");
            ValidateFields(c, cat.Fields, s, $"{p}.fields", ctx, CategoryFact, all, groups: groups, allowFiles: true);
        }
        var allKeys = cc.CommonFields.Concat(cc.Categories.SelectMany(x => x.Fields)).Select(f => f.Key).ToHashSet();
        foreach (var rule in cc.PriorityRules)
        {
            foreach (var e in RuleEngine.Validate(rule.When, f => CategoryFact(f) || (f.StartsWith("fields.") && allKeys.Contains(f[7..])), $"priorityRules[{rule.Code}].when"))
                ctx.Error(s, $"priorityRules[{rule.Code}]", "rule.invalid", e);
            if (c.ListItem("priority", rule.Priority) is null) ctx.Error(s, $"priorityRules[{rule.Code}].priority", "reference.invalid", $"Priority '{rule.Priority}' is not defined.");
        }
    }

    private static bool CategoryFact(string f) => f is "subcategory" or "category" or "complaintType" or "confidentiality" or "intakeChannel";

    /// <summary>Form rules, instructions, routing and escalation of one complaint type (service).</summary>
    private static void ValidateComplaintType(TenantConfiguration c, ComplaintTypeDef t, Ctx ctx)
    {
        const string s = "complaint-categories";
        var p = $"complaintTypes[{t.Code}]";
        var cc = c.ComplaintCategories;
        ctx.RequireCode(s, p, t.Code, "Complaint type");
        ctx.RequireText(s, $"{p}.label", t.Label, c.Tenant.DefaultLanguage, "Complaint type label");
        if (c.Workflow(t.Workflow) is null) ctx.Error(s, $"{p}.workflow", "reference.invalid", $"Workflow '{t.Workflow}' is not defined.");
        if (!ComplaintTypeDef.TextModes.Contains(t.SubjectMode)) ctx.Error(s, $"{p}.subjectMode", "value.invalid", "subjectMode must be required, optional or hidden.");
        if (!ComplaintTypeDef.TextModes.Contains(t.DescriptionMode)) ctx.Error(s, $"{p}.descriptionMode", "value.invalid", "descriptionMode must be required, optional or hidden.");
        if (!ComplaintTypeDef.ContactRules.Contains(t.ContactRule)) ctx.Error(s, $"{p}.contactRule", "value.invalid", $"contactRule must be one of {string.Join(", ", ComplaintTypeDef.ContactRules)}.");
        if (t.IdentityModes is { } modes)
        {
            if (modes.Count == 0) ctx.Error(s, $"{p}.identityModes", "required", "Offer at least one identity mode, or remove the setting.");
            foreach (var m in modes.Where(m => !ComplaintTypeDef.IdentityModeCodes.Contains(m)))
                ctx.Error(s, $"{p}.identityModes", "value.invalid", $"Identity mode '{m}' is not supported.");
        }
        if (t.Tier is <= 0) ctx.Error(s, $"{p}.tier", "range.invalid", "The tier must be a positive number.");
        if (t.AcknowledgeInstructions && (t.Instructions is null || t.Instructions.Values.All(string.IsNullOrWhiteSpace)))
            ctx.Error(s, $"{p}.instructions", "required", "Instructions are required when the applicant must acknowledge them.");
        if (t.ReceiptTemplate is { } rt && c.DocumentTemplates.Templates.All(x => x.Code != rt))
            ctx.Error(s, $"{p}.receiptTemplate", "reference.invalid", $"Document template '{rt}' is not defined.");

        // Fields reachable for this type: common fields and the fields of its categories.
        var typeFields = cc.CommonFields.Concat(cc.Categories.Where(x => x.ComplaintType == t.Code).SelectMany(x => x.Fields)).ToList();
        FieldDef? TypeField(string key) => typeFields.FirstOrDefault(f => f.Key == key);
        if (t.SubjectMode == "hidden" && t.SummaryField is null)
            ctx.Warn(s, $"{p}.summaryField", "field.summary", "A hidden subject is composed from the summary field; without one the service name alone is used.");
        if (t.SummaryField is { } sf && TypeField(sf) is not { Type: "select" or "radio" })
            ctx.Error(s, $"{p}.summaryField", "reference.invalid", $"Summary field '{sf}' must be a select field of this service.");
        if (t.RoutingField is { } rf && TypeField(rf) is not { Type: "select", Options.List: "organization-units", Required: true })
            ctx.Error(s, $"{p}.routingField", "reference.invalid", $"Routing field '{rf}' must be a required select of organization-units in this service.");

        if (t.Escalation is not { } e) return;
        if (e.From.Count == 0) ctx.Error(s, $"{p}.escalation.from", "required", "List the services that can be escalated into this one.");
        foreach (var from in e.From)
        {
            if (from == t.Code) ctx.Error(s, $"{p}.escalation.from", "value.invalid", "A service cannot be escalated into itself.");
            else if (c.ComplaintType(from) is null) ctx.Error(s, $"{p}.escalation.from", "reference.invalid", $"Complaint type '{from}' is not defined.");
        }
        if (e.DeadlineDays is <= 0) ctx.Error(s, $"{p}.escalation.deadlineDays", "range.invalid", "The escalation deadline must be positive (or removed for no limit).");
        if (e.ParentDecisionField is { } pdf && TypeField(pdf) is not { Type: "file" })
            ctx.Error(s, $"{p}.escalation.parentDecisionField", "reference.invalid", $"'{pdf}' must be a file field of this service.");
        var sourceFields = cc.CommonFields.Concat(cc.Categories.Where(x => e.From.Contains(x.ComplaintType)).SelectMany(x => x.Fields)).ToList();
        foreach (var (target, source) in e.Prefill)
        {
            if (TypeField(target) is not { } tf) { ctx.Error(s, $"{p}.escalation.prefill.{target}", "reference.invalid", $"Field '{target}' does not exist in this service."); continue; }
            var ok = source switch
            {
                "decision.date" => tf.Type is "date",
                "decision.number" or "case.referenceNumber" => tf.Type is "text",
                _ when source.StartsWith("fields.") => sourceFields.Any(f => f.Key == source[7..] && f.Type != "file"),
                _ when source.StartsWith("files.") => tf.Type == "file" && sourceFields.Any(f => f.Key == source[6..] && f.Type == "file"),
                _ => false
            };
            if (!ok) ctx.Error(s, $"{p}.escalation.prefill.{target}", "reference.invalid",
                $"'{source}' is not a valid source for '{target}' (use fields.<key>, files.<key>, decision.date, decision.number or case.referenceNumber of a matching type).");
        }
    }

    private static void ValidateFields(TenantConfiguration c, List<FieldDef> fields, string s, string path, Ctx ctx,
        Func<string, bool> extraFacts, List<FieldDef>? scope = null, string valuePrefix = "fields.",
        IReadOnlySet<string>? groups = null, bool allowFiles = false)
    {
        scope ??= fields;
        ctx.Unique(s, path, fields, f => f.Key, "field key");
        foreach (var f in fields)
        {
            var p = $"{path}[{f.Key}]";
            if (string.IsNullOrWhiteSpace(f.Key) || !Regex.IsMatch(f.Key, "^[a-zA-Z][a-zA-Z0-9]*$"))
                ctx.Error(s, p, "field.key", $"Field key '{f.Key}' must be alphanumeric and start with a letter.");
            ctx.RequireText(s, $"{p}.label", f.Label, c.Tenant.DefaultLanguage, "Field label");
            if (!FieldDef.Types.Contains(f.Type)) { ctx.Error(s, $"{p}.type", "field.type", $"Field type '{f.Type}' is not supported."); continue; }
            if (f.Group is { } group && (groups is null || !groups.Contains(group)))
                ctx.Error(s, $"{p}.group", "reference.invalid", $"Field group '{group}' is not defined in fieldGroups.");
            if (f.Type == "file")
            {
                if (!allowFiles) ctx.Error(s, $"{p}.type", "field.type", "File fields are only supported on complaint forms.");
                else if (f.EvidenceType is null || c.ListItem("evidence-type", f.EvidenceType) is null)
                    ctx.Error(s, $"{p}.evidenceType", "reference.invalid", "File fields need an evidenceType from the 'evidence-type' list.");
                if (f.MaxFiles is { } maxFiles && (maxFiles <= 0 || (!f.Multiple && maxFiles > 1)))
                    ctx.Error(s, $"{p}.maxFiles", "range.invalid", "maxFiles must be positive, and 1 unless the field accepts multiple files.");
                if (!c.IsModuleEnabled("evidence")) ctx.Error(s, $"{p}.type", "module.disabled", "File fields require the evidence module.");
            }
            if (f.IsCategorical)
            {
                if (f.Options is null || string.IsNullOrWhiteSpace(f.Options.List))
                    ctx.Error(s, $"{p}.options", "field.options", "Categorical fields must take their options from a configured list (free text is not allowed).");
                else if (!KnownCatalogs.SystemLookupSources.Contains(f.Options.List) && c.List(f.Options.List) is null)
                    ctx.Error(s, $"{p}.options.list", "reference.invalid", $"List '{f.Options.List}' does not exist.");
                if (f.Options?.Role is { } role && c.Role(role) is null)
                    ctx.Error(s, $"{p}.options.role", "reference.invalid", $"Role '{role}' is not defined.");
                if (f.Options?.DependsOn is { } dep && scope.All(x => x.Key != dep) && !extraFacts(dep))
                    ctx.Error(s, $"{p}.options.dependsOn", "reference.invalid", $"Field '{dep}' does not exist.");
                if (f.Options?.UnitTypes is { } unitTypes)
                {
                    if (f.Options.List != "organization-units") ctx.Error(s, $"{p}.options.unitTypes", "value.invalid", "unitTypes only applies to the organization-units list.");
                    foreach (var ut in unitTypes.Where(ut => c.Organization.UnitTypes.All(x => x.Code != ut)))
                        ctx.Error(s, $"{p}.options.unitTypes", "reference.invalid", $"Unit type '{ut}' is not defined.");
                }
            }
            if (f.MinLength is { } min && f.MaxLength is { } max && min > max) ctx.Error(s, p, "range.invalid", "minLength cannot exceed maxLength.");
            if (f.Min is { } mn && f.Max is { } mx && mn > mx) ctx.Error(s, p, "range.invalid", "min cannot exceed max.");
            if (f.Type is "text" or "textarea" && f.MaxLength is null) ctx.Warn(s, p, "field.maxLength", "Text fields should define a maximum length.");
            if (f.Pattern is not null)
                try { _ = new Regex(f.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(200)); }
                catch (ArgumentException) { ctx.Error(s, $"{p}.pattern", "pattern.invalid", "The pattern is not a valid regular expression."); }
            if (f.Bind is not null && !FieldDef.Bindings.Contains(f.Bind)) ctx.Error(s, $"{p}.bind", "value.invalid", $"Binding '{f.Bind}' is not supported.");
            foreach (var (name, val) in new[] { ("notAfter", f.Validation?.NotAfter), ("notBefore", f.Validation?.NotBefore) })
            {
                if (val is null) continue;
                if (val == "today") continue;
                if (val.StartsWith("field:") && scope.Any(x => x.Key == val[6..])) continue;
                if (DateOnly.TryParseExact(val, "yyyy-MM-dd", out _)) continue;
                ctx.Error(s, $"{p}.validation.{name}", "value.invalid", $"'{val}' must be 'today', 'field:<key>' or a date.");
            }
            if (f.VisibleWhen is not null)
                foreach (var e in RuleEngine.Validate(f.VisibleWhen, fact => extraFacts(fact) || (fact.StartsWith(valuePrefix) && scope.Any(x => x.Key == fact[valuePrefix.Length..])), $"{p}.visibleWhen"))
                    ctx.Error(s, p, "rule.invalid", e);
        }
    }

    // ---- SLA ---------------------------------------------------------------
    private static void ValidateSla(TenantConfiguration c, Ctx ctx)
    {
        const string s = "sla-rules";
        ctx.Unique(s, "rules", c.SlaRules.Rules, r => r.Code, "SLA rule");
        foreach (var r in c.SlaRules.Rules)
        {
            var p = $"rules[{r.Code}]";
            if (r.TargetWorkingDays <= 0) ctx.Error(s, $"{p}.targetWorkingDays", "range.invalid", "The processing target must be at least one working day.");
            if (r.WarningPercent is <= 0 or >= 100) ctx.Error(s, $"{p}.warningPercent", "range.invalid", "The warning threshold must be between 1 and 99 percent.");
            if (r.EscalateToRole is not null && c.Role(r.EscalateToRole) is null) ctx.Error(s, $"{p}.escalateToRole", "reference.invalid", $"Role '{r.EscalateToRole}' is not defined.");
            if (r.Extension.Allowed && r.Extension.MaxDays <= 0) ctx.Error(s, $"{p}.extension.maxDays", "range.invalid", "Allowed extensions need a positive maximum.");
        }
        foreach (var (priority, m) in c.SlaRules.PriorityMultipliers)
        {
            if (c.ListItem("priority", priority) is null) ctx.Error(s, $"priorityMultipliers.{priority}", "reference.invalid", $"Priority '{priority}' is not defined.");
            if (m is <= 0 or > 5) ctx.Error(s, $"priorityMultipliers.{priority}", "range.invalid", "Multipliers must be greater than 0 and at most 5.");
        }
    }

    // ---- legal framework ----------------------------------------------------
    private static void ValidateLegal(TenantConfiguration c, Ctx ctx)
    {
        const string s = "legal-framework";
        ctx.Unique(s, "instruments", c.LegalFramework.Instruments, i => i.Code, "legal instrument");
        ctx.Unique(s, "checklists", c.LegalFramework.Checklists, i => i.Code, "checklist");
        foreach (var i in c.LegalFramework.Instruments)
        {
            foreach (var w in i.Workflows.Where(w => c.Workflow(w) is null))
                ctx.Error(s, $"instruments[{i.Code}].workflows", "reference.invalid", $"Workflow '{w}' is not defined.");
            if (i.EffectiveDate is not null && !DateOnly.TryParseExact(i.EffectiveDate, "yyyy-MM-dd", out _))
                ctx.Error(s, $"instruments[{i.Code}].effectiveDate", "date.invalid", "Effective date must be YYYY-MM-DD.");
        }
        foreach (var cl in c.LegalFramework.Checklists)
        {
            ctx.Unique(s, $"checklists[{cl.Code}].questions", cl.Questions, q => q.Code, "question");
            if (cl.Questions.Count == 0) ctx.Error(s, $"checklists[{cl.Code}]", "required", "A checklist needs at least one question.");
            foreach (var q in cl.Questions)
            {
                if (q.ResponseType is not ("yes-no" or "yes-no-na" or "text"))
                    ctx.Error(s, $"checklists[{cl.Code}].questions[{q.Code}].responseType", "value.invalid", $"Response type '{q.ResponseType}' is not supported.");
                if (q.CommentRequired is not ("never" or "always" or "when-no"))
                    ctx.Error(s, $"checklists[{cl.Code}].questions[{q.Code}].commentRequired", "value.invalid", $"'{q.CommentRequired}' is not supported.");
            }
        }
    }

    // ---- workflows ---------------------------------------------------------
    private void ValidateWorkflows(TenantConfiguration c, Ctx ctx)
    {
        const string s = "workflows";
        ctx.Unique(s, "statuses", c.Workflows.Statuses, x => x.Code, "status");
        foreach (var st in c.Workflows.Statuses)
        {
            ctx.RequireText(s, $"statuses[{st.Code}].label", st.Label, c.Tenant.DefaultLanguage, "Status label");
            if (!StatusDef.Tones.Contains(st.Tone)) ctx.Error(s, $"statuses[{st.Code}].tone", "value.invalid", $"Tone '{st.Tone}' is not supported.");
        }
        ctx.Unique(s, "workflows", c.Workflows.Workflows, w => w.Code, "workflow");
        var events = platform.Notifications.Events.Select(e => e.Code).ToHashSet();

        foreach (var wf in c.Workflows.Workflows)
        {
            var wp = $"workflows[{wf.Code}]";
            ctx.Unique(s, $"{wp}.stages", wf.Stages, x => x.Code, "stage");
            ctx.Unique(s, $"{wp}.transitions", wf.Transitions, x => x.Code, "transition");
            if (wf.Stage(wf.InitialStage) is null) ctx.Error(s, $"{wp}.initialStage", "reference.invalid", $"Initial stage '{wf.InitialStage}' does not exist.");
            if (!wf.Stages.Any(st => st.Final)) ctx.Error(s, $"{wp}.stages", "workflow.noFinal", "A workflow needs at least one final stage.");

            foreach (var st in wf.Stages)
            {
                var sp = $"{wp}.stages[{st.Code}]";
                ctx.RequireText(s, $"{sp}.name", st.Name, c.Tenant.DefaultLanguage, "Stage name");
                if (c.Status(st.Status) is null) ctx.Error(s, $"{sp}.status", "reference.invalid", $"Status '{st.Status}' is not defined.");
                if (st.Final) continue;
                if (st.ResponsibleRole is null) ctx.Error(s, $"{sp}.responsibleRole", "required", "Non-final stages need a responsible role.");
                else if (c.Role(st.ResponsibleRole) is null) ctx.Error(s, $"{sp}.responsibleRole", "reference.invalid", $"Role '{st.ResponsibleRole}' is not defined.");
                if (st.ResponsibleUnit is not null && !KnownCatalogs.ResponsibleUnitModes.Contains(st.ResponsibleUnit) && c.Unit(st.ResponsibleUnit) is null)
                    ctx.Error(s, $"{sp}.responsibleUnit", "reference.invalid", $"'{st.ResponsibleUnit}' must be routing, assigned, any or an existing unit code.");
                if (st.Sla is not null && c.Sla(st.Sla) is null) ctx.Error(s, $"{sp}.sla", "reference.invalid", $"SLA rule '{st.Sla}' is not defined.");
                if (st.WaitingOn is not null and not "complainant") ctx.Error(s, $"{sp}.waitingOn", "value.invalid", "waitingOn must be 'complainant'.");
                if (wf.Transitions.All(t => !t.From.Contains(st.Code)))
                    ctx.Error(s, sp, "workflow.deadEnd", $"Stage '{st.Code}' is not final but has no outgoing transition.");
            }

            foreach (var t in wf.Transitions)
            {
                var tp = $"{wp}.transitions[{t.Code}]";
                ctx.RequireCode(s, tp, t.Code, "Transition");
                ctx.RequireText(s, $"{tp}.label", t.Label, c.Tenant.DefaultLanguage, "Action label");
                if (t.From.Count == 0) ctx.Error(s, $"{tp}.from", "required", "A transition needs at least one source stage.");
                foreach (var f in t.From.Where(f => wf.Stage(f) is null)) ctx.Error(s, $"{tp}.from", "reference.invalid", $"Stage '{f}' does not exist.");
                if (t.To != TransitionDef.PreviousStage && wf.Stage(t.To) is null) ctx.Error(s, $"{tp}.to", "reference.invalid", $"Stage '{t.To}' does not exist.");
                if (t.Roles.Count == 0) ctx.Error(s, $"{tp}.roles", "required", "At least one role must be allowed to perform the action.");
                foreach (var r in t.Roles.Where(r => c.Role(r) is null)) ctx.Error(s, $"{tp}.roles", "reference.invalid", $"Role '{r}' is not defined.");
                if (t.Permission is not null && !platform.IsKnownPermission(t.Permission)) ctx.Error(s, $"{tp}.permission", "permission.unknown", $"Permission '{t.Permission}' is not in the platform catalog.");
                if (!TransitionDef.Tones.Contains(t.Tone)) ctx.Error(s, $"{tp}.tone", "value.invalid", $"Tone '{t.Tone}' is not supported.");
                foreach (var ev in t.Notify.Where(ev => !events.Contains(ev))) ctx.Error(s, $"{tp}.notify", "reference.invalid", $"Notification event '{ev}' is not supported.");
                if (t.Checklist is not null && c.Checklist(t.Checklist) is null) ctx.Error(s, $"{tp}.checklist", "reference.invalid", $"Checklist '{t.Checklist}' is not defined.");
                if (t.IssueDocument is { } docCode)
                {
                    var template = c.DocumentTemplates.Templates.FirstOrDefault(x => x.Code == docCode);
                    if (template is null) ctx.Error(s, $"{tp}.issueDocument", "reference.invalid", $"Document template '{docCode}' is not defined.");
                    else if (template.Type == "decision" && t.Decision is null)
                        ctx.Error(s, $"{tp}.issueDocument", "value.invalid", "A decision letter can only be issued by an action that records a decision.");
                    if (!c.IsModuleEnabled("documents")) ctx.Error(s, $"{tp}.issueDocument", "module.disabled", "Issuing documents requires the documents module.");
                }
                if (t.Confirm is not null) ctx.RequireText(s, $"{tp}.confirm.message", t.Confirm.Message, c.Tenant.DefaultLanguage, "Confirmation message");

                ValidateFields(c, t.Fields, s, $"{tp}.fields", ctx, f => f is "complaint.priority", null, "values.");
                bool HasField(string? key, params string[] types) => key is not null && t.Fields.Any(f => f.Key == key && (types.Length == 0 || types.Contains(f.Type)));
                if (t.Assignment is not null)
                {
                    if (!KnownCatalogs.AssignmentModes.Contains(t.Assignment.Mode)) ctx.Error(s, $"{tp}.assignment.mode", "value.invalid", $"Assignment mode '{t.Assignment.Mode}' is not supported.");
                    if (t.Assignment.Mode != "clear" && !HasField(t.Assignment.Field, "select"))
                        ctx.Error(s, $"{tp}.assignment.field", "reference.invalid", $"Assignment field '{t.Assignment.Field}' must be a select field of this action.");
                }
                if (t.Decision is not null && (!HasField(t.Decision.TypeField, "select") || !HasField(t.Decision.SummaryField, "textarea")))
                    ctx.Error(s, $"{tp}.decision", "reference.invalid", "Decision fields must reference a select (type) and a textarea (summary) of this action.");
                if (t.Appeal is not null)
                {
                    if (!HasField(t.Appeal.TypeField, "select") || !HasField(t.Appeal.GroundsField, "textarea"))
                        ctx.Error(s, $"{tp}.appeal", "reference.invalid", "Appeal fields must reference a select (type) and a textarea (grounds) of this action.");
                    if (c.AppealRules.Levels.Count == 0) ctx.Error(s, $"{tp}.appeal", "appeal.noLevels", "Appeal actions require appeal levels in appeal-rules.");
                }
                if (t.Panel is not null)
                {
                    if (!HasField(t.Panel.ChairField, "select") || !HasField(t.Panel.MembersField, "multiselect"))
                        ctx.Error(s, $"{tp}.panel", "reference.invalid", "Panel fields must reference a select (chair) and a multiselect (members) of this action.");
                    if (!c.IsModuleEnabled("review-panels")) ctx.Error(s, $"{tp}.panel", "module.disabled", "Panel actions require the review-panels module.");
                }
                foreach (var e in RuleEngine.Validate(t.Condition, IsWorkflowFact, $"{tp}.condition"))
                    ctx.Error(s, tp, "rule.invalid", e);
            }

            // reachability
            if (wf.Stage(wf.InitialStage) is not null)
            {
                var reached = new HashSet<string> { wf.InitialStage };
                var changed = true;
                while (changed)
                {
                    changed = false;
                    foreach (var t in wf.Transitions.Where(t => t.From.Any(reached.Contains)))
                        if (t.To != TransitionDef.PreviousStage && reached.Add(t.To)) changed = true;
                }
                foreach (var st in wf.Stages.Where(st => !reached.Contains(st.Code)))
                    ctx.Warn(s, $"{wp}.stages[{st.Code}]", "workflow.unreachable", $"Stage '{st.Code}' cannot be reached from the initial stage.");
            }
        }
    }

    public static bool IsWorkflowFact(string f) =>
        f.StartsWith("complaint.") || f.StartsWith("fields.") || f.StartsWith("values.") || f.StartsWith("panel.") || f.StartsWith("case.");

    // ---- appeals -----------------------------------------------------------
    private static void ValidateAppealRules(TenantConfiguration c, Ctx ctx)
    {
        const string s = "appeal-rules";
        var levels = c.AppealRules.Levels.OrderBy(l => l.Level).ToList();
        for (var i = 0; i < levels.Count; i++)
        {
            var l = levels[i];
            var p = $"levels[{l.Level}]";
            if (l.Level != i + 1) ctx.Error(s, p, "appeal.sequence", "Appeal levels must be numbered 1, 2, 3… without gaps.");
            if (c.Role(l.ReviewAuthorityRole) is null) ctx.Error(s, $"{p}.reviewAuthorityRole", "reference.invalid", $"Role '{l.ReviewAuthorityRole}' is not defined.");
            if (l.DeadlineDays <= 0) ctx.Error(s, $"{p}.deadlineDays", "range.invalid", "Appeal deadlines must be positive.");
            if (l.DeadlineBasis != "decision-date") ctx.Error(s, $"{p}.deadlineBasis", "value.invalid", "The appeal deadline is counted from the decision date ('decision-date').");
            foreach (var a in l.RequiredAttachments.Where(a => c.ListItem("evidence-type", a) is null))
                ctx.Error(s, $"{p}.requiredAttachments", "reference.invalid", $"Evidence type '{a}' is not defined.");
            foreach (var d in l.DecisionTypes.Where(d => c.ListItem("decision-type", d) is null)) ctx.Error(s, $"{p}.decisionTypes", "reference.invalid", $"Decision type '{d}' is not defined.");
            foreach (var d in l.EligiblePetitioners.Where(d => c.ListItem("petitioner-type", d) is null)) ctx.Error(s, $"{p}.eligiblePetitioners", "reference.invalid", $"Petitioner type '{d}' is not defined.");
        }
        var panels = c.AppealRules.Panels;
        if (c.IsModuleEnabled("review-panels"))
        {
            if (panels.AllowedSizes.Count == 0 || panels.AllowedSizes.Any(n => n < 1 || n % 2 == 0))
                ctx.Error(s, "panels.allowedSizes", "range.invalid", "Panel sizes must be positive odd numbers.");
            if (c.Role(panels.ChairRole) is null) ctx.Error(s, "panels.chairRole", "reference.invalid", $"Role '{panels.ChairRole}' is not defined.");
            if (c.Role(panels.MemberRole) is null) ctx.Error(s, "panels.memberRole", "reference.invalid", $"Role '{panels.MemberRole}' is not defined.");
            if (panels.Majority is not ("simple" or "two-thirds" or "unanimous")) ctx.Error(s, "panels.majority", "value.invalid", "Majority must be simple, two-thirds or unanimous.");
            if (panels.VoteOptions.Count < 2) ctx.Error(s, "panels.voteOptions", "required", "Panels need at least two vote options.");
            ctx.Unique(s, "panels.voteOptions", panels.VoteOptions, v => v.Code, "vote option");
        }
    }

    // ---- calendars ---------------------------------------------------------
    private void ValidateCalendars(TenantConfiguration c, Ctx ctx)
    {
        const string s = "calendars";
        foreach (var cal in c.Calendars.SupportedCalendars.Where(x => !platform.Platform.Calendars.Contains(x)))
            ctx.Error(s, "supportedCalendars", "calendar.unknown", $"Calendar '{cal}' is not supported.");
        foreach (var d in c.Calendars.WorkingDays.Where(d => !WeekDays.Contains(d)))
            ctx.Error(s, "workingDays", "value.invalid", $"'{d}' is not a weekday name.");
        if (c.Calendars.WorkingDays.Count == 0) ctx.Error(s, "workingDays", "required", "At least one working day is required.");
        if (!TimeOnly.TryParse(c.Calendars.WorkingHours.Start, CultureInfo.InvariantCulture, out var start) ||
            !TimeOnly.TryParse(c.Calendars.WorkingHours.End, CultureInfo.InvariantCulture, out var end) || end <= start)
            ctx.Error(s, "workingHours", "range.invalid", "Working hours must be valid HH:mm times with the end after the start.");
        foreach (var h in c.Calendars.Holidays)
            if (!DateOnly.TryParseExact(h.Date, "yyyy-MM-dd", out _)) ctx.Error(s, "holidays", "date.invalid", $"Holiday date '{h.Date}' must be YYYY-MM-DD.");
        ctx.Unique(s, "holidays", c.Calendars.Holidays, h => h.Date, "holiday date");
    }

    // ---- notifications -----------------------------------------------------
    private void ValidateNotifications(TenantConfiguration c, Ctx ctx)
    {
        const string s = "notifications";
        var catalog = platform.Notifications;
        var channels = catalog.Channels.Select(x => x.Code).ToHashSet();
        var recipients = catalog.RecipientTypes.Select(x => x.Code).ToHashSet();
        if (c.Notifications.FallbackLanguage is { } fl && !c.Tenant.SupportedLanguages.Contains(fl))
            ctx.Error(s, "fallbackLanguage", "language.notSupported", $"Fallback language '{fl}' is not a tenant language.");
        ctx.Unique(s, "events", c.Notifications.Events, e => e.Code, "event");
        foreach (var e in c.Notifications.Events)
        {
            var p = $"events[{e.Code}]";
            if (catalog.Events.All(x => x.Code != e.Code)) ctx.Error(s, p, "event.unknown", $"Notification event '{e.Code}' is not supported.");
            foreach (var ch in e.Channels.Where(ch => !channels.Contains(ch))) ctx.Error(s, $"{p}.channels", "channel.unknown", $"Channel '{ch}' is not supported.");
            foreach (var r in e.Recipients.Where(r => !recipients.Contains(r))) ctx.Error(s, $"{p}.recipients", "recipient.unknown", $"Recipient type '{r}' is not supported.");
        }
        foreach (var e in c.Notifications.Events.Where(e => e.Enabled))
            foreach (var ch in e.Channels.Where(channels.Contains))
                foreach (var r in e.Recipients.Where(r => recipients.Contains(r) && Reachable(ch, r)))
                    if (!c.Notifications.Templates.Any(t => t.Event == e.Code && t.Channel == ch && t.Recipients.Contains(r)))
                        ctx.Warn(s, $"events[{e.Code}]", "template.missing", $"No {ch} template is defined for recipient '{r}', so they will not receive this notification by {ch}.");
        ctx.Unique(s, "templates", c.Notifications.Templates, t => t.Code, "template");
        foreach (var t in c.Notifications.Templates)
            foreach (var issue in ValidateTemplate(t.Event, t.Channel, t.Language, t.Subject, t.Body, t.Recipients, c))
                ctx.Error(s, $"templates[{t.Code}]", issue.Code, issue.Message);
    }

    /// <summary>Recipient types that can be reached on a channel (external addresses have no in-app inbox or phone).</summary>
    private static bool Reachable(string channel, string recipient) => (channel, recipient) switch
    {
        ("in-app", "complainant" or "designated-email" or "additional-recipient") => false,
        ("sms", "designated-email" or "additional-recipient") => false,
        _ => true
    };

    private static void ValidateIntegrations(TenantConfiguration c, Ctx ctx)
    {
        const string s = "integrations";
        if (IntegrationCatalog.Find(IntegrationCatalog.Sms, c.Integrations.Sms.Provider) is null)
            ctx.Error(s, "sms.provider", "value.invalid", $"SMS provider '{c.Integrations.Sms.Provider}' is not supported. Use one of: {string.Join(", ", IntegrationCatalog.ProviderCodes(IntegrationCatalog.Sms))}.");
        if (IntegrationCatalog.Find(IntegrationCatalog.Email, c.Integrations.Email.Provider) is null)
            ctx.Error(s, "email.provider", "value.invalid", $"Email provider '{c.Integrations.Email.Provider}' is not supported. Use one of: {string.Join(", ", IntegrationCatalog.ProviderCodes(IntegrationCatalog.Email))}.");
        if (c.Integrations.Email.FromAddress is { Length: > 0 } from && !Regex.IsMatch(from, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            ctx.Error(s, "email.fromAddress", "value.invalid", $"'{from}' is not a valid email address.");
    }

    /// <summary>Shared template validation used by configuration validation and the template editor.</summary>
    public IEnumerable<(string Code, string Message, string? Placeholder)> ValidateTemplate(
        string eventCode, string channel, string language, string? subject, string body, IEnumerable<string> recipients, TenantConfiguration c)
    {
        var catalog = platform.Notifications;
        var ev = catalog.Events.FirstOrDefault(e => e.Code == eventCode);
        var ch = catalog.Channels.FirstOrDefault(x => x.Code == channel);
        if (ev is null) { yield return ("event.unknown", $"Notification event '{eventCode}' is not supported.", null); yield break; }
        if (ch is null) { yield return ("channel.unknown", $"Channel '{channel}' is not supported.", null); yield break; }
        if (!c.Tenant.SupportedLanguages.Contains(language)) yield return ("language.notSupported", $"Language '{language}' is not enabled for this institution.", null);
        if (string.IsNullOrWhiteSpace(body)) yield return ("body.required", "The message text is required.", null);
        if (ch.RequiresSubject && string.IsNullOrWhiteSpace(subject)) yield return ("subject.required", "A subject is required for this channel.", null);
        var known = catalog.RecipientTypes.Select(r => r.Code).ToHashSet();
        var recipientList = recipients.ToList();
        if (recipientList.Count == 0) yield return ("recipients.required", "Select at least one recipient.", null);
        foreach (var r in recipientList.Where(r => !known.Contains(r))) yield return ("recipient.unknown", $"Recipient type '{r}' is not supported.", null);

        var allowed = platform.PlaceholdersFor(eventCode, null);
        var text = $"{subject} {body}";
        var used = Placeholder.Matches(text).Select(m => m.Groups[1].Value).Distinct().ToList();
        foreach (var key in used)
        {
            var def = allowed.FirstOrDefault(p => p.Key == key);
            if (def is null) yield return ("placeholder.unknown", $"{{{key}}} is not available for this event.", key);
            else if (!platform.AllowedOnChannel(def, channel)) yield return ("placeholder.sensitive", $"{{{key}}} contains restricted information and cannot be sent by {ch.Name}.", key);
        }
        foreach (var mandatory in ev.MandatoryPlaceholders.Where(m => !used.Contains(m)))
            if (allowed.Any(p => p.Key == mandatory && platform.AllowedOnChannel(p, channel)))
                yield return ("placeholder.mandatory", $"{{{mandatory}}} must be included in this message.", mandatory);
        var unbalanced = text.Count(x => x == '{') != text.Count(x => x == '}');
        if (unbalanced) yield return ("placeholder.syntax", "A placeholder is not closed correctly. Use the placeholder list to insert fields.", null);
    }

    // ---- documents ---------------------------------------------------------
    private void ValidateDocuments(TenantConfiguration c, Ctx ctx)
    {
        const string s = "document-templates";
        var keys = platform.Notifications.AllPlaceholders.Select(p => p.Key).ToHashSet();
        ctx.Unique(s, "templates", c.DocumentTemplates.Templates, t => t.Code, "document template");
        foreach (var t in c.DocumentTemplates.Templates)
        {
            var texts = t.Sections.SelectMany(x => x.Body.Values.Concat(x.Heading.Values)).Concat(t.Footer?.Values.AsEnumerable() ?? []);
            foreach (var key in texts.SelectMany(x => Placeholder.Matches(x).Select(m => m.Groups[1].Value)).Distinct().Where(k => !keys.Contains(k)))
                ctx.Error(s, $"templates[{t.Code}]", "placeholder.unknown", $"{{{key}}} is not a supported placeholder.");
        }
    }

    // ---- reporting ---------------------------------------------------------
    private static void ValidateReporting(TenantConfiguration c, Ctx ctx)
    {
        const string s = "reporting";
        ctx.Unique(s, "widgets", c.Reporting.Widgets, w => w.Code, "widget");
        ctx.Unique(s, "reports", c.Reporting.Reports, w => w.Code, "report");
        foreach (var w in c.Reporting.Widgets)
        {
            if (!KnownCatalogs.WidgetTypes.Contains(w.Type)) ctx.Error(s, $"widgets[{w.Code}].type", "value.invalid", $"Widget type '{w.Type}' is not supported.");
            if (!KnownCatalogs.IsKnownMetric(w.Metric)) ctx.Error(s, $"widgets[{w.Code}].metric", "metric.unknown", $"Metric '{w.Metric}' is not supported.");
            else if (w.Metric.StartsWith(KnownCatalogs.StatusMetricPrefix) && c.Status(w.Metric[KnownCatalogs.StatusMetricPrefix.Length..]) is null)
                ctx.Error(s, $"widgets[{w.Code}].metric", "reference.invalid", $"Status in metric '{w.Metric}' is not defined.");
        }
        foreach (var d in c.Reporting.Dashboards)
        {
            foreach (var r in d.Roles.Where(r => c.Role(r) is null)) ctx.Error(s, "dashboards", "reference.invalid", $"Role '{r}' is not defined.");
            foreach (var w in d.Widgets.Where(w => c.Reporting.Widgets.All(x => x.Code != w))) ctx.Error(s, "dashboards", "reference.invalid", $"Widget '{w}' is not defined.");
        }
        foreach (var r in c.Reporting.Reports.Where(r => !KnownCatalogs.IsKnownMetric(r.Metric)))
            ctx.Error(s, $"reports[{r.Code}].metric", "metric.unknown", $"Metric '{r.Metric}' is not supported.");
    }

    // ---- UI ------------------------------------------------------------------
    private static void ValidateUi(TenantConfiguration c, Ctx ctx)
    {
        const string s = "ui-configuration";
        foreach (var n in c.Ui.Navigation.Where(n => !KnownCatalogs.NavigationKeys.Contains(n.Key)))
            ctx.Error(s, "navigation", "navigation.unknown", $"Navigation item '{n.Key}' is not supported.");
        var l = c.Ui.Listing;
        if (l.PageSizeOptions.Count == 0 || l.PageSizeOptions.Any(x => x <= 0)) ctx.Error(s, "listing.pageSizeOptions", "range.invalid", "Page size options must be positive.");
        if (!l.PageSizeOptions.Contains(l.DefaultPageSize)) ctx.Error(s, "listing.defaultPageSize", "range.invalid", "The default page size must be one of the options.");
        if (l.PageSizeOptions.Any(x => x > l.MaxPageSize)) ctx.Error(s, "listing.maxPageSize", "range.invalid", "Page size options cannot exceed the maximum page size.");
        if (l.MaxExportRows <= 0) ctx.Error(s, "listing.maxExportRows", "range.invalid", "The export limit must be positive.");
    }
}
