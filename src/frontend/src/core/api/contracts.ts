// Binding API contract types — mirrors docs/api-contract.md exactly. Do not diverge.

export type Tone = 'neutral' | 'info' | 'success' | 'warning' | 'danger' | 'accent';

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface CodeLabel { code: string; label: string }
export interface Option { value: string; label: string; parent?: string | null; description?: string | null; tone?: Tone | null }
export interface StatusRef { code: string; label: string; tone: Tone; icon?: string | null }
export interface PriorityRef { code: string; label: string; tone: Tone; rank: number }
export interface UserRef { id: string; name: string }

export interface ApiFieldError {
  field: string;
  code: string;
  message: string;
  params?: Record<string, unknown>;
}

export interface ApiProblem {
  type?: string;
  title: string;
  status: number;
  detail?: string;
  code?: string;
  traceId?: string;
  errors?: ApiFieldError[];
}

// ---------- Dynamic fields ----------
export type FieldType =
  | 'text' | 'textarea' | 'number' | 'date' | 'daterange' | 'datetime' | 'select' | 'multiselect'
  | 'checkbox' | 'radio' | 'email' | 'phone' | 'url' | 'file';

export type RuleOperator = 'eq' | 'neq' | 'in' | 'notIn' | 'gt' | 'gte' | 'lt' | 'lte' | 'exists' | 'notExists' | 'contains';

export type RuleCondition =
  | { all: RuleCondition[] }
  | { any: RuleCondition[] }
  | { not: RuleCondition }
  | { field: string; op: RuleOperator; value?: unknown };

export interface FieldOptionsSource { list: string; dependsOn?: string | null; role?: string | null; searchable?: boolean; unitTypes?: string[] | null }

export interface FieldDefinition {
  key: string;
  type: FieldType;
  label: string;
  help?: string | null;
  placeholder?: string | null;
  required: boolean;
  minLength?: number | null;
  maxLength?: number | null;
  min?: number | null;
  max?: number | null;
  pattern?: string | null;
  patternMessage?: string | null;
  options?: FieldOptionsSource | null;
  visibleWhen?: RuleCondition | null;
  validation?: { notAfter?: string | null; notBefore?: string | null; minItems?: number | null; maxItems?: number | null } | null;
  /** Complaint forms: the configured field group (heading and wizard step). */
  group?: string | null;
  /** File fields (document slots): the evidence type given to the files, and how many files the slot takes. */
  evidenceType?: string | null;
  multiple?: boolean;
  maxFiles?: number | null;
}

// ---------- Public ----------
export interface LanguageInfo { code: string; name: string; nativeName: string; direction: 'ltr' | 'rtl'; script: string; locale: string; uiFallback: string[] }

export interface PublicTenantProfile {
  tenantId: string;
  name: string;
  shortName: string;
  defaultLanguage: string;
  languages: LanguageInfo[];
  calendar: 'ethiopic' | 'gregory';
  timezone: string;
  branding: {
    logoUrl: string | null;
    faviconUrl: string | null;
    primaryColor: string;
    secondaryColor: string;
    accentColor: string;
    fontFamily: string | null;
    headerTitle: string;
    headerSubtitle: string | null;
    footerText: string | null;
    loginTitle: string | null;
    loginMessage: string | null;
    contact: { address: string | null; phone: string | null; email: string | null; website: string | null };
  };
  publicPortal: {
    enabled: boolean; anonymousSubmission: boolean; confidentialSubmission: boolean; citizenRegistration: boolean; tracking: boolean; introText: string | null;
    /** "Save as draft" is offered on the application form. */
    drafts?: boolean;
    /** Applicants can rate the service (1–5 stars). */
    rating?: boolean;
  };
  terminology: Record<string, string>;
  configurationVersion: number;
}

export interface CategoryDefinition {
  value: string;
  label: string;
  parent: string;
  description: string | null;
  subcategories: Option[];
  fields: FieldDefinition[];
  requiredAttachments: Option[];
}

