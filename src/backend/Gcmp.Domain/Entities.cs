using Gcmp.SharedKernel;

namespace Gcmp.Domain;

/// <summary>Base for all tenant-owned records. TenantId is stamped and enforced by the persistence layer.</summary>
public abstract class TenantEntity : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TenantId { get; set; } = "";
}

// =====================================================================
// Platform catalog (platform database)
// =====================================================================

public enum TenantStatus { Onboarding, Active, Suspended }
public enum DeploymentMode { SharedDatabase, DedicatedDatabase }
public enum ConfigurationStatus { Draft, Validated, PendingApproval, Approved, Active, Archived }

public sealed class Tenant
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public TenantStatus Status { get; set; } = TenantStatus.Onboarding;
    public DeploymentMode DeploymentMode { get; set; } = DeploymentMode.SharedDatabase;
    public string? ConnectionStringName { get; set; }
    public Guid? ActiveConfigurationVersionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
}

public sealed class ConfigurationVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TenantId { get; set; } = "";
    public int VersionNumber { get; set; }
    public ConfigurationStatus Status { get; set; } = ConfigurationStatus.Draft;
    public string ContentJson { get; set; } = "";
    public string Checksum { get; set; } = "";
    public string? ChangeDescription { get; set; }
    public Guid? BasedOnVersionId { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateOnly? EffectiveDate { get; set; }
    public bool? IsValid { get; set; }
    public string? ValidationJson { get; set; }
}

public sealed class PlatformUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserName { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
}

public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = "";
    public Guid UserId { get; set; }
    /// <summary>Null for platform administrators.</summary>
    public string? TenantId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    /// <summary>rotated | logout</summary>
    public string? RevokedReason { get; set; }
}

public sealed class PlatformAuditRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; set; }
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
    public string? TenantId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
}

