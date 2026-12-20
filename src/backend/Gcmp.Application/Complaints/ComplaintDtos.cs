using System.Text.Json;
using Gcmp.Application.Common;
using Gcmp.SharedKernel;

namespace Gcmp.Application.Complaints;

public sealed record CategoryDefinitionDto(
    string Value, string Label, string Parent, string? Description,
    IReadOnlyList<OptionDto> Subcategories, IReadOnlyList<FieldDefinitionDto> Fields, IReadOnlyList<OptionDto> RequiredAttachments);

public sealed record LengthDto(int MinLength, int MaxLength);
public sealed record UploadPolicyDto(IReadOnlyList<string> AllowedExtensions, int MaxFileSizeMb, int MaxFiles);

/// <summary>
/// A service the public can apply for (complaint type). It reads as an option (value, label, description) and adds the
/// form rules: instructions, which texts are asked, the contact rule, identity modes and escalation.
/// </summary>
public sealed record ComplaintTypeDto(
    string Value, string Label, string? Description, int? Tier, string? Instructions, bool AcknowledgeInstructions,
    string SubjectMode, string DescriptionMode, string ContactRule, IReadOnlyList<string> IdentityModes, bool AdditionalEvidence,
    string? NameLabel, IReadOnlyList<CodeLabel> EscalatesFrom);

public sealed record FieldGroupDto(string Code, string Label, string Step);

public sealed record ComplaintFormDefinition(
    IReadOnlyList<ComplaintTypeDto> ComplaintTypes,
    IReadOnlyList<CategoryDefinitionDto> Categories,
    IReadOnlyList<FieldDefinitionDto> CommonFields,
    IReadOnlyList<OptionDto> ConfidentialityOptions,
    LengthDto Subject,
    LengthDto Description,
    UploadPolicyDto Upload,
    IReadOnlyList<OptionDto> EvidenceTypes,
    IReadOnlyList<OptionDto>? IntakeChannels,
    IReadOnlyList<FieldGroupDto> FieldGroups,
    bool Drafts);

public sealed record ComplainantInput(string? FullName, string? Phone, string? Email, string? PreferredLanguage);

/// <summary>A file staged before submission (upload token), attached to the application as general evidence.</summary>
public sealed record AttachmentInput(string? Upload, string? EvidenceType, string? Description);
/// <summary>The decided earlier-tier case this application escalates, proven by its reference number and tracking code.</summary>
public sealed record EscalationInput(string? ReferenceNumber, string? TrackingCode);
public sealed record DraftReference(string? DraftNumber, string? ResumeCode);

public sealed record ComplaintSubmission(
    string? ComplaintType, string? Category, string? Subcategory, string? Confidentiality,
    string? Subject, string? Description, Dictionary<string, JsonElement>? Fields,
    ComplainantInput? Complainant, string? IntakeChannel,
    List<AttachmentInput>? Attachments = null, EscalationInput? Escalation = null, DraftReference? Draft = null);

public sealed record ComplaintSubmissionResult(
    Guid Id, string ReferenceNumber, string TrackingCode, StatusRef Status, DateTimeOffset SubmittedAt, string? UploadToken, bool PossibleDuplicate,
    bool HasReceipt = false, string? EscalatedFrom = null, int AttachedFiles = 0);

// ---- drafts ------------------------------------------------------------------
public sealed record DraftSaveRequest(string? DraftNumber, string? ResumeCode, string? ComplaintType, JsonElement Data, List<string>? Uploads,
    string? SendToEmail, string? SendToPhone);
public sealed record DraftSaveResult(string DraftNumber, string? ResumeCode, DateTimeOffset ExpiresAt, bool CodeSent);
public sealed record DraftContent(string DraftNumber, string? ComplaintType, JsonElement Data, DateTimeOffset ExpiresAt);

// ---- escalation, ratings and public documents ------------------------------------
public sealed record EscalationPrefill(
    string ParentReference, CodeLabel Target, string? DecisionNumber, DateTimeOffset? DecisionDate,
    Dictionary<string, JsonElement> Fields, ComplainantInput? Complainant, string Confidentiality, IReadOnlyList<string> AutoAttachedFields);
public sealed record EscalationOptionDto(bool Available, string? Reason, CodeLabel Target, DateTimeOffset? Deadline);
public sealed record RatingRequest(string? ReferenceNumber, string? TrackingCode, string? Stage, int Stars, string? Comment);
public sealed record ServiceRatingDto(string Stage, int Stars, string? Comment, DateTimeOffset RatedAt);
public sealed record PublicDocumentDto(Guid Id, string Title, DateTimeOffset IssuedAt, string VerificationCode);
public sealed record CaseLinkDto(Guid Id, string ReferenceNumber, CodeLabel ComplaintType, StatusRef Status, bool Accessible);

public sealed class ComplaintListQuery : ListQuery
{
    public string? Status { get; set; }
    public string? ComplaintType { get; set; }
    public string? Category { get; set; }
    public string? Priority { get; set; }
    public string? Unit { get; set; }
    public string? AssignedTo { get; set; }
    public string? Confidentiality { get; set; }
    public DateOnly? SubmittedFrom { get; set; }
    public DateOnly? SubmittedTo { get; set; }
    public bool? Overdue { get; set; }
    public bool? Open { get; set; }
}