export interface UploadPolicy { allowedExtensions: string[]; maxFileSizeMb: number; maxFiles: number }

export type TextMode = 'required' | 'optional' | 'hidden';
export type ContactRule = 'phone-or-email' | 'phone' | 'email' | 'phone-and-email';

/** A service the public applies for (complaint type), with its form rules. Reads as an Option. */
export interface ComplaintTypeDefinition extends Option {
  tier: number | null;
  /** Instructions and eligibility rules shown before the form; lines starting with "- " are bullets. */
  instructions: string | null;
  acknowledgeInstructions: boolean;
  subjectMode: TextMode;
  descriptionMode: TextMode;
  contactRule: ContactRule;
  identityModes: Confidentiality[];
  additionalEvidence: boolean;
  nameLabel: string | null;
  escalatesFrom: CodeLabel[];
}

export interface FieldGroup { code: string; label: string; step: 'about' | 'details' | 'attachments' }

export interface ComplaintFormDefinition {
  complaintTypes: ComplaintTypeDefinition[];
  categories: CategoryDefinition[];
  commonFields: FieldDefinition[];
  confidentialityOptions: Option[];
  subject: { minLength: number; maxLength: number };
  description: { minLength: number; maxLength: number };
  upload: UploadPolicy;
  evidenceTypes: Option[];
  intakeChannels: Option[] | null;
  fieldGroups: FieldGroup[];
  /** "Save as draft" is available (public portal). */
  drafts: boolean;
}

export type Confidentiality = 'public' | 'confidential' | 'anonymous';

/** A file uploaded before submission; the token is what the submission (or a draft) refers to. */
export interface StagedUpload { token: string; fileName: string; contentType: string; sizeBytes: number; expiresAt: string }

export interface ComplaintSubmission {
  complaintType: string;
  category: string;
  subcategory?: string | null;
  confidentiality: Confidentiality;
  subject: string;
  description: string;
  fields: Record<string, unknown>;
  complainant?: { fullName: string; phone?: string | null; email?: string | null; preferredLanguage?: string | null } | null;
  intakeChannel?: string | null;
  /** General documents (staged uploads), in addition to the files in document slots. */
  attachments?: { upload: string; evidenceType: string; description?: string | null }[];
  /** The decided earlier-tier case this application escalates. */
  escalation?: { referenceNumber: string; trackingCode: string } | null;
  /** The draft this application was completed from (removed after submission). */
  draft?: { draftNumber: string; resumeCode: string } | null;
}

export interface ComplaintSubmissionResult {
  id: string;
  referenceNumber: string;
  trackingCode: string;
  status: StatusRef;
  submittedAt: string;
  uploadToken: string | null;
  possibleDuplicate: boolean;
  hasReceipt?: boolean;
  escalatedFrom?: string | null;
  attachedFiles?: number;
}

export interface DraftSaveResult { draftNumber: string; resumeCode: string | null; expiresAt: string; codeSent: boolean }
export interface DraftContent<T = unknown> { draftNumber: string; complaintType: string | null; data: T; expiresAt: string }

export interface EscalationPrefill {
  parentReference: string;
  target: CodeLabel;
  decisionNumber: string | null;
  decisionDate: string | null;
  fields: Record<string, unknown>;
  complainant: { fullName: string | null; phone: string | null; email: string | null; preferredLanguage: string | null } | null;
  confidentiality: Confidentiality;
  autoAttachedFields: string[];
}

export interface ServiceRating { stage: 'intake' | 'decision'; stars: number; comment: string | null; ratedAt: string }
export interface PublicDocument { id: string; title: string; issuedAt: string; verificationCode: string }