/// <summary>
/// A delivery integration (email server or SMS gateway) managed by platform administrators. Scope
/// <see cref="PlatformScope"/> is the default for every tenant; any other scope is a tenant id and overrides the default
/// for that tenant. Secret values are stored encrypted in <see cref="ProtectedSecrets"/> and never returned by the API.
/// </summary>
public sealed class IntegrationSetting
{
    public const string PlatformScope = "*";

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Scope { get; set; } = PlatformScope;
    /// <summary>email | sms</summary>
    public string Channel { get; set; } = "";
    public string Provider { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    /// <summary>Non-secret settings as a JSON object of strings.</summary>
    public string SettingsJson { get; set; } = "{}";
    /// <summary>Secret settings as a JSON object, encrypted with ASP.NET Core Data Protection.</summary>
    public string? ProtectedSecrets { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset? LastTestedAt { get; set; }
    public bool? LastTestSucceeded { get; set; }
    public string? LastTestMessage { get; set; }
}

// =====================================================================
// Tenant data (shared or dedicated tenant database)
// =====================================================================

public sealed class User : TenantEntity
{
    public string UserName { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = "";
    public string? PreferredLanguage { get; set; }
    public int? PreferredPageSize { get; set; }
    public string? UnitCode { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public List<UserRole> Roles { get; set; } = [];
}

public sealed class UserRole : TenantEntity
{
    public Guid UserId { get; set; }
    public string RoleCode { get; set; } = "";
}

/// <summary>
/// A permission from the platform catalog, seeded into every tenant database at start-up so that role
/// permissions can reference it. Shared by all tenants of a database; never edited by tenants.
/// </summary>
public sealed class Permission
{
    public string Code { get; set; } = "";
    public string Module { get; set; } = "";
    /// <summary>tenant | platform. Only tenant permissions can be granted to tenant roles.</summary>
    public string Scope { get; set; } = "tenant";
    /// <summary>Localized display name as JSON (language code → text).</summary>
    public string NameJson { get; set; } = "{}";
    public string? DescriptionJson { get; set; }
    public int SortOrder { get; set; }
    /// <summary>False when the permission was removed from the catalog. Kept so existing references stay readable.</summary>
    public bool IsActive { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A tenant role: a named set of permissions with a data-access scope. Roles from the tenant's configuration
/// package are seeded as system roles (workflows refer to them by code); administrators create the others.
/// </summary>
public sealed class Role : TenantEntity
{
    public string Code { get; set; } = "";
    /// <summary>Localized name as JSON (language code → text).</summary>
    public string NameJson { get; set; } = "{}";
    public string? DescriptionJson { get; set; }
    /// <summary>tenant | unit | assigned | own — which cases the role's holders can see.</summary>
    public string Scope { get; set; } = "assigned";
    /// <summary>Seeded from configuration. Its code is referenced by workflows, so it cannot be deactivated.</summary>
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }
    public string? ModifiedBy { get; set; }
    public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString("N");
    public List<RolePermission> Permissions { get; set; } = [];
}

public sealed class RolePermission : TenantEntity
{
    public Guid RoleId { get; set; }
    public string PermissionCode { get; set; } = "";
}

public enum Confidentiality { Public, Confidential, Anonymous }

public sealed class Complainant : TenantEntity
{
    public string? FullName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? PreferredLanguage { get; set; }
    public Guid? UserId { get; set; }
}

public sealed class Complaint : TenantEntity
{
    public string ReferenceNumber { get; set; } = "";
    public string TrackingCodeHash { get; set; } = "";
    public string ComplaintTypeCode { get; set; } = "";
    public string CategoryCode { get; set; } = "";
    public string? SubcategoryCode { get; set; }
    public string PriorityCode { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Description { get; set; } = "";
    public Confidentiality Confidentiality { get; set; }
    public Guid? ComplainantId { get; set; }
    public Complainant? Complainant { get; set; }
    /// <summary>Dynamic field values as JSON object (keys are configured field keys).</summary>
    public string FieldsJson { get; set; } = "{}";
    public string? IntakeChannel { get; set; }
    public string RoutingUnitCode { get; set; } = "";
    public string? AssignedUnitCode { get; set; }
    public Guid? AssignedUserId { get; set; }
    public string? AssignedUserName { get; set; }
    /// <summary>The configuration version the case is pinned to. Later configuration changes never alter it silently.</summary>
    public Guid ConfigurationVersionId { get; set; }
    public string WorkflowCode { get; set; } = "";
    public string StageCode { get; set; } = "";
    public string StatusCode { get; set; } = "";
    public string? PreviousStageCode { get; set; }
    public DateTimeOffset StageEnteredAt { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public DateTimeOffset? RegisteredAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset LastUpdatedAt { get; set; }
    public string? ClosureReasonCode { get; set; }
    public string? RequestedInformation { get; set; }
    public int AppealLevel { get; set; }
    public bool IsPossibleDuplicate { get; set; }
    public Guid? DuplicateOfId { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
}

public enum TaskState { Open, Completed, Cancelled }

public sealed class CaseTask : TenantEntity
{
    /// <summary>stage (work for the responsible party of a stage) | panel-vote (individual panel member assessment)</summary>
    public string Kind { get; set; } = "stage";
    public Guid ComplaintId { get; set; }
    public Complaint? Complaint { get; set; }
    public string StageCode { get; set; } = "";
    public string? AssignedRoleCode { get; set; }
    public string? AssignedUnitCode { get; set; }
    public Guid? AssignedUserId { get; set; }
    public string? AssignedUserName { get; set; }
    public TaskState State { get; set; } = TaskState.Open;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public DateTimeOffset? WarnAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedByUserId { get; set; }
    public string? SlaCode { get; set; }
    public DateTimeOffset? WarningSentAt { get; set; }
    public DateTimeOffset? OverdueSentAt { get; set; }
}

public enum CaseEventKind { Submission, Transition, Assignment, Note, Evidence, Decision, Appeal, Panel, System }

/// <summary>Immutable workflow history entry.</summary>
public sealed class CaseEvent : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public CaseEventKind Kind { get; set; }
    public string? ActionCode { get; set; }
    public string? FromStage { get; set; }
    public string? ToStage { get; set; }
    public Guid? ActorUserId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public string? Remarks { get; set; }
    public string? DataJson { get; set; }
    /// <summary>Whether the entry can be shown on the public tracking page.</summary>
    public bool IsPublic { get; set; }
}

public sealed class CaseNote : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public string Body { get; set; } = "";
    public bool IsInternal { get; set; }
    public Guid? AuthorUserId { get; set; }
    public string AuthorName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class EvidenceItem : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public string EvidenceTypeCode { get; set; } = "";
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string StoragePath { get; set; } = "";
    public string? Description { get; set; }
    public Guid? UploadedByUserId { get; set; }
    public string UploadedByName { get; set; } = "";
    public DateTimeOffset UploadedAt { get; set; }
}

public sealed class EvidenceAccessLog : TenantEntity
{
    public Guid EvidenceId { get; set; }
    public Guid? UserId { get; set; }
    public string UserName { get; set; } = "";
    public string Action { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public bool HashVerified { get; set; }
}

public sealed class ChecklistResponse : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public string ChecklistCode { get; set; } = "";
    public string TransitionCode { get; set; } = "";
    public string ResponsesJson { get; set; } = "{}";
    public Guid? CompletedByUserId { get; set; }
    public string CompletedByName { get; set; } = "";
    public DateTimeOffset CompletedAt { get; set; }
}

public sealed class Decision : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public string Number { get; set; } = "";
    public string TypeCode { get; set; } = "";
    public string Summary { get; set; } = "";
    public int AppealLevel { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public string DecidedByName { get; set; } = "";
    public DateTimeOffset DecidedAt { get; set; }
}

public sealed class Appeal : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public int Level { get; set; }
    public string TypeCode { get; set; } = "";
    public string? PetitionerCode { get; set; }
    public string Grounds { get; set; } = "";
    public Guid? AgainstDecisionId { get; set; }
    public bool IsExceptional { get; set; }
    public Guid? FiledByUserId { get; set; }
    public DateTimeOffset FiledAt { get; set; }
}

public enum PanelStatus { Voting, Concluded }
public enum PanelRole { Chair, Member }
public enum ConflictStatus { Pending, Cleared, Conflict }

public sealed class Panel : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public int Size { get; set; }
    public string MajorityRule { get; set; } = "simple";
    public PanelStatus Status { get; set; } = PanelStatus.Voting;
    public string? OutcomeCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ConcludedAt { get; set; }
    public List<PanelMember> Members { get; set; } = [];
}

public sealed class PanelMember : TenantEntity
{
    public Guid PanelId { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    public PanelRole Role { get; set; }
    public ConflictStatus Conflict { get; set; } = ConflictStatus.Pending;
    public string? ConflictStatement { get; set; }
    public DateTimeOffset? DeclaredAt { get; set; }
    public string? VoteOption { get; set; }
    public string? VoteOpinion { get; set; }
    public DateTimeOffset? VotedAt { get; set; }
}

public sealed class NotificationTemplate : TenantEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string EventCode { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Language { get; set; } = "";
    public string Recipients { get; set; } = "";
    public string? Subject { get; set; }
    public string Body { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int CurrentVersion { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }

    public IReadOnlyList<string> RecipientList => Recipients.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed class NotificationTemplateVersion : TenantEntity
{
    public Guid TemplateId { get; set; }
    public int Version { get; set; }
    public string? Subject { get; set; }
    public string Body { get; set; } = "";
    public string Recipients { get; set; } = "";
    public string ModifiedBy { get; set; } = "";
    public DateTimeOffset ModifiedAt { get; set; }
    public string? ChangeNote { get; set; }
}

public enum DeliveryStatus { Pending, Sent, Failed, Skipped }

/// <summary>Every dispatched notification, keeping the exact rendered content that was sent.</summary>
public sealed class NotificationMessage : TenantEntity
{
    public string EventCode { get; set; } = "";
    public string Channel { get; set; } = "";
    public Guid? TemplateId { get; set; }
    public int? TemplateVersion { get; set; }
    public Guid? RecipientUserId { get; set; }
    public string? RecipientAddress { get; set; }
    public string Language { get; set; } = "";
    public string? Subject { get; set; }
    public string Body { get; set; } = "";
    public Guid? ComplaintId { get; set; }
    public string? Link { get; set; }
    public DeliveryStatus Status { get; set; } = DeliveryStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public bool IsTest { get; set; }
    /// <summary>Provider that accepted the message (smtp, afromessage, twilio…).</summary>
    public string? Provider { get; set; }
    /// <summary>Identifier the provider returned for the message, for tracing with the provider's support.</summary>
    public string? ProviderMessageId { get; set; }
}

public sealed class AuditRecord : TenantEntity
{
    public DateTimeOffset OccurredAt { get; set; }
    public Guid? UserId { get; set; }
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
}

public sealed class NumberSequence : TenantEntity
{
    public string Key { get; set; } = "";
    public long Value { get; set; }
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
}

/// <summary>Records processed idempotency keys so retried submissions return the original result.</summary>
public sealed class IdempotencyRecord : TenantEntity
{
    public string Key { get; set; } = "";
    public string Operation { get; set; } = "";
    public Guid? UserId { get; set; }
    public string? ResultJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