public sealed record ComplaintListItem(
    Guid Id, string ReferenceNumber, string Subject, CodeLabel ComplaintType, CodeLabel Category, StatusRef Status, PriorityRef Priority,
    string Confidentiality, CodeLabel? AssignedUnit, UserRef? AssignedUser, string? ComplainantName,
    DateTimeOffset SubmittedAt, DateTimeOffset LastUpdatedAt, DateTimeOffset? DueAt, bool IsOverdue);

public sealed record ChecklistQuestionDto(string Code, string Text, string ResponseType, bool Required, string CommentRequired);
public sealed record ChecklistDefinitionDto(string Code, string Name, IReadOnlyList<ChecklistQuestionDto> Questions);

public sealed record WorkflowActionDefinition(
    string Code, string Label, string? Outcome, string Tone, bool RequiresConfirmation, string? ConfirmationMessage,
    IReadOnlyList<FieldDefinitionDto> Fields, ChecklistDefinitionDto? Checklist, CodeLabel? NextStage);

public sealed record PanelMemberDto(Guid UserId, string Name, string Role, string Conflict, bool HasVoted);
public sealed record PanelMeDto(string Role, string Conflict, string? Vote);
public sealed record TallyDto(CodeLabel Option, int Count);
public sealed record DissentDto(string Member, string Vote, string Opinion);

public sealed record PanelState(
    Guid Id, string Status, int Size, string MajorityRule, IReadOnlyList<PanelMemberDto> Members, IReadOnlyList<OptionDto> VoteOptions,
    PanelMeDto? Me, CodeLabel? Outcome, IReadOnlyList<TallyDto>? Tally, IReadOnlyList<DissentDto>? DissentingOpinions);

public sealed record ResponsibleDto(CodeLabel? Role, CodeLabel? Unit, UserRef? User, string? WaitingOn);

public sealed record WorkflowState(
    string WorkflowCode, string WorkflowName, CodeLabel Stage, StatusRef Status, bool IsFinal, ResponsibleDto Responsible,
    string? PendingAction, DateTimeOffset? DueAt, bool IsOverdue, IReadOnlyList<WorkflowActionDefinition> AvailableActions, PanelState? Panel);

public sealed record ComplainantDto(string? Name, string? Phone, string? Email, string? PreferredLanguage, bool IsAnonymous, bool Masked);
public sealed record FieldValueDto(string Key, string Label, string Value, string Type);
public sealed record DecisionDto(Guid Id, string Number, CodeLabel Type, string Summary, DateTimeOffset DecidedAt, string DecidedBy, int AppealLevel);
public sealed record CapabilitiesDto(bool CanAddNote, bool CanAddInternalNote, bool CanUploadEvidence, bool CanViewEvidence);

public sealed record ComplaintDetail(
    Guid Id, string ReferenceNumber, string Subject, string Description,
    CodeLabel ComplaintType, CodeLabel Category, CodeLabel? Subcategory, PriorityRef Priority, StatusRef Status,
    string Confidentiality, CodeLabel? IntakeChannel,
    DateTimeOffset SubmittedAt, DateTimeOffset? RegisteredAt, DateTimeOffset? ClosedAt, DateTimeOffset LastUpdatedAt,
    DateTimeOffset? DueAt, bool IsOverdue, ComplainantDto? Complainant, CodeLabel? AssignedUnit, UserRef? AssignedUser,
    IReadOnlyList<FieldValueDto> Fields, int AppealLevel, IReadOnlyList<DecisionDto> Decisions, WorkflowState Workflow, CapabilitiesDto Capabilities,
    int? Tier = null, CaseLinkDto? EscalatedFrom = null, IReadOnlyList<CaseLinkDto>? EscalatedTo = null, IReadOnlyList<ServiceRatingDto>? Ratings = null);

public sealed record TimelineEntry(
    Guid Id, DateTimeOffset At, string Kind, string Action, string? ActionCode, string? FromStage, string? ToStage, string Actor, string? Remarks);

public sealed record CaseNoteDto(Guid Id, string Body, bool IsInternal, string Author, DateTimeOffset CreatedAt);
public sealed record NoteRequest(string? Body, bool IsInternal);

public sealed record EvidenceItemDto(
    Guid Id, string FileName, string ContentType, long SizeBytes, CodeLabel EvidenceType, string? Description, string Sha256, string UploadedBy, DateTimeOffset UploadedAt, DateTimeOffset? PurgedAt = null, bool CopyAvailable = false);

public sealed record UploadedFile(string FileName, long Length, Func<Stream> OpenReadStream);

public sealed record TrackingRequest(string? ReferenceNumber, string? TrackingCode);
public sealed record RespondRequest(string? ReferenceNumber, string? TrackingCode, string? Message);
public sealed record TimelinePoint(DateTimeOffset At, string Label);
public sealed record PublicDecisionDto(string Number, string Type, DateTimeOffset DecidedAt);

public sealed record PublicTrackingResult(
    string ReferenceNumber, StatusRef Status, string Stage, string Category, DateTimeOffset SubmittedAt, DateTimeOffset LastUpdatedAt,
    bool InformationRequested, string? RequestedInformation, IReadOnlyList<TimelinePoint> Timeline, PublicDecisionDto? Decision,
    string? Service = null, int? Tier = null, IReadOnlyList<PublicDocumentDto>? Documents = null, EscalationOptionDto? Escalation = null,
    string? EscalatedFrom = null, string? EscalatedTo = null, IReadOnlyList<string>? RatingStages = null, IReadOnlyList<ServiceRatingDto>? Ratings = null,
    bool CanUpload = false, UploadPolicyDto? Upload = null, IReadOnlyList<OptionDto>? EvidenceTypes = null);