export interface PublicTrackingResult {
  referenceNumber: string;
  status: StatusRef;
  stage: string;
  category: string;
  submittedAt: string;
  lastUpdatedAt: string;
  informationRequested: boolean;
  requestedInformation: string | null;
  timeline: { at: string; label: string }[];
  decision: { number: string; type: string; decidedAt: string } | null;
  service?: string | null;
  tier?: number | null;
  /** Issued receipt and decision letters the applicant can download. */
  documents?: PublicDocument[] | null;
  /** Taking the case to the next tier: available now, or why not. */
  escalation?: { available: boolean; reason: string | null; target: CodeLabel; deadline: string | null } | null;
  escalatedFrom?: string | null;
  escalatedTo?: string | null;
  /** Stages the applicant may (still) rate: intake, and decision once issued. Null when rating is off. */
  ratingStages?: ('intake' | 'decision')[] | null;
  ratings?: ServiceRating[] | null;
  canUpload?: boolean;
  upload?: UploadPolicy | null;
  evidenceTypes?: Option[] | null;
}

// ---------- Auth ----------
export interface CurrentUser {
  id: string;
  userName: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  tenantId: string | null;
  isPlatformAdmin: boolean;
  preferredLanguage: string | null;
  preferredPageSize: number | null;
  roles: CodeLabel[];
  permissions: string[];
  unit: CodeLabel | null;
}

export interface LoginResponse { accessToken: string; expiresAt: string; user: CurrentUser; recoveryCodes?: string[] | null }

// ---------- Two-step verification (optional per user; an administrator can require it for a user) ----------
export type MfaMethod = 'totp' | 'email' | 'sms';
/** Returned by sign-in instead of a session when a second step is needed. */
export interface MfaChallenge {
  mfaRequired: true;
  challengeToken: string;
  /** The user must set up two-step verification now (required by their administrator). */
  setupRequired: boolean;
  /** Methods offered: for sign-in the user's method plus 'recovery'; for set-up the methods available to the account. */
  methods: (MfaMethod | 'recovery')[];
  method: MfaMethod | null;
  emailHint: string;
  phoneHint: string;
  expiresAt: string;
}
export interface MfaSetupResult { method: MfaMethod; secret: string | null; otpAuthUri: string | null; qrCodeDataUrl: string | null; sentTo: string | null }
export interface MfaStatus {
  enabled: boolean;
  method: MfaMethod | null;
  required: boolean;
  enrolledAt: string | null;
  recoveryCodesRemaining: number;
  availableMethods: MfaMethod[];
  emailHint: string;
  phoneHint: string;
}
export interface MfaEnabledResult { status: MfaStatus; recoveryCodes: string[] }

// ---------- Client configuration ----------
export interface NavItem { key: string; label: string; path: string; icon: string; order: number; group: 'main' | 'admin' | 'platform'; badge?: 'tasks' | null }

export interface ClientConfiguration {
  configurationVersion: number;
  modules: string[];
  features: Record<string, boolean>;
  navigation: NavItem[];
  statuses: StatusRef[];
  priorities: PriorityRef[];
  listing: { pageSizeOptions: number[]; defaultPageSize: number; maxPageSize: number };
  terminology: Record<string, string>;
  calendar: 'ethiopic' | 'gregory';
  timezone: string;
}

// ---------- Complaints ----------
export interface ComplaintListItem {
  id: string;
  referenceNumber: string;
  subject: string;
  complaintType: CodeLabel;
  category: CodeLabel;
  status: StatusRef;
  priority: PriorityRef;
  confidentiality: Confidentiality;
  assignedUnit: CodeLabel | null;
  assignedUser: UserRef | null;
  complainantName: string | null;
  submittedAt: string;
  lastUpdatedAt: string;
  dueAt: string | null;
  isOverdue: boolean;
}

export interface ChecklistQuestion {
  code: string;
  text: string;
  responseType: 'yes-no' | 'yes-no-na' | 'text';
  required: boolean;
  commentRequired: 'never' | 'always' | 'when-no';
}

export interface ChecklistDefinition { code: string; name: string; questions: ChecklistQuestion[] }

