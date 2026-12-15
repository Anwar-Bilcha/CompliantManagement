using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.ConfigurationEngine;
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

        var uploads = platform.Security.Uploads;
        return new ComplaintFormDefinition(
            config.ComplaintCategories.ComplaintTypes.Where(t => t.Active).Select(t => new OptionDto(t.Code, l.T(t.Label), null, l.TOrNull(t.Description))).ToList(),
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
            staff ? (config.List("intake-channel")?.Items ?? []).Where(i => i.Active).Select(i => new OptionDto(i.Code, l.T(i.Label))).ToList() : null);
    }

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

/// <summary>Public and assisted complaint intake: validation, classification, reference generation and workflow start.</summary>
public sealed class ComplaintSubmissionService(
    ITenantContext tenant, ITenantDbContext db, ITenantConfigurationProvider configs, LabelsFactory labelsFactory,
    IUserContextAccessor users, FieldValidator fieldValidator, NumberGenerator numbers, NotificationDispatcher notifications,
    IdempotencyService idempotency, AuditService audit, ITokenService tokens, PlatformConfiguration platform, ICurrentUser currentUser, IClock clock)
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
        if (type is not { Active: true }) errors.Add(l.Error("complaintType", type is null && string.IsNullOrEmpty(s.ComplaintType) ? "required" : "invalidOption"));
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

        var confidentiality = s.Confidentiality switch
        {
            "public" => Confidentiality.Public,
            "confidential" when config.Feature("confidentialSubmission") => Confidentiality.Confidential,
            "anonymous" when config.Feature("anonymousSubmission") => Confidentiality.Anonymous,
            _ => (Confidentiality?)null
        };
        if (confidentiality is null) errors.Add(l.Error("confidentiality", string.IsNullOrEmpty(s.Confidentiality) ? "required" : "invalidOption"));

        var subject = FieldValidator.Sanitize(s.Subject ?? "", multiline: false);
        var description = FieldValidator.Sanitize(s.Description ?? "", multiline: true);
        CheckLength("subject", subject, config.ComplaintCategories.Subject, l, errors);
        CheckLength("description", description, config.ComplaintCategories.Description, l, errors);

        Complainant? complainant = null;
        if (confidentiality is not Confidentiality.Anonymous)
            complainant = ValidateComplainant(s.Complainant, config, l, errors, requireContact: !staff);

        string? channel = null;
        if (staff && !string.IsNullOrEmpty(s.IntakeChannel))
        {
            if (config.ListItem("intake-channel", s.IntakeChannel) is { Active: true }) channel = s.IntakeChannel;
            else errors.Add(l.Error("intakeChannel", "invalidOption"));
        }
        else if (!staff && config.ListItem("intake-channel", "web") is not null) channel = "web";

        Dictionary<string, object?> values = [];
        if (category is not null)
        {
            var audience = staff ? "staff" : "public";
            var fields = config.ComplaintCategories.CommonFields.Concat(category.Fields)
                .Where(f => f.Audience == "all" || f.Audience == audience).ToList();
            object? Extra(string path) => path switch
            {
                "subcategory" => subcategory, "category" => category.Code, "complaintType" => category.ComplaintType,
                "confidentiality" => s.Confidentiality, "intakeChannel" => channel, _ => null
            };
            values = await fieldValidator.ValidateAsync(fields, s.Fields ?? [], l, "fields.", "fields.", Extra, errors, ct);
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

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var now = clock.UtcNow;
                var reference = await numbers.NextAsync(config, config.Tenant.ReferenceNumber, "complaint", category!.ReferenceCode, ct);
                var complaint = new Complaint
                {
                    ReferenceNumber = reference,
                    TrackingCodeHash = HashTrackingCode(tenant.TenantId!, reference, trackingCode),
                    ComplaintTypeCode = type.Code, CategoryCode = category.Code, SubcategoryCode = subcategory,
                    PriorityCode = priority, Subject = subject, Description = description,
                    Confidentiality = confidentiality!.Value, Complainant = complainant,
                    FieldsJson = JsonSerializer.Serialize(values, JsonDefaults.Options),
                    IntakeChannel = channel, RoutingUnitCode = category.RoutingUnit,
                    ConfigurationVersionId = config.VersionId, WorkflowCode = workflow.Code,
                    StageCode = stage.Code, StatusCode = stage.Status, StageEnteredAt = now,
                    SubmittedAt = now, LastUpdatedAt = now, CreatedByUserId = user?.UserId
                };
                await DetectDuplicateAsync(config, complaint, values, ct);
                db.Complaints.Add(complaint);
                var task = StageTasks.Create(complaint, stage, config, now);
                if (task is not null) db.Tasks.Add(task);
                complaint.DueAt = task?.DueAt;
                db.CaseEvents.Add(new CaseEvent
                {
                    ComplaintId = complaint.Id, Kind = CaseEventKind.Submission, ActionCode = "submission", ToStage = stage.Code,
                    ActorUserId = user?.UserId, ActorName = user?.FullName ?? complainant?.FullName ?? l.Message("anonymous"),
                    OccurredAt = now, IsPublic = true
                });
                audit.Record(staff ? "complaint.registered-assisted" : "complaint.submitted", "Complaint", complaint.Id.ToString(),
                    new { reference, category = category.Code, channel }, user?.UserId, user?.UserName ?? "public");
                await notifications.RaiseAsync("complaint-submitted", complaint, config, new NotificationContext { TrackingCode = trackingCode }, ct);

                var uploadToken = staff ? null
                    : tokens.CreateUploadToken(tenant.TenantId!, complaint.Id, now.AddMinutes(platform.Security.PublicUploadTokenMinutes));
                var result = new ComplaintSubmissionResult(complaint.Id, reference, trackingCode, l.Status(complaint.StatusCode), now, uploadToken, complaint.IsPossibleDuplicate);
                idempotency.Record(idempotencyKey, "complaint.submit", user?.UserId, result with { UploadToken = null });
                await db.SaveChangesAsync(ct);
                return result;
            }
            catch (DbUpdateException) when (attempt < 4)
            {
                // concurrent reference sequence update: discard and retry with a fresh number
                db.ClearChanges();
            }
        }
    }

    private static void CheckLength(string field, string value, LengthRule rule, Labels l, List<FieldError> errors)
    {
        if (value.Length == 0) errors.Add(l.Error(field, "required"));
        else if (value.Length < rule.MinLength) errors.Add(l.Error(field, "minLength", new Dictionary<string, object?> { ["min"] = rule.MinLength }));
        else if (value.Length > rule.MaxLength) errors.Add(l.Error(field, "maxLength", new Dictionary<string, object?> { ["max"] = rule.MaxLength }));
    }

    private static Complainant? ValidateComplainant(ComplainantInput? input, TenantConfiguration config, Labels l, List<FieldError> errors, bool requireContact)
    {
        var name = FieldValidator.Sanitize(input?.FullName ?? "", multiline: false);
        var phone = FieldValidator.Sanitize(input?.Phone ?? "", multiline: false);
        var email = FieldValidator.Sanitize(input?.Email ?? "", multiline: false);
        if (name.Length == 0) errors.Add(l.Error("complainant.fullName", "required"));
        else if (name.Length < 2) errors.Add(l.Error("complainant.fullName", "minLength", new Dictionary<string, object?> { ["min"] = 2 }));
        else if (name.Length > 200) errors.Add(l.Error("complainant.fullName", "maxLength", new Dictionary<string, object?> { ["max"] = 200 }));
        if (phone.Length > 0 && !FieldValidator.IsPhone(phone)) errors.Add(l.Error("complainant.phone", "invalidPhone"));
        if (email.Length > 0 && !FieldValidator.IsEmail(email)) errors.Add(l.Error("complainant.email", "invalidEmail"));
        // Online complainants must be reachable; walk-in (assisted) registration may record no contact details.
        if (requireContact && phone.Length == 0 && email.Length == 0) errors.Add(l.Error("complainant.phone", "contactRequired"));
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
