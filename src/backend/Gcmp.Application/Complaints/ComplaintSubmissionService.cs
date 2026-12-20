using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Documents;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Notifications;
using Gcmp.Application.Workflow;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Rules;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gcmp.Application.Complaints;

/// <summary>Records processed idempotency keys so that retried submissions return the original result.</summary>
public sealed class IdempotencyService(ITenantDbContext db, IClock clock)
{
    public async Task<T?> FindAsync<T>(string? key, string operation, CancellationToken ct) where T : class
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var record = await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Key == key && r.Operation == operation, ct);
        return record?.ResultJson is null ? null : JsonSerializer.Deserialize<T>(record.ResultJson, JsonDefaults.Options);
    }

    public void Record(string? key, string operation, Guid? userId, object? result)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100) return;
        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Key = key, Operation = operation, UserId = userId, CreatedAt = clock.UtcNow,
            ResultJson = result is null ? null : JsonSerializer.Serialize(result, JsonDefaults.Options)
        });
    }
}

public sealed class ComplaintFormService(ITenantContext tenant, ITenantConfigurationProvider configs, LabelsFactory labelsFactory,
    PlatformConfiguration platform, IUserContextAccessor users)
{
    public async Task<ComplaintFormDefinition> GetAsync(bool staff, CancellationToken ct)
    {
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        if (staff) (await users.GetAsync(ct)).Require("complaints.create");
        else if (!config.IsModuleEnabled("public-portal")) throw new NotFoundException();
        var l = labelsFactory.For(config);
        bool ForAudience(FieldDef f) => f.Audience == "all" || f.Audience == (staff ? "staff" : "public");
        OptionDto Item(string list, string code) => new(code, l.ListItem(list, code)!.Label);

        var confidentiality = new List<OptionDto> { new("public", ConfidentialityLabel("public", l)) };
        if (config.Feature("confidentialSubmission")) confidentiality.Add(new("confidential", ConfidentialityLabel("confidential", l)));
        if (config.Feature("anonymousSubmission")) confidentiality.Add(new("anonymous", ConfidentialityLabel("anonymous", l)));

        var uploads = UploadPolicies.For(platform, config);
        return new ComplaintFormDefinition(
            config.ComplaintCategories.ComplaintTypes.Where(t => t.Active).Select(t => TypeDto(t, config, l)).ToList(),
            config.ComplaintCategories.Categories.Where(c => c.Active).Select(c => new CategoryDefinitionDto(
                c.Code, l.T(c.Label), c.ComplaintType, l.TOrNull(c.Description),
                c.Subcategories.Where(s => s.Active).Select(s => new OptionDto(s.Code, l.T(s.Label), c.Code)).ToList(),
                c.Fields.Where(ForAudience).Select(l.Field).ToList(),
                c.RequiredAttachments.Select(a => Item("evidence-type", a)).ToList())).ToList(),
            config.ComplaintCategories.CommonFields.Where(ForAudience).Select(l.Field).ToList(),
            confidentiality,
            new LengthDto(config.ComplaintCategories.Subject.MinLength, config.ComplaintCategories.Subject.MaxLength),
            new LengthDto(config.ComplaintCategories.Description.MinLength, config.ComplaintCategories.Description.MaxLength),
            new UploadPolicyDto(uploads.AllowedTypes.Select(t => t.Extension).ToList(), uploads.MaxFileSizeMb, uploads.MaxFilesPerSubmission),
            (config.List("evidence-type")?.Items ?? []).Where(i => i.Active).Select(i => new OptionDto(i.Code, l.T(i.Label))).ToList(),
            staff ? (config.List("intake-channel")?.Items ?? []).Where(i => i.Active).Select(i => new OptionDto(i.Code, l.T(i.Label))).ToList() : null,
            config.ComplaintCategories.FieldGroups.Select(g => new FieldGroupDto(g.Code, l.T(g.Label), g.Step)).ToList(),
            !staff && config.Feature("submissionDrafts"));
    }

    private static ComplaintTypeDto TypeDto(ComplaintTypeDef t, TenantConfiguration config, Labels l) => new(
        t.Code, l.T(t.Label), l.TOrNull(t.Description), t.Tier, l.TOrNull(t.Instructions), t.AcknowledgeInstructions,
        t.SubjectMode, t.DescriptionMode, t.ContactRule, AllowedIdentityModes(t, config), t.AdditionalEvidence, l.TOrNull(t.NameLabel),
        (t.Escalation?.From ?? []).Select(f => l.ComplaintType(f)).ToList());

    /// <summary>Identity modes a service accepts: its own list, limited by the tenant's feature switches.</summary>
    public static List<string> AllowedIdentityModes(ComplaintTypeDef t, TenantConfiguration config) =>
        ComplaintTypeDef.IdentityModeCodes
            .Where(m => m == "public" || (m == "confidential" && config.Feature("confidentialSubmission")) || (m == "anonymous" && config.Feature("anonymousSubmission")))
            .Where(m => t.IdentityModes is null || t.IdentityModes.Contains(m)).ToList();

    private static readonly Dictionary<string, LocalizedText> IdentityModes = new()
    {
        ["anonymous"] = new() { ["en"] = "Anonymous – do not record my identity", ["am"] = "ስም-አልባ – ማንነቴ አይመዝገብ", ["om"] = "Maqaa malee – eenyummaan koo hin galmeeffamin" },
        ["confidential"] = new() { ["en"] = "Confidential – restrict who can see my identity", ["am"] = "ሚስጥራዊ – ማንነቴን የሚያዩትን ይገድቡ", ["om"] = "Icciitii – kan eenyummaa koo argu daangessaa" },
        ["standard"] = new() { ["en"] = "Standard", ["am"] = "መደበኛ", ["om"] = "Idilee" }
    };

    public static string ConfidentialityLabel(string code, Labels l) => l.T(IdentityModes.TryGetValue(code, out var text) ? text : IdentityModes["standard"]);

    /// <summary>Identity-mode labels for a language added from a translation workbook (ids "identityMode.&lt;code&gt;").</summary>
    public static int AddLanguage(string language, IReadOnlyDictionary<string, string> texts)
    {
        var applied = 0;
        foreach (var (code, text) in IdentityModes)
            if (texts.TryGetValue($"identityMode.{code}", out var t) && !string.IsNullOrWhiteSpace(t)) { text[language] = t; applied++; }
        return applied;
    }
}