export interface WorkflowActionDefinition {
  code: string;
  label: string;
  outcome: string | null;
  tone: 'primary' | 'secondary' | 'danger' | 'success';
  requiresConfirmation: boolean;
  confirmationMessage: string | null;
  fields: FieldDefinition[];
  checklist: ChecklistDefinition | null;
  nextStage: CodeLabel | null;
}

export type ConflictState = 'pending' | 'cleared' | 'conflict';

export interface PanelState {
  id: string;
  status: 'voting' | 'concluded';
  size: number;
  majorityRule: string;
  members: { userId: string; name: string; role: 'chair' | 'member'; conflict: ConflictState; hasVoted: boolean }[];
  voteOptions: Option[];
  me: { role: 'chair' | 'member'; conflict: ConflictState; vote: string | null } | null;
  outcome: CodeLabel | null;
  tally: { option: CodeLabel; count: number }[] | null;
  dissentingOpinions: { member: string; vote: string; opinion: string }[] | null;
}

export interface WorkflowState {
  workflowCode: string;
  workflowName: string;
  stage: CodeLabel;
  status: StatusRef;
  isFinal: boolean;
  responsible: { role: CodeLabel | null; unit: CodeLabel | null; user: UserRef | null; waitingOn: 'complainant' | null };
  pendingAction: string | null;
  dueAt: string | null;
  isOverdue: boolean;
  availableActions: WorkflowActionDefinition[];
  panel: PanelState | null;
}

export interface ComplaintDetail {
  id: string;
  referenceNumber: string;
  subject: string;
  description: string;
  complaintType: CodeLabel;
  category: CodeLabel;
  subcategory: CodeLabel | null;
  priority: PriorityRef;
  status: StatusRef;
  confidentiality: Confidentiality;
  intakeChannel: CodeLabel | null;
  submittedAt: string;
  registeredAt: string | null;
  closedAt: string | null;
  lastUpdatedAt: string;
  dueAt: string | null;
  isOverdue: boolean;
  complainant: { name: string | null; phone: string | null; email: string | null; preferredLanguage: string | null; isAnonymous: boolean; masked: boolean } | null;
  assignedUnit: CodeLabel | null;
  assignedUser: UserRef | null;
  fields: { key: string; label: string; value: string; type: FieldType }[];
  appealLevel: number;
  decisions: { id: string; number: string; type: CodeLabel; summary: string; decidedAt: string; decidedBy: string; appealLevel: number }[];
  workflow: WorkflowState;
  capabilities: { canAddNote: boolean; canAddInternalNote: boolean; canUploadEvidence: boolean; canViewEvidence: boolean };
  /** Tier of the service in a grievance ladder. */
  tier?: number | null;
  /** The earlier-tier case this one escalates, and the later cases that escalate it. */
  escalatedFrom?: CaseLink | null;
  escalatedTo?: CaseLink[] | null;
  ratings?: ServiceRating[] | null;
}

export interface CaseLink { id: string; referenceNumber: string; complaintType: CodeLabel; status: StatusRef; accessible: boolean }

export interface ChecklistAnswer { answer: string; comment?: string | null }

export interface WorkflowActionRequest {
  expectedStage: string;
  values: Record<string, unknown>;
  checklist?: Record<string, ChecklistAnswer>;
}

export type TimelineKind = 'submission' | 'transition' | 'assignment' | 'note' | 'evidence' | 'decision' | 'appeal' | 'panel' | 'system';

export interface TimelineEntry {
  id: string;
  at: string;
  kind: TimelineKind;
  action: string;
  actionCode: string | null;
  fromStage: string | null;
  toStage: string | null;
  actor: string;
  remarks: string | null;
}

export interface CaseNote { id: string; body: string; isInternal: boolean; author: string; createdAt: string }

export interface EvidenceItem {
  id: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  evidenceType: CodeLabel;
  description: string | null;
  sha256: string;
  uploadedBy: string;
  uploadedAt: string;
  purgedAt?: string | null;
  copyAvailable?: boolean;
}

