namespace Gcmp.Configuration.Model;

// ---- tenant.json ---------------------------------------------------------
public sealed class TenantSection
{
    public string TenantId { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public LocalizedText ShortName { get; set; } = new();
    public string Status { get; set; } = "Active";
    public string DefaultLanguage { get; set; } = "en";
    public List<string> SupportedLanguages { get; set; } = [];
    public string Timezone { get; set; } = "UTC";
    public string Calendar { get; set; } = "gregory";
    public string? DateFormat { get; set; }
    public string DefaultLandingPage { get; set; } = "/dashboard";
    public string DeploymentMode { get; set; } = "SharedDatabase";
    public string? ConnectionStringName { get; set; }
    public List<string> Hosts { get; set; } = [];
    public NumberFormatDef ReferenceNumber { get; set; } = new();
    public NumberFormatDef? DecisionNumber { get; set; }
    /// <summary>Optional, stricter upload limits for this tenant. They can only tighten the platform limits.</summary>
    public TenantUploadPolicyDef? Uploads { get; set; }
}

public sealed class TenantUploadPolicyDef
{
    public int? MaxFileSizeMb { get; set; }
    public int? MaxFiles { get; set; }
    /// <summary>A subset of the platform's allowed extensions (e.g. ".pdf"); null keeps the platform list.</summary>
    public List<string>? AllowedExtensions { get; set; }
}

public sealed class NumberFormatDef
{
    public string Format { get; set; } = "{TENANT_PREFIX}-{YEAR}-{SEQUENCE:5}";
    public string TenantPrefix { get; set; } = "";
    public string YearCalendar { get; set; } = "gregory";
    /// <summary>year | all</summary>
    public string SequenceScope { get; set; } = "year";
}

// ---- branding.json -------------------------------------------------------
public sealed class BrandingSection
{
    public string? Logo { get; set; }
    public string? Favicon { get; set; }
    public BrandColors Colors { get; set; } = new();
    public string? FontFamily { get; set; }
    public BrandHeader Header { get; set; } = new();
    public BrandFooter Footer { get; set; } = new();
    public BrandLogin Login { get; set; } = new();
    public BrandContact Contact { get; set; } = new();
}

public sealed class BrandColors
{
    public string Primary { get; set; } = "#1F4E79";
    public string Secondary { get; set; } = "#2E7D32";
    public string Accent { get; set; } = "#B26A00";
}

public sealed class BrandHeader { public LocalizedText Title { get; set; } = new(); public LocalizedText? Subtitle { get; set; } }
public sealed class BrandFooter { public LocalizedText? Text { get; set; } }
public sealed class BrandLogin { public LocalizedText? Title { get; set; } public LocalizedText? Message { get; set; } }

public sealed class BrandContact
{
    public LocalizedText? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
}

// ---- localization.json ---------------------------------------------------
public sealed class LocalizationSection
{
    public string? DefaultLanguage { get; set; }
    public Dictionary<string, List<string>> Fallback { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, LocalizedText> Terminology { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, LocaleFormat> Formats { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class LocaleFormat { public string Locale { get; set; } = ""; }

// ---- organization.json ---------------------------------------------------
public sealed class OrganizationSection
{
    public List<UnitTypeDef> UnitTypes { get; set; } = [];
    public List<OrganizationUnitDef> Units { get; set; } = [];
}

public sealed class UnitTypeDef { public string Code { get; set; } = ""; public LocalizedText Label { get; set; } = new(); }

public sealed class OrganizationUnitDef
{
    public string Code { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public string Type { get; set; } = "";
    public string? Parent { get; set; }
    public LocalizedText? Responsibilities { get; set; }
    public bool AssignmentEligible { get; set; }
    public string? HeadRole { get; set; }
    public bool Active { get; set; } = true;
}

// ---- modules.json --------------------------------------------------------
public sealed class ModulesSection
{
    public List<string> Enabled { get; set; } = [];
    public Dictionary<string, bool> Features { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

// ---- reference-data.json -------------------------------------------------
public sealed class ReferenceDataSection
{
    public List<ReferenceListDef> Lists { get; set; } = [];
}

public sealed class ReferenceListDef
{
    public string Code { get; set; } = "";
    public LocalizedText Label { get; set; } = new();
    public string? ParentList { get; set; }
    public bool Public { get; set; }
    public List<ReferenceItemDef> Items { get; set; } = [];
}

public sealed class ReferenceItemDef
{
    public string Code { get; set; } = "";
    public LocalizedText Label { get; set; } = new();
    public string? Parent { get; set; }
    public int Rank { get; set; }
    public string? Tone { get; set; }
    public bool Active { get; set; } = true;
    public bool RequiresExplanation { get; set; }
}

// ---- complaint-categories.json -------------------------------------------
public sealed class ComplaintCategoriesSection
{
    public LengthRule Description { get; set; } = new() { MinLength = 20, MaxLength = 5000 };
    public LengthRule Subject { get; set; } = new() { MinLength = 5, MaxLength = 200 };
    public List<ComplaintTypeDef> ComplaintTypes { get; set; } = [];
    public List<FieldDef> CommonFields { get; set; } = [];
    public List<CategoryDef> Categories { get; set; } = [];
    public List<PriorityRuleDef> PriorityRules { get; set; } = [];
    public DuplicateDetectionDef DuplicateDetection { get; set; } = new();
    /// <summary>Headings that group complaint-form fields, and the wizard step each group appears on.</summary>
    public List<FieldGroupDef> FieldGroups { get; set; } = [];
}

public sealed class LengthRule { public int MinLength { get; set; } public int MaxLength { get; set; } }

public sealed class FieldGroupDef
{
    public string Code { get; set; } = "";
    public LocalizedText Label { get; set; } = new();
    /// <summary>about | details | attachments</summary>
    public string Step { get; set; } = "details";

    public static readonly string[] Steps = ["about", "details", "attachments"];
}

/// <summary>A service the public can apply for (complaint type): its form rules, instructions and escalation path.</summary>
public sealed class ComplaintTypeDef
{
    public string Code { get; set; } = "";
    public LocalizedText Label { get; set; } = new();
    public LocalizedText? Description { get; set; }
    public string Workflow { get; set; } = "";
    public bool Active { get; set; } = true;
    /// <summary>Position in a tiered grievance ladder (1 = first tier); informational.</summary>
    public int? Tier { get; set; }
    /// <summary>Instructions and eligibility rules shown before the form (one paragraph or bullet per line; lines starting with "- " are bullets).</summary>
    public LocalizedText? Instructions { get; set; }
    /// <summary>The applicant must confirm having read the instructions.</summary>
    public bool AcknowledgeInstructions { get; set; }
    /// <summary>required | optional | hidden</summary>
    public string SubjectMode { get; set; } = "required";
    /// <summary>required | optional | hidden</summary>
    public string DescriptionMode { get; set; } = "required";
    /// <summary>When the subject is hidden: the select field whose label is used to compose it.</summary>
    public string? SummaryField { get; set; }
    /// <summary>phone-or-email | phone | email | phone-and-email</summary>
    public string ContactRule { get; set; } = "phone-or-email";
    /// <summary>Identity modes offered (public, confidential, anonymous); null offers all that the tenant features allow.</summary>
    public List<string>? IdentityModes { get; set; }
    /// <summary>Field whose value (an organisational unit) becomes the routing unit instead of the category's.</summary>
    public string? RoutingField { get; set; }
    /// <summary>Offer the general "other documents" uploader in addition to the configured file fields.</summary>
    public bool AdditionalEvidence { get; set; } = true;
    /// <summary>Overrides the label of the applicant's name (e.g. "full name with grandfather's name").</summary>
    public LocalizedText? NameLabel { get; set; }
    /// <summary>Document template issued automatically at submission (registration receipt).</summary>
    public string? ReceiptTemplate { get; set; }
    /// <summary>How a decided case of an earlier service is escalated into this service.</summary>
    public EscalationDef? Escalation { get; set; }

    public static readonly string[] TextModes = ["required", "optional", "hidden"];
    public static readonly string[] ContactRules = ["phone-or-email", "phone", "email", "phone-and-email"];
    public static readonly string[] IdentityModeCodes = ["public", "confidential", "anonymous"];
}

public sealed class EscalationDef
{
    /// <summary>Complaint types whose decided cases may be escalated into this one.</summary>
    public List<string> From { get; set; } = [];
    /// <summary>Days after the earlier decision within which escalation is possible; null means no limit.</summary>
    public int? DeadlineDays { get; set; }
    /// <summary>The earlier case must have a decision.</summary>
    public bool RequireDecision { get; set; } = true;
    /// <summary>File field satisfied by the earlier case's issued decision letter (attached automatically).</summary>
    public string? ParentDecisionField { get; set; }
    /// <summary>Target field key → source: fields.&lt;key&gt;, files.&lt;key&gt;, decision.date, decision.number, case.referenceNumber.</summary>
    public Dictionary<string, string> Prefill { get; set; } = new(StringComparer.Ordinal);
}

public sealed class CategoryDef
{
    public string Code { get; set; } = "";
    public string ComplaintType { get; set; } = "";
    public LocalizedText Label { get; set; } = new();
    public LocalizedText? Description { get; set; }
    public string ReferenceCode { get; set; } = "";
    public string DefaultPriority { get; set; } = "normal";
    public string RoutingUnit { get; set; } = "";
    public bool Active { get; set; } = true;
    public List<SubcategoryDef> Subcategories { get; set; } = [];
    public List<FieldDef> Fields { get; set; } = [];
    public List<string> RequiredAttachments { get; set; } = [];
}

public sealed class SubcategoryDef
{
    public string Code { get; set; } = "";
    public LocalizedText Label { get; set; } = new();
    public bool Active { get; set; } = true;
    public bool RequiresExplanation { get; set; }
}

public sealed class PriorityRuleDef
{
    public string Code { get; set; } = "";
    public RuleCondition When { get; set; } = new();
    public string Priority { get; set; } = "";
    public LocalizedText? Reason { get; set; }
}

public sealed class DuplicateDetectionDef
{
    public bool Enabled { get; set; }
    public int WindowDays { get; set; } = 30;
    public List<string> MatchOn { get; set; } = [];
}

// ---- workflows.json ------------------------------------------------------
public sealed class WorkflowsSection
{
    public List<StatusDef> Statuses { get; set; } = [];
    public List<WorkflowDef> Workflows { get; set; } = [];
}

public sealed class StatusDef
{
    public string Code { get; set; } = "";
    public LocalizedText Label { get; set; } = new();
    public string Tone { get; set; } = "neutral";
    public string? Icon { get; set; }

    public static readonly string[] Tones = ["neutral", "info", "success", "warning", "danger", "accent"];
}

public sealed class WorkflowDef
{
    public string Code { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public string InitialStage { get; set; } = "";
    public List<StageDef> Stages { get; set; } = [];
    public List<TransitionDef> Transitions { get; set; } = [];

    public StageDef? Stage(string code) => Stages.FirstOrDefault(s => s.Code == code);
    public TransitionDef? Transition(string code) => Transitions.FirstOrDefault(t => t.Code == code);
}

public sealed class StageDef
{
    public string Code { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public string Status { get; set; } = "";
    public string? ResponsibleRole { get; set; }
    /// <summary>routing | assigned | any | &lt;unit code&gt;</summary>
    public string? ResponsibleUnit { get; set; }
    public string? Sla { get; set; }
    public LocalizedText? TaskLabel { get; set; }
    public string? WaitingOn { get; set; }
    public bool Final { get; set; }
    public bool CreateTask { get; set; } = true;
}

public sealed class TransitionDef
{
    public const string PreviousStage = "$previous";

    public string Code { get; set; } = "";
    public List<string> From { get; set; } = [];
    public string To { get; set; } = "";
    public LocalizedText Label { get; set; } = new();
    public LocalizedText? Outcome { get; set; }
    public List<string> Roles { get; set; } = [];
    public string? Permission { get; set; }
    public string Tone { get; set; } = "primary";
    public ConfirmDef? Confirm { get; set; }
    public List<FieldDef> Fields { get; set; } = [];
    /// <summary>Notification events raised when the transition completes: one event code or a list of codes.</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(StringOrListConverter))]
    public List<string> Notify { get; set; } = [];
    public AssignmentDef? Assignment { get; set; }
    public RuleCondition? Condition { get; set; }
    public string? Checklist { get; set; }
    public DecisionEffectDef? Decision { get; set; }
    public AppealEffectDef? Appeal { get; set; }
    public PanelEffectDef? Panel { get; set; }
    public bool ComplainantResponse { get; set; }
    /// <summary>Document template issued automatically when the transition completes (e.g. the decision letter).</summary>
    public string? IssueDocument { get; set; }

    public static readonly string[] Tones = ["primary", "secondary", "danger", "success"];
}

public sealed class ConfirmDef { public LocalizedText Message { get; set; } = new(); }

public sealed class AssignmentDef
{
    /// <summary>user | unit | clear</summary>
    public string Mode { get; set; } = "user";
    public string Field { get; set; } = "";
}

public sealed class DecisionEffectDef { public string TypeField { get; set; } = ""; public string SummaryField { get; set; } = ""; }
public sealed class AppealEffectDef { public string TypeField { get; set; } = ""; public string? PetitionerField { get; set; } public string GroundsField { get; set; } = ""; }
public sealed class PanelEffectDef { public string ChairField { get; set; } = ""; public string MembersField { get; set; } = ""; }

// ---- legal-framework.json ------------------------------------------------
public sealed class LegalFrameworkSection
{
    public string? Country { get; set; }
    public LocalizedText? Jurisdiction { get; set; }
    public List<LegalInstrumentDef> Instruments { get; set; } = [];
    public List<ChecklistDef> Checklists { get; set; } = [];
}

public sealed class LegalInstrumentDef
{
    public string Code { get; set; } = "";
    public string Type { get; set; } = "";
    public LocalizedText Title { get; set; } = new();
    public string? Reference { get; set; }
    public string? EffectiveDate { get; set; }
    public string? VerificationStatus { get; set; }
    public List<string> Workflows { get; set; } = [];
}

public sealed class ChecklistDef
{
    public string Code { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public List<ChecklistQuestionDef> Questions { get; set; } = [];
}

public sealed class ChecklistQuestionDef
{
    public string Code { get; set; } = "";
    public LocalizedText Text { get; set; } = new();
    /// <summary>yes-no | yes-no-na | text</summary>
    public string ResponseType { get; set; } = "yes-no";
    public bool Required { get; set; } = true;
    /// <summary>never | always | when-no</summary>
    public string CommentRequired { get; set; } = "never";
}

// ---- appeal-rules.json ---------------------------------------------------
public sealed class AppealRulesSection
{
    public List<AppealLevelDef> Levels { get; set; } = [];
    public ExceptionalReviewDef ExceptionalReview { get; set; } = new();
    public PanelRulesDef Panels { get; set; } = new();
}

public sealed class AppealLevelDef
{
    public int Level { get; set; }
    public LocalizedText Name { get; set; } = new();
    public string ReviewAuthorityRole { get; set; } = "";
    public int DeadlineDays { get; set; }
    public string DeadlineBasis { get; set; } = "decision-date";
    public List<string> EligiblePetitioners { get; set; } = [];
    public List<string> DecisionTypes { get; set; } = [];
    public bool Final { get; set; }
    public List<string> RequiredAttachments { get; set; } = [];
}

public sealed class ExceptionalReviewDef
{
    public bool Enabled { get; set; }
    public string? Permission { get; set; }
    public LocalizedText? Description { get; set; }
}

public sealed class PanelRulesDef
{
    public List<int> AllowedSizes { get; set; } = [3];
    public int DefaultSize { get; set; } = 3;
    /// <summary>simple | two-thirds | unanimous</summary>
    public string Majority { get; set; } = "simple";
    public string ChairRole { get; set; } = "";
    public string MemberRole { get; set; } = "";
    public bool RequireConflictOfInterestDeclaration { get; set; } = true;
    public bool AllowDissentingOpinions { get; set; } = true;
    /// <summary>chair | none</summary>
    public string TieBreaker { get; set; } = "chair";
    public List<VoteOptionDef> VoteOptions { get; set; } = [];
}

public sealed class VoteOptionDef { public string Code { get; set; } = ""; public LocalizedText Label { get; set; } = new(); }

// ---- roles.json / permissions.json ---------------------------------------
public sealed class RolesSection { public List<RoleDef> Roles { get; set; } = []; }

public sealed class RoleDef
{
    public string Code { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public LocalizedText? Description { get; set; }
    /// <summary>tenant | unit | assigned | own</summary>
    public string Scope { get; set; } = "assigned";

    public static readonly string[] Scopes = ["tenant", "unit", "assigned", "own"];
}

public sealed class PermissionsSection
{
    public Dictionary<string, List<string>> Assignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

// ---- sla-rules.json ------------------------------------------------------
public sealed class SlaRulesSection
{
    public List<SlaRuleDef> Rules { get; set; } = [];
    public Dictionary<string, double> PriorityMultipliers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int ProgressUpdateIntervalDays { get; set; } = 15;
}

public sealed class SlaRuleDef
{
    public string Code { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public int TargetWorkingDays { get; set; }
    public int WarningPercent { get; set; } = 75;
    public string? EscalateToRole { get; set; }
    public SlaExtensionDef Extension { get; set; } = new();
}

public sealed class SlaExtensionDef { public bool Allowed { get; set; } public int MaxDays { get; set; } }

// ---- calendars.json ------------------------------------------------------
public sealed class CalendarsSection
{
    public string DefaultCalendar { get; set; } = "gregory";
    public List<string> SupportedCalendars { get; set; } = [];
    public List<string> WorkingDays { get; set; } = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"];
    public WorkingHoursDef WorkingHours { get; set; } = new();
    public string? HolidayNote { get; set; }
    public List<HolidayDef> Holidays { get; set; } = [];
    public List<string> HolidayExceptions { get; set; } = [];
}

public sealed class WorkingHoursDef { public string Start { get; set; } = "08:30"; public string End { get; set; } = "17:30"; }
public sealed class HolidayDef { public string Date { get; set; } = ""; public LocalizedText Name { get; set; } = new(); }

// ---- notifications.json --------------------------------------------------
public sealed class NotificationsSection
{
    public string? FallbackLanguage { get; set; }
    public DeliveryPolicyDef Delivery { get; set; } = new();
    public string? DesignatedEmail { get; set; }
    public List<string> AdditionalRecipients { get; set; } = [];
    public List<NotificationEventConfig> Events { get; set; } = [];
    public List<NotificationTemplateSeed> Templates { get; set; } = [];
}

public sealed class DeliveryPolicyDef
{
    public int MaxRetries { get; set; } = 3;
    public int RetryDelaySeconds { get; set; } = 60;
    public int SmsMaxSegments { get; set; } = 4;
}

public sealed class NotificationEventConfig
{
    public string Code { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public List<string> Channels { get; set; } = [];
    public List<string> Recipients { get; set; } = [];
}

public sealed class NotificationTemplateSeed
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Event { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Language { get; set; } = "";
    public List<string> Recipients { get; set; } = [];
    public string? Subject { get; set; }
    public string Body { get; set; } = "";
}

// ---- document-templates.json ---------------------------------------------
public sealed class DocumentTemplatesSection { public List<DocumentTemplateDef> Templates { get; set; } = []; }

public sealed class DocumentTemplateDef
{
    public string Code { get; set; } = "";
    public string Type { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public LocalizedText Title { get; set; } = new();
    public bool ShowLogo { get; set; } = true;
    public List<DocumentSectionDef> Sections { get; set; } = [];
    public DocumentSignatureDef? Signature { get; set; }
    public LocalizedText? Footer { get; set; }
    public bool PageNumbers { get; set; } = true;
    public bool QrVerification { get; set; }
}

public sealed class DocumentSectionDef { public LocalizedText Heading { get; set; } = new(); public LocalizedText Body { get; set; } = new(); }
public sealed class DocumentSignatureDef { public LocalizedText Label { get; set; } = new(); public bool Required { get; set; } }

// ---- integrations.json ---------------------------------------------------
public sealed class IntegrationsSection
{
    public ProviderDef Sms { get; set; } = new();
    public EmailProviderDef Email { get; set; } = new();
    public ProviderDef Identity { get; set; } = new() { Provider = "local" };
    public ProviderDef FileStorage { get; set; } = new() { Provider = "local" };
    public ProviderDef Translation { get; set; } = new() { Provider = "none" };
}

public class ProviderDef
{
    public string Provider { get; set; } = "log";
    public string? SenderId { get; set; }
    /// <summary>Name of the secret in secure storage (never the secret itself).</summary>
    public string? SecretRef { get; set; }
}

public sealed class EmailProviderDef : ProviderDef
{
    public string? FromAddress { get; set; }
    public string? FromName { get; set; }
}

// ---- data-retention.json -------------------------------------------------
public sealed class DataRetentionSection
{
    public int ComplaintRetentionYears { get; set; } = 10;
    public int EvidenceRetentionYears { get; set; } = 10;
    public int AuditRetentionYears { get; set; } = 10;
    public int ArchiveAfterClosureMonths { get; set; } = 24;
    public bool LegalHoldEnabled { get; set; }
    public bool DisposalRequiresApproval { get; set; } = true;
}

// ---- reporting.json ------------------------------------------------------
public sealed class ReportingSection
{
    public List<WidgetDef> Widgets { get; set; } = [];
    public List<DashboardDef> Dashboards { get; set; } = [];
    public List<ReportDef> Reports { get; set; } = [];
}

public sealed class WidgetDef
{
    public string Code { get; set; } = "";
    /// <summary>stat | bar | list</summary>
    public string Type { get; set; } = "stat";
    public string Metric { get; set; } = "";
    public LocalizedText Title { get; set; } = new();
    public string? Link { get; set; }
    public string? Tone { get; set; }
}

public sealed class DashboardDef { public List<string> Roles { get; set; } = []; public List<string> Widgets { get; set; } = []; }

public sealed class ReportDef
{
    public string Code { get; set; } = "";
    public string Metric { get; set; } = "";
    public LocalizedText Title { get; set; } = new();
    public LocalizedText? Description { get; set; }
    public bool Exportable { get; set; } = true;
    public string Permission { get; set; } = "reports.view";
}

// ---- ui-configuration.json -----------------------------------------------
public sealed class UiConfigurationSection
{
    public List<NavConfigDef> Navigation { get; set; } = [];
    public Dictionary<string, LocalizedText> Labels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public ListingDef Listing { get; set; } = new();
    public PublicPortalDef PublicPortal { get; set; } = new();
}

public sealed class NavConfigDef { public string Key { get; set; } = ""; public int Order { get; set; } public bool Visible { get; set; } = true; }

public sealed class ListingDef
{
    public List<int> PageSizeOptions { get; set; } = [10, 25, 50, 100];
    public int DefaultPageSize { get; set; } = 25;
    public int MaxPageSize { get; set; } = 100;
    public int MaxExportRows { get; set; } = 50000;
}

public sealed class PublicPortalDef { public LocalizedText? IntroText { get; set; } }

/// <summary>Reads a JSON string or array of strings into a list, so single values stay valid configuration.</summary>
public sealed class StringOrListConverter : System.Text.Json.Serialization.JsonConverter<List<string>>
{
    public override List<string> Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case System.Text.Json.JsonTokenType.Null: return [];
            case System.Text.Json.JsonTokenType.String: return reader.GetString() is { Length: > 0 } single ? [single] : [];
            case System.Text.Json.JsonTokenType.StartArray:
                var list = new List<string>();
                while (reader.Read() && reader.TokenType != System.Text.Json.JsonTokenType.EndArray)
                    if (reader.TokenType == System.Text.Json.JsonTokenType.String && reader.GetString() is { Length: > 0 } item) list.Add(item);
                    else throw new System.Text.Json.JsonException("Expected a string.");
                return list;
            default: throw new System.Text.Json.JsonException("Expected a string or an array of strings.");
        }
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, List<string> value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value) writer.WriteStringValue(item);
        writer.WriteEndArray();
    }
}