/// <summary>
/// Public and assisted complaint intake: validation, classification, reference generation and workflow start. The service
/// (complaint type) decides which texts are asked, the contact rule, the identity modes, the routing field and the
/// escalation path. Files are uploaded beforehand (staged) and claimed here in the same unit of work, so required
/// documents are checked by the server and a case never exists without them.
/// </summary>
public sealed class ComplaintSubmissionService(
    ITenantContext tenant, ITenantDbContext db, ITenantConfigurationProvider configs, LabelsFactory labelsFactory,
    IUserContextAccessor users, FieldValidator fieldValidator, NumberGenerator numbers, NotificationDispatcher notifications,
    IdempotencyService idempotency, AuditService audit, ITokenService tokens, PlatformConfiguration platform, ICurrentUser currentUser, IClock clock,
    StagedUploadService uploads, EscalationService escalations, PublicTrackingService tracking, DocumentService documents,
    SubmissionDraftService drafts, ILogger<ComplaintSubmissionService> logger)
{
    private const string TrackingAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public async Task<ComplaintSubmissionResult> SubmitAsync(ComplaintSubmission s, bool staff, string? idempotencyKey, CancellationToken ct)
    {
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var l = labelsFactory.For(config);
        UserContext? user = null;
        if (staff)
        {
            user = await users.GetAsync(ct);
            user.Require("complaints.create");
        }
        else if (!config.IsModuleEnabled("public-portal")) throw new NotFoundException();

        if (await idempotency.FindAsync<ComplaintSubmissionResult>(idempotencyKey, "complaint.submit", ct) is { } previous) return previous;

        var errors = new List<FieldError>();
        var type = config.ComplaintType(s.ComplaintType);
        if (type is not { Active: true }) { errors.Add(l.Error("complaintType", type is null && string.IsNullOrEmpty(s.ComplaintType) ? "required" : "invalidOption")); type = null; }
        var category = config.Category(s.Category);
        if (category is not { Active: true } || (type is not null && category.ComplaintType != type.Code))
        { errors.Add(l.Error("category", string.IsNullOrEmpty(s.Category) ? "required" : "invalidOption")); category = null; }

        string? subcategory = null;
        if (category is not null && category.Subcategories.Any(x => x.Active))
        {
            if (string.IsNullOrEmpty(s.Subcategory)) errors.Add(l.Error("subcategory", "required"));
            else if (!category.Subcategories.Any(x => x.Active && x.Code == s.Subcategory)) errors.Add(l.Error("subcategory", "invalidOption"));
            else subcategory = s.Subcategory;
        }

        var allowedModes = type is null ? ComplaintTypeDef.IdentityModeCodes.ToList() : ComplaintFormService.AllowedIdentityModes(type, config);
        Confidentiality? confidentiality = s.Confidentiality is { } mode && allowedModes.Contains(mode)
            ? mode switch { "confidential" => Confidentiality.Confidential, "anonymous" => Confidentiality.Anonymous, _ => Confidentiality.Public }
            : null;
        if (confidentiality is null) errors.Add(l.Error("confidentiality", string.IsNullOrEmpty(s.Confidentiality) ? "required" : "invalidOption"));

        var subject = FieldValidator.Sanitize(s.Subject ?? "", multiline: false);
        var description = FieldValidator.Sanitize(s.Description ?? "", multiline: true);
        CheckText("subject", subject, config.ComplaintCategories.Subject, type?.SubjectMode ?? "required", l, errors);
        CheckText("description", description, config.ComplaintCategories.Description, type?.DescriptionMode ?? "required", l, errors);

        Complainant? complainant = null;
        if (confidentiality is not Confidentiality.Anonymous)
            complainant = ValidateComplainant(s.Complainant, config, l, errors, staff ? null : type?.ContactRule ?? "phone-or-email");

        string? channel = null;
        if (staff && !string.IsNullOrEmpty(s.IntakeChannel))
        {
            if (config.ListItem("intake-channel", s.IntakeChannel) is { Active: true }) channel = s.IntakeChannel;
            else errors.Add(l.Error("intakeChannel", "invalidOption"));
        }
        else if (!staff && config.ListItem("intake-channel", "web") is not null) channel = "web";

        // Escalation of a decided earlier-tier case: proven by its reference number and tracking code.
        EscalationPlan? plan = null;
        if (s.Escalation is { } esc && (!string.IsNullOrWhiteSpace(esc.ReferenceNumber) || !string.IsNullOrWhiteSpace(esc.TrackingCode)))
        {
            Complaint? parent = null;
            TenantConfiguration? parentConfig = null;
            try { (parent, parentConfig) = await tracking.FindAsync(esc.ReferenceNumber, esc.TrackingCode, ct); }
            catch (NotFoundException) { errors.Add(l.Error("escalation", "escalation.notAvailable")); }
            if (parent is not null && type is not null)
            {
                var check = await escalations.CheckAsync(parent, config, parentConfig!, ct);
                if (check.Target is null) errors.Add(l.Error("escalation", "escalation.notAvailable"));
                else if (check.Target.Code != type.Code) errors.Add(l.Error("complaintType", "escalation.wrongService"));
                else if (check.Reason is not null) errors.Add(l.Error("escalation", check.Reason));
                else plan = await escalations.PlanAsync(parent, type, check.Decision, config, ct);
            }
        }

        Dictionary<string, object?> values = [];
        var fileFields = new List<FieldDef>();
        if (category is not null)
        {
            var audience = staff ? "staff" : "public";
            var autoFilled = plan?.AutoFilledFields ?? new HashSet<string>();
            var input = s.Fields ?? [];
            // A document slot the earlier case fills automatically is not required from the applicant.
            var fields = config.ComplaintCategories.CommonFields.Concat(category.Fields)
                .Where(f => f.Audience == "all" || f.Audience == audience)
                .Select(f => f.Type == "file" && f.Required && autoFilled.Contains(f.Key) && !input.ContainsKey(f.Key) ? f.WithRequired(false) : f)
                .ToList();
            object? Extra(string path) => path switch
            {
                "subcategory" => subcategory, "category" => category.Code, "complaintType" => category.ComplaintType,
                "confidentiality" => s.Confidentiality, "intakeChannel" => channel, _ => null
            };
            values = await fieldValidator.ValidateAsync(fields, input, l, "fields.", "fields.", Extra, errors, ct);
            fileFields = fields.Where(f => f.Type == "file" && values.ContainsKey(f.Key)).ToList();
        }

        // Files: every token must refer to a file uploaded for this application and not yet used.
        var policy = UploadPolicies.For(platform, config);
        var attachments = s.Attachments ?? [];
        if (attachments.Count > 0 && type is { AdditionalEvidence: false }) errors.Add(l.Error("attachments", "invalidValue"));
        var allTokens = fileFields.SelectMany(f => (List<string>)values[f.Key]!).Concat(attachments.Select(a => a.Upload ?? "")).ToList();
        var staged = allTokens.Count == 0 ? new Dictionary<string, StagedUpload>() : await uploads.FindAsync(allTokens.Where(t => t.Length > 0), ct);
        foreach (var f in fileFields)
            if (((List<string>)values[f.Key]!).Any(t => !staged.ContainsKey(t))) errors.Add(l.Error($"fields.{f.Key}", "uploadExpired"));
        for (var i = 0; i < attachments.Count; i++)
        {
            var a = attachments[i];
            if (a.Upload is null || !staged.ContainsKey(a.Upload)) errors.Add(l.Error($"attachments[{i}]", "uploadExpired"));
            if (config.ListItem("evidence-type", a.EvidenceType) is not { Active: true }) errors.Add(l.Error($"attachments[{i}].evidenceType", string.IsNullOrEmpty(a.EvidenceType) ? "required" : "invalidOption"));
            if (a.Description is { Length: > 1000 }) errors.Add(l.Error($"attachments[{i}].description", "maxLength", new Dictionary<string, object?> { ["max"] = 1000 }));
        }
        if (allTokens.Count > policy.MaxFilesPerSubmission) errors.Add(l.Error("attachments", "tooManyFiles", new Dictionary<string, object?> { ["max"] = policy.MaxFilesPerSubmission }));

        // Documents the category requires (e.g. a copy of the contested decision), from any slot or general attachment.
        if (category is not null)
        {
            var present = fileFields.Select(f => f.EvidenceType).Concat(attachments.Select(a => a.EvidenceType))
                .Concat((plan?.AutoFilledFields ?? new HashSet<string>()).Select(k => EscalationService.FieldsOf(config, category.ComplaintType).FirstOrDefault(f => f.Key == k)?.EvidenceType))
                .Where(x => x is not null).ToHashSet();
            foreach (var required in category.RequiredAttachments.Where(r => !present.Contains(r)))
                errors.Add(l.Error("attachments", "attachmentRequired", new Dictionary<string, object?> { ["type"] = l.ListItem("evidence-type", required)?.Label ?? required }));
        }
        if (errors.Count > 0) throw new ValidationFailedException(errors, l.Message("validationFailed"));

        // A signed-in citizen's complaint is linked to their account; contact details they verified with a code are marked verified.
        if (complainant is not null && currentUser.IsCitizen && currentUser.UserId is { } citizenId
            && await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == citizenId && x.IsCitizen, ct) is { } citizen)
        {
            complainant.UserId = citizen.Id;
            var sameEmail = citizen.Email is not null && string.Equals(citizen.Email, complainant.Email, StringComparison.OrdinalIgnoreCase);
            var samePhone = citizen.Phone is not null && citizen.Phone == complainant.Phone?.Replace(" ", "");
            if (sameEmail || samePhone) complainant.ContactVerifiedAt = citizen.ContactVerifiedAt;
        }

        var workflow = config.Workflow(type!.Workflow)!;
        var stage = workflow.Stage(workflow.InitialStage)!;
        var priority = DeterminePriority(config, category!, values);
        var trackingCode = NewTrackingCode();
        var routingUnit = type.RoutingField is { } rf && values.GetValueOrDefault(rf) is string unitCode && config.Unit(unitCode) is { Active: true }
            ? unitCode : category!.RoutingUnit;
        if (type.SubjectMode == "hidden" || subject.Length == 0) subject = ComposeSubject(config, type, values);
        var actorName = user?.FullName ?? complainant?.FullName ?? l.Message("anonymous");

        Complaint complaint;
        ComplaintSubmissionResult result;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var now = clock.UtcNow;
                var reference = await numbers.NextAsync(config, config.Tenant.ReferenceNumber, "complaint", category!.ReferenceCode, ct);
                complaint = new Complaint
                {
                    ReferenceNumber = reference,
                    TrackingCodeHash = HashTrackingCode(tenant.TenantId!, reference, trackingCode),
                    ComplaintTypeCode = type.Code, CategoryCode = category.Code, SubcategoryCode = subcategory,
                    PriorityCode = priority, Subject = subject, Description = description,
                    Confidentiality = confidentiality!.Value, Complainant = complainant,
                    IntakeChannel = channel, RoutingUnitCode = routingUnit,
                    ConfigurationVersionId = config.VersionId, WorkflowCode = workflow.Code,
                    StageCode = stage.Code, StatusCode = stage.Status, StageEnteredAt = now,
                    SubmittedAt = now, LastUpdatedAt = now, CreatedByUserId = user?.UserId, ParentComplaintId = plan?.Parent.Id
                };
                db.Complaints.Add(complaint);

                // Claim the staged files: document slots keep the evidence ids as their value.
                var stored = new Dictionary<string, object?>(values);
                var attached = 0;
                foreach (var f in fileFields)
                {
                    var ids = new List<string>();
                    foreach (var token in (List<string>)values[f.Key]!)
                    {
                        ids.Add(uploads.Claim(complaint, staged[token], f.EvidenceType!, f.Key, null, user?.UserId, actorName, now).Id.ToString());
                        attached++;
                    }
                    stored[f.Key] = ids;
                }
                foreach (var a in attachments)
                {
                    var desc = a.Description is null ? null : FieldValidator.Sanitize(a.Description, multiline: true);
                    uploads.Claim(complaint, staged[a.Upload!], a.EvidenceType!, null, string.IsNullOrWhiteSpace(desc) ? null : desc, user?.UserId, actorName, now);
                    attached++;
                }
                if (plan is not null)
                {
                    var carried = await escalations.AttachAsync(complaint, plan, config, fileFields.Select(f => f.Key).ToHashSet(), l, now, ct);
                    foreach (var (key, ids) in carried) { stored[key] = ids.Select(x => x.ToString()).ToList(); attached += ids.Count; }
                    db.CaseEvents.Add(new CaseEvent
                    {
                        ComplaintId = plan.Parent.Id, Kind = CaseEventKind.System, ActionCode = "escalated", ActorName = actorName,
                        OccurredAt = now, Remarks = reference, IsPublic = true
                    });
                    audit.Record("complaint.escalated", "Complaint", plan.Parent.Id.ToString(), new { from = plan.Parent.ReferenceNumber, to = reference },
                        user?.UserId, user?.UserName ?? "public");
                }
                complaint.FieldsJson = JsonSerializer.Serialize(stored, JsonDefaults.Options);

                await DetectDuplicateAsync(config, complaint, values, ct);
                var task = StageTasks.Create(complaint, stage, config, now);
                if (task is not null) db.Tasks.Add(task);
                complaint.DueAt = task?.DueAt;
                db.CaseEvents.Add(new CaseEvent
                {
                    ComplaintId = complaint.Id, Kind = CaseEventKind.Submission, ActionCode = "submission", ToStage = stage.Code,
                    ActorUserId = user?.UserId, ActorName = actorName, OccurredAt = now, IsPublic = true,
                    Remarks = plan is null ? null : plan.Parent.ReferenceNumber
                });
                audit.Record(staff ? "complaint.registered-assisted" : "complaint.submitted", "Complaint", complaint.Id.ToString(),
                    new { reference, category = category.Code, channel, routingUnit, parent = plan?.Parent.ReferenceNumber, files = attached }, user?.UserId, user?.UserName ?? "public");
                await notifications.RaiseAsync("complaint-submitted", complaint, config, new NotificationContext { TrackingCode = trackingCode }, ct);

                var uploadToken = staff ? null
                    : tokens.CreateUploadToken(tenant.TenantId!, complaint.Id, now.AddMinutes(platform.Security.PublicUploadTokenMinutes));
                result = new ComplaintSubmissionResult(complaint.Id, reference, trackingCode, l.Status(complaint.StatusCode), now, uploadToken,
                    complaint.IsPossibleDuplicate, type.ReceiptTemplate is not null && config.IsModuleEnabled("documents"), plan?.Parent.ReferenceNumber, attached);
                idempotency.Record(idempotencyKey, "complaint.submit", user?.UserId, result with { UploadToken = null });
                await db.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateException) when (attempt < 4)
            {
                // concurrent reference sequence update: discard and retry with a fresh number
                db.ClearChanges();
            }
        }

        // After the case is safely stored: the receipt, and the draft it came from is no longer needed.
        var receipt = await IssueReceiptAsync(complaint, type, config, actorName, ct);
        try { await drafts.ConsumeAsync(s.Draft, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "The draft of {Reference} could not be removed.", complaint.ReferenceNumber); }
        return result with { HasReceipt = receipt };
    }

    /// <summary>Issues the registration receipt configured for the service. A rendering failure does not undo the submission.</summary>
    private async Task<bool> IssueReceiptAsync(Complaint complaint, ComplaintTypeDef type, TenantConfiguration config, string actorName, CancellationToken ct)
    {
        if (type.ReceiptTemplate is null || !config.IsModuleEnabled("documents")) return false;
        var template = config.DocumentTemplates.Templates.FirstOrDefault(t => t.Code == type.ReceiptTemplate);
        if (template is null) return false;
        try
        {
            await documents.IssueForAsync(complaint, template, config, null, null, actorName, null, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The registration receipt for {Reference} could not be issued.", complaint.ReferenceNumber);
            db.ClearChanges();
            return false;
        }
    }

    /// <summary>The subject of a service that does not ask for one: the service name and the chosen summary.</summary>
    private static string ComposeSubject(TenantConfiguration config, ComplaintTypeDef type, Dictionary<string, object?> values)
    {
        var chain = config.LanguageChain(config.Tenant.DefaultLanguage);
        var text = LocalizedTextResolver.Resolve(type.Label, chain);
        if (type.SummaryField is { } key && values.GetValueOrDefault(key) is string code)
        {
            var field = config.ComplaintCategories.CommonFields.Concat(config.ComplaintCategories.Categories.SelectMany(c => c.Fields)).FirstOrDefault(f => f.Key == key);
            if (field?.Options?.List is { } list && config.ListItem(list, code) is { } item) text = $"{text} — {LocalizedTextResolver.Resolve(item.Label, chain)}";
        }
        return text.Length > 200 ? text[..200] : text;
    }

    private static void CheckText(string field, string value, LengthRule rule, string mode, Labels l, List<FieldError> errors)
    {
        if (mode == "hidden") return;
        if (value.Length == 0) { if (mode == "required") errors.Add(l.Error(field, "required")); }
        else if (value.Length < rule.MinLength) errors.Add(l.Error(field, "minLength", new Dictionary<string, object?> { ["min"] = rule.MinLength }));
        else if (value.Length > rule.MaxLength) errors.Add(l.Error(field, "maxLength", new Dictionary<string, object?> { ["max"] = rule.MaxLength }));
    }

    /// <summary>Applicant identity and contact. <paramref name="contactRule"/> is null for assisted (walk-in) registration.</summary>
    private static Complainant? ValidateComplainant(ComplainantInput? input, TenantConfiguration config, Labels l, List<FieldError> errors, string? contactRule)
    {
        var name = FieldValidator.Sanitize(input?.FullName ?? "", multiline: false);
        var phone = FieldValidator.Sanitize(input?.Phone ?? "", multiline: false);
        var email = FieldValidator.Sanitize(input?.Email ?? "", multiline: false);
        if (name.Length == 0) errors.Add(l.Error("complainant.fullName", "required"));
        else if (name.Length < 2) errors.Add(l.Error("complainant.fullName", "minLength", new Dictionary<string, object?> { ["min"] = 2 }));
        else if (name.Length > 200) errors.Add(l.Error("complainant.fullName", "maxLength", new Dictionary<string, object?> { ["max"] = 200 }));
        if (phone.Length > 0 && !FieldValidator.IsPhone(phone)) errors.Add(l.Error("complainant.phone", "invalidPhone"));
        if (email.Length > 0 && !FieldValidator.IsEmail(email)) errors.Add(l.Error("complainant.email", "invalidEmail"));
        switch (contactRule)
        {
            case "phone-or-email" when phone.Length == 0 && email.Length == 0: errors.Add(l.Error("complainant.phone", "contactRequired")); break;
            case "phone" or "phone-and-email" when phone.Length == 0: errors.Add(l.Error("complainant.phone", "phoneRequired")); break;
        }
        if (contactRule is "email" or "phone-and-email" && email.Length == 0) errors.Add(l.Error("complainant.email", "emailRequired"));
        var language = input?.PreferredLanguage is { } lang && config.Tenant.SupportedLanguages.Contains(lang) ? lang : null;
        if (input?.PreferredLanguage is not null && language is null) errors.Add(l.Error("complainant.preferredLanguage", "invalidOption"));
        return new Complainant { FullName = name, Phone = phone.Length > 0 ? phone : null, Email = email.Length > 0 ? email : null, PreferredLanguage = language ?? l.Language };
    }

    private static string DeterminePriority(TenantConfiguration config, CategoryDef category, Dictionary<string, object?> values)
    {
        object? Facts(string path) => path.StartsWith("fields.") ? values.GetValueOrDefault(path[7..]) : path == "category" ? category.Code : null;
        foreach (var rule in config.ComplaintCategories.PriorityRules)
            if (RuleEngine.Evaluate(rule.When, Facts) && config.ListItem("priority", rule.Priority) is not null) return rule.Priority;
        return category.DefaultPriority;
    }

    private async Task DetectDuplicateAsync(TenantConfiguration config, Complaint complaint, Dictionary<string, object?> values, CancellationToken ct)
    {
        var rules = config.ComplaintCategories.DuplicateDetection;
        if (!rules.Enabled || !config.Feature("duplicateDetection")) return;
        var since = clock.UtcNow.AddDays(-rules.WindowDays);
        var q = db.Complaints.AsNoTracking().Where(c => c.SubmittedAt >= since);
        if (rules.MatchOn.Contains("category")) q = q.Where(c => c.CategoryCode == complaint.CategoryCode);
        var candidates = await q.OrderByDescending(c => c.SubmittedAt).Take(500)
            .Select(c => new { c.Id, c.FieldsJson, Phone = c.Complainant != null ? c.Complainant.Phone : null }).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            var compared = 0;
            var matched = true;
            if (rules.MatchOn.Contains("complainantPhone") && complaint.Complainant?.Phone is { } phone)
            { compared++; matched &= candidate.Phone == phone; }
            foreach (var key in rules.MatchOn.Where(m => m.StartsWith("fields.")).Select(m => m[7..]))
            {
                if (values.GetValueOrDefault(key) is not string mine) continue;
                var theirs = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(candidate.FieldsJson);
                compared++;
                matched &= theirs is not null && theirs.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String
                           && string.Equals(v.GetString(), mine, StringComparison.OrdinalIgnoreCase);
            }
            if (compared > 0 && matched)
            {
                complaint.IsPossibleDuplicate = true;
                complaint.DuplicateOfId = candidate.Id;
                return;
            }
        }
    }

    public static string NewTrackingCode()
    {
        Span<char> chars = stackalloc char[9];
        for (var i = 0; i < 9; i++) chars[i] = i == 4 ? '-' : TrackingAlphabet[RandomNumberGenerator.GetInt32(TrackingAlphabet.Length)];
        return new string(chars);
    }

    public static string HashTrackingCode(string tenantId, string reference, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{tenantId}|{reference}|{code.Trim().ToUpperInvariant()}"))).ToLowerInvariant();
}