// ---------- Tasks ----------
export interface TaskItem {
  id: string;
  title: string;
  stage: CodeLabel;
  complaintId: string;
  referenceNumber: string;
  complaintSubject: string;
  category: CodeLabel;
  status: 'open' | 'completed' | 'cancelled';
  caseStatus: StatusRef;
  priority: PriorityRef;
  assignedAt: string;
  dueAt: string | null;
  isOverdue: boolean;
  completedAt: string | null;
  assignedRole: CodeLabel | null;
  assignedUnit: CodeLabel | null;
  assignedUser: UserRef | null;
}

export interface TaskSummary { open: number; overdue: number; dueSoon: number }

// ---------- Dashboard & reports ----------
export interface DashboardWidget {
  code: string;
  type: 'stat' | 'bar' | 'list';
  title: string;
  tone: Tone | null;
  link: string | null;
  value: number | null;
  series: { code: string; label: string; value: number }[] | null;
  items: { id: string; title: string; subtitle: string | null; link: string; status: StatusRef | null; dueAt: string | null; isOverdue: boolean }[] | null;
}

export interface ReportDefinition { code: string; title: string; description: string | null; exportable: boolean }

export interface ReportResult {
  code: string;
  title: string;
  generatedAt: string;
  columns: { key: string; label: string; type: 'text' | 'number' | 'date' | 'percent' }[];
  rows: Record<string, string | number | null>[];
  chart: { labelKey: string; valueKey: string } | null;
}

// ---------- Notifications ----------
export interface NotificationItem { id: string; subject: string; body: string; eventCode: string; createdAt: string; readAt: string | null; link: string | null }
export type NotificationPage = PagedResult<NotificationItem> & { unreadCount: number };

// ---------- Administration ----------
export interface AdminUser {
  id: string;
  userName: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  unit: CodeLabel | null;
  roles: CodeLabel[];
  isActive: boolean;
  preferredLanguage: string | null;
  lastLoginAt: string | null;
  createdAt: string;
  mfaEnabled: boolean;
  mfaMethod: MfaMethod | null;
  mfaRequired: boolean;
}

export type ConfigStatus = 'Draft' | 'Validated' | 'PendingApproval' | 'Approved' | 'Active' | 'Archived';

export interface ConfigVersionSummary {
  id: string;
  versionNumber: number;
  status: ConfigStatus;
  changeDescription: string | null;
  createdBy: string;
  createdAt: string;
  modifiedBy: string | null;
  modifiedAt: string | null;
  approvedBy: string | null;
  approvedAt: string | null;
  activatedAt: string | null;
  effectiveDate: string | null;
  isValid: boolean | null;
}

export interface ValidationIssue { section: string; path: string; code: string; message: string }
export interface ValidationReport { isValid: boolean; errors: ValidationIssue[]; warnings: ValidationIssue[] }
export interface ConfigVersionDetail extends ConfigVersionSummary { sections: string[]; validation: ValidationReport | null }
export interface ConfigDiffEntry { section: string; path: string; change: 'added' | 'removed' | 'modified'; before: string | null; after: string | null }
export interface PermissionCatalogEntry { code: string; module: string; label: string; moduleLabel: string; description: string | null }

/** How much of the case register a role's holders can see. */
export type RoleScope = 'assigned' | 'unit' | 'tenant' | 'own';

export interface RoleSummary {
  id: string;
  code: string;
  name: string;
  description: string | null;
  scope: RoleScope;
  isSystem: boolean;
  isActive: boolean;
  permissionCount: number;
  userCount: number;
  createdAt: string;
  modifiedAt: string | null;
}

