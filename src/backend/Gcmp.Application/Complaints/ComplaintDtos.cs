using System.Text.Json;
using Gcmp.Application.Common;
using Gcmp.SharedKernel;

namespace Gcmp.Application.Complaints;

public sealed record CategoryDefinitionDto(
    string Value, string Label, string Parent, string? Description,
    IReadOnlyList<OptionDto> Subcategories, IReadOnlyList<FieldDefinitionDto> Fields, IReadOnlyList<OptionDto> RequiredAttachments);

public sealed record LengthDto(int MinLength, int MaxLength);
public sealed record UploadPolicyDto(IReadOnlyList<string> AllowedExtensions, int MaxFileSizeMb, int MaxFiles);

public sealed record ComplaintFormDefinition(
    IReadOnlyList<OptionDto> ComplaintTypes,
    IReadOnlyList<CategoryDefinitionDto> Categories,
    IReadOnlyList<FieldDefinitionDto> CommonFields,
    IReadOnlyList<OptionDto> ConfidentialityOptions,
    LengthDto Subject,
    LengthDto Description,
    UploadPolicyDto Upload,
    IReadOnlyList<OptionDto> EvidenceTypes,
    IReadOnlyList<OptionDto>? IntakeChannels);

public sealed record ComplainantInput(string? FullName, string? Phone, string? Email, string? PreferredLanguage);

public sealed record ComplaintSubmission(
    string? ComplaintType, string? Category, string? Subcategory, string? Confidentiality,
    string? Subject, string? Description, Dictionary<string, JsonElement>? Fields,
    ComplainantInput? Complainant, string? IntakeChannel);

public sealed record ComplaintSubmissionResult(
    Guid Id, string ReferenceNumber, string TrackingCode, StatusRef Status, DateTimeOffset SubmittedAt, string? UploadToken, bool PossibleDuplicate);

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
    IReadOnlyList<FieldValueDto> Fields, int AppealLevel, IReadOnlyList<DecisionDto> Decisions, WorkflowState Workflow, CapabilitiesDto Capabilities);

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
    bool InformationRequested, string? RequestedInformation, IReadOnlyList<TimelinePoint> Timeline, PublicDecisionDto? Decision);
