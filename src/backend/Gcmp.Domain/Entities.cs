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

public sealed class PlatformUser : IMfaAccount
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
    public string? Phone => null;
    // ---- two-step verification (optional per user; see IMfaAccount) ----
    public bool MfaEnabled { get; set; }
    /// <summary>totp | email | sms</summary>
    public string? MfaMethod { get; set; }
    /// <summary>Set by an administrator for this user only; the user must enrol at the next sign-in.</summary>
    public bool MfaRequired { get; set; }
    public string? MfaSecret { get; set; }
    public string? MfaPendingMethod { get; set; }
    public string? MfaPendingSecret { get; set; }
    public string? MfaRecoveryCodes { get; set; }
    public long? MfaLastTotpStep { get; set; }
    public string? MfaCodeHash { get; set; }
    public DateTimeOffset? MfaCodeExpiresAt { get; set; }
    public DateTimeOffset? MfaCodeSentAt { get; set; }
    public int MfaFailedAttempts { get; set; }
    public DateTimeOffset? MfaEnrolledAt { get; set; }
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
    /// <summary>Position in the tamper-evident chain (0 for records written before the chain existed).</summary>
    public long Sequence { get; set; }
    public string? PreviousHash { get; set; }
    public string? Hash { get; set; }
}

/// <summary>Head of the platform audit hash chain (a single row).</summary>
public sealed class PlatformAuditChainHead
{
    public int Id { get; set; } = 1;
    public long Sequence { get; set; }
    public string LastHash { get; set; } = "";
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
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

public sealed class User : TenantEntity, IMfaAccount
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
    /// <summary>Citizen accounts sign in with one-time codes on the public portal and have no staff access.</summary>
    public bool IsCitizen { get; set; }
    public DateTimeOffset? ContactVerifiedAt { get; set; }
    // ---- two-step verification (optional per user; see IMfaAccount) ----
    public bool MfaEnabled { get; set; }
    /// <summary>totp | email | sms</summary>
    public string? MfaMethod { get; set; }
    /// <summary>Set by an administrator for this user only; the user must enrol at the next sign-in.</summary>
    public bool MfaRequired { get; set; }
    public string? MfaSecret { get; set; }
    public string? MfaPendingMethod { get; set; }
    public string? MfaPendingSecret { get; set; }
    public string? MfaRecoveryCodes { get; set; }
    public long? MfaLastTotpStep { get; set; }
    public string? MfaCodeHash { get; set; }
    public DateTimeOffset? MfaCodeExpiresAt { get; set; }
    public DateTimeOffset? MfaCodeSentAt { get; set; }
    public int MfaFailedAttempts { get; set; }
    public DateTimeOffset? MfaEnrolledAt { get; set; }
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
    /// <summary>Set when the contact details were confirmed with a one-time code.</summary>
    public DateTimeOffset? ContactVerifiedAt { get; set; }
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
    /// <summary>The earlier-tier case this application escalates (a decided case of the previous service).</summary>
    public Guid? ParentComplaintId { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();

    // ---- records management (data-retention.json) ----
    public DateTimeOffset? ArchivedAt { get; set; }
    public bool LegalHold { get; set; }
    public string? LegalHoldReason { get; set; }
    public string? LegalHoldBy { get; set; }
    public DateTimeOffset? LegalHoldAt { get; set; }
    /// <summary>Personal data and evidence were removed at the end of the retention period; statistics are kept.</summary>
    public DateTimeOffset? DisposedAt { get; set; }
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
    /// <summary>The form's file field (document slot) the file was attached to, if any.</summary>
    public string? FieldKey { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string StoragePath { get; set; } = "";
    public string? Description { get; set; }
    public Guid? UploadedByUserId { get; set; }
    public string UploadedByName { get; set; } = "";
    public DateTimeOffset UploadedAt { get; set; }
    /// <summary>The file was deleted when its retention period ended; the record and hash remain.</summary>
    public DateTimeOffset? PurgedAt { get; set; }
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
    /// <summary>Delivery lease: the worker instance that claimed the message, and until when.</summary>
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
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
    /// <summary>Position in the tenant's tamper-evident chain (0 for records written before the chain existed).</summary>
    public long Sequence { get; set; }
    public string? PreviousHash { get; set; }
    public string? Hash { get; set; }
}

/// <summary>Head of a tenant's audit hash chain. Its concurrency stamp serialises writers so the chain never forks.</summary>
public sealed class AuditChainHead : TenantEntity
{
    public long Sequence { get; set; }
    public string LastHash { get; set; } = "";
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
}

public enum DisposalStatus { Pending, Approved, Rejected, Completed }

/// <summary>A complaint whose retention period has ended, waiting for (or recording) the disposal decision.</summary>
public sealed class DisposalRequest : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public string ReferenceNumber { get; set; } = "";
    public DateTimeOffset ClosedAt { get; set; }
    public DateTimeOffset RetainUntil { get; set; }
    public DisposalStatus Status { get; set; } = DisposalStatus.Pending;
    public DateTimeOffset RequestedAt { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>A generated letter or receipt. Its verification code is printed as a QR code for public verification.</summary>
public sealed class IssuedDocument : TenantEntity
{
    public Guid ComplaintId { get; set; }
    public string TemplateCode { get; set; } = "";
    public string Title { get; set; } = "";
    public string Language { get; set; } = "";
    public string VerificationCode { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string StoragePath { get; set; } = "";
    public long SizeBytes { get; set; }
    public Guid? IssuedByUserId { get; set; }
    public string IssuedByName { get; set; } = "";
    public DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokedBy { get; set; }
    public string? RevokedReason { get; set; }
}

/// <summary>
/// A file uploaded before the application is submitted. The applicant holds an unguessable token for it (only its hash is
/// stored); the submission claims it and turns it into evidence. Unclaimed uploads expire and are deleted.
/// </summary>
public sealed class StagedUpload : TenantEntity
{
    public string TokenHash { get; set; } = "";
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string StoragePath { get; set; } = "";
    public Guid? UploadedByUserId { get; set; }
    public Guid? DraftId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>An application saved part-way ("Save as draft"), resumed with its number and a secret resume code.</summary>
public sealed class SubmissionDraft : TenantEntity
{
    public string DraftNumber { get; set; } = "";
    public string ResumeCodeHash { get; set; } = "";
    public string? ComplaintTypeCode { get; set; }
    public string DataJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>The applicant's rating of the service (1–5 stars), once after submission and once after the decision.</summary>
public sealed class ServiceRating : TenantEntity
{
    public Guid ComplaintId { get; set; }
    /// <summary>intake | decision</summary>
    public string Stage { get; set; } = "";
    public int Stars { get; set; }
    public string? Comment { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>A one-time code sent to an email address or phone number (citizen sign-in).</summary>
public sealed class OtpChallenge : TenantEntity
{
    public string Purpose { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Destination { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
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

/// <summary>Two-step verification state shared by tenant users and platform administrators.</summary>
public interface IMfaAccount
{
    Guid Id { get; }
    string UserName { get; }
    string? Email { get; }
    string? Phone { get; }
    bool IsActive { get; }
    bool MfaEnabled { get; set; }
    string? MfaMethod { get; set; }
    bool MfaRequired { get; set; }
    string? MfaSecret { get; set; }
    string? MfaPendingMethod { get; set; }
    string? MfaPendingSecret { get; set; }
    string? MfaRecoveryCodes { get; set; }
    long? MfaLastTotpStep { get; set; }
    string? MfaCodeHash { get; set; }
    DateTimeOffset? MfaCodeExpiresAt { get; set; }
    DateTimeOffset? MfaCodeSentAt { get; set; }
    int MfaFailedAttempts { get; set; }
    DateTimeOffset? MfaEnrolledAt { get; set; }
    DateTimeOffset? LockoutEnd { get; set; }
    DateTimeOffset? LastLoginAt { get; set; }
}