export interface RoleDetail {
  id: string;
  code: string;
  displayName: string;
  /** Name per language code. */
  name: Record<string, string>;
  description: Record<string, string> | null;
  scope: RoleScope;
  isSystem: boolean;
  isActive: boolean;
  permissions: string[];
  userCount: number;
  concurrencyStamp: string;
  createdAt: string;
  createdBy: string | null;
  modifiedAt: string | null;
  modifiedBy: string | null;
}

export interface SaveRoleRequest {
  code?: string;
  name: Record<string, string>;
  description: Record<string, string>;
  scope: RoleScope;
  permissions: string[];
  concurrencyStamp?: string;
}

/** A seeded permission, named in the user's language. */
export interface PermissionItem { code: string; label: string; description: string | null }
export interface PermissionGroup { module: CodeLabel; permissions: PermissionItem[] }

export interface NotificationCatalog {
  channels: { code: string; label: string; external: boolean; requiresSubject: boolean }[];
  recipientTypes: Option[];
  languages: Option[];
  events: {
    code: string;
    label: string;
    enabled: boolean;
    mandatoryPlaceholders: string[];
    placeholders: { key: string; label: string; group: string; sample: string; channels: string[] }[];
  }[];
}

export interface TemplateSummary {
  id: string;
  code: string;
  name: string;
  event: CodeLabel;
  channel: CodeLabel;
  language: CodeLabel;
  recipients: CodeLabel[];
  isActive: boolean;
  version: number;
  modifiedBy: string | null;
  modifiedAt: string | null;
}

export interface TemplateDetail extends TemplateSummary {
  subject: string | null;
  body: string;
  versions: { version: number; subject: string | null; body: string; modifiedBy: string; modifiedAt: string; changeNote: string | null }[];
}

export interface TemplatePreview {
  subject: string | null;
  body: string;
  html: string | null;
  characterCount: number;
  smsSegments: number | null;
  encoding: 'GSM-7' | 'UCS-2' | null;
  validation: { isValid: boolean; issues: { code: string; message: string; placeholder: string | null }[] };
}

export interface AuditEntry { id: string; at: string; user: string | null; action: string; entityType: string; entityId: string | null; details: string | null; ipAddress: string | null }

// ---------- Platform ----------
export interface TenantSummary {
  tenantId: string;
  name: string;
  status: 'Active' | 'Suspended' | 'Onboarding';
  deploymentMode: 'SharedDatabase' | 'DedicatedDatabase';
  activeConfigurationVersion: number | null;
  createdAt: string;
}

export interface ConfigurationTemplate { code: string; name: string; description: string }

// ---------- Platform: email and SMS integrations ----------
export type IntegrationChannel = 'email' | 'sms';
export type IntegrationFieldType = 'text' | 'password' | 'number' | 'email' | 'url' | 'phone' | 'select' | 'textarea';
export interface IntegrationFieldDef {
  key: string;
  type: IntegrationFieldType;
  required: boolean;
  secret: boolean;
  default?: string | null;
  options?: string[] | null;
  visibleWhenField?: string | null;
  visibleWhenValues?: string[] | null;
  min?: number | null;
  max?: number | null;
}
export interface IntegrationProvider { code: string; delivers: boolean; fields: IntegrationFieldDef[] }
export interface IntegrationChannelCatalog { channel: IntegrationChannel; providers: IntegrationProvider[] }
export interface IntegrationScope { scope: string; name: string; status?: string | null }
/** source: tenant (tenant override) | platform (platform default) | package (tenant configuration package) | default (nothing configured). */
export interface IntegrationOverviewItem {
  scope: string;
  channel: IntegrationChannel;
  provider: string;
  source: string;
  hasOverride: boolean;
  overrideEnabled?: boolean | null;
  lastTestedAt?: string | null;
  lastTestSucceeded?: boolean | null;
}
export interface IntegrationOverview { catalog: IntegrationChannelCatalog[]; scopes: IntegrationScope[]; items: IntegrationOverviewItem[] }
export interface IntegrationSetting {
  scope: string;
  channel: IntegrationChannel;
  exists: boolean;
  provider: string;
  isEnabled: boolean;
  settings: Record<string, string | null>;
  /** Whether each secret is stored; secret values are never returned. */
  secrets: Record<string, boolean>;
  updatedAt?: string | null;
  updatedBy?: string | null;
  lastTestedAt?: string | null;
  lastTestSucceeded?: boolean | null;
  lastTestMessage?: string | null;
  effectiveProvider: string;
  effectiveSource: string;
}
export interface IntegrationTestResult { succeeded: boolean; message: string; testedAt: string }

// ---------- Records management ----------
export interface RecordsState {
  archivedAt: string | null;
  legalHold: boolean;
  legalHoldReason: string | null;
  legalHoldBy: string | null;
  legalHoldAt: string | null;
  disposedAt: string | null;
  legalHoldEnabled: boolean;
  canManageLegalHold: boolean;
}
export type DisposalStatus = 'Pending' | 'Approved' | 'Rejected' | 'Completed';
export interface DisposalItem {
  id: string;
  complaintId: string;
  referenceNumber: string;
  closedAt: string;
  retainUntil: string;
  status: DisposalStatus;
  requestedAt: string;
  decidedBy: string | null;
  decidedAt: string | null;
  decisionNote: string | null;
  completedAt: string | null;
  legalHold: boolean;
}
export interface RetentionPolicy {
  complaintRetentionYears: number;
  evidenceRetentionYears: number;
  auditRetentionYears: number;
  archiveAfterClosureMonths: number;
  legalHoldEnabled: boolean;
  disposalRequiresApproval: boolean;
}
export interface DisposalSummary { policy: RetentionPolicy; pending: number; onLegalHold: number; archived: number; disposed: number }

// ---------- Documents (letters and receipts) ----------
export interface DocumentTemplateOption { code: string; name: string; type: string; available: boolean }
export interface IssuedDocument {
  id: string;
  templateCode: string;
  title: string;
  language: string;
  verificationCode: string;
  verificationUrl: string;
  sha256: string;
  sizeBytes: number;
  issuedByName: string;
  issuedAt: string;
  revokedAt: string | null;
  revokedBy: string | null;
  revokedReason: string | null;
  fileAvailable: boolean;
}
export interface ComplaintDocuments { templates: DocumentTemplateOption[]; issued: IssuedDocument[]; canIssue: boolean }
export interface DocumentVerification {
  found: boolean;
  valid: boolean;
  title: string | null;
  referenceNumber: string | null;
  institution: string | null;
  issuedAt: string | null;
  revokedAt: string | null;
  revokedReason: string | null;
  sha256: string | null;
}

// ---------- Notification delivery log ----------
export interface DeliveryItem {
  id: string;
  createdAt: string;
  eventCode: string;
  channel: 'email' | 'sms';
  recipient: string | null;
  status: 'Pending' | 'Sent' | 'Failed';
  attempts: number;
  nextAttemptAt: string | null;
  sentAt: string | null;
  lastError: string | null;
  provider: string | null;
  providerMessageId: string | null;
  complaintId: string | null;
  referenceNumber: string | null;
  subject: string | null;
  isTest: boolean;
}
export interface DeliverySummary { pending: number; failed: number; sentLast24Hours: number }

// ---------- Audit integrity ----------
export interface AuditVerification {
  intact: boolean;
  checked: number;
  unchained: number;
  firstSequence: number | null;
  lastSequence: number | null;
  brokenAtSequence: number | null;
  problem: string | null;
}

// ---------- Citizen accounts (public portal) ----------
export interface CitizenCodeSent { sentTo: string; expiresAt: string }
export interface CitizenProfile { id: string; fullName: string; email: string | null; phone: string | null; preferredLanguage: string | null; contactVerifiedAt: string | null }
export interface CitizenComplaintItem { id: string; referenceNumber: string; category: string; status: StatusRef; submittedAt: string; lastUpdatedAt: string; awaitingResponse: boolean }
