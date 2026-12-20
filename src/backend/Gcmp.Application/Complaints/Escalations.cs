using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Common;
using Gcmp.Application.Documents;
using Gcmp.Application.Localization;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Complaints;

/// <summary>Whether a case can be taken to the next tier now, and if not, why.</summary>
public sealed record EscalationCheck(ComplaintTypeDef? Target, string? Reason, DateTimeOffset? Deadline, Decision? Decision, Complaint? Child);

/// <summary>What an escalation brings along from the earlier case: its decision letter and documents in matching slots.</summary>
public sealed record EscalationPlan(Complaint Parent, ComplaintTypeDef Target, Decision? Decision, IssuedDocument? DecisionLetter,
    IReadOnlyDictionary<string, List<EvidenceItem>> ParentFiles)
{
    /// <summary>File fields of the new application that the plan fills automatically.</summary>
    public IReadOnlySet<string> AutoFilledFields =>
        ParentFiles.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key)
            .Concat(DecisionLetter is not null && Target.Escalation?.ParentDecisionField is { } f ? new[] { f } : Array.Empty<string>())
            .ToHashSet();
}

/// <summary>
/// Tiered grievance ladders (complaint-categories.json → complaintTypes[].escalation). A decided case of one service can be
/// taken to the next service by its applicant: the new application is a separate case with its own reference and tracking
/// code, linked to the earlier one. The earlier decision letter (and documents in matching file slots) are attached
/// automatically, so the applicant does not need to upload what the institution already holds.
/// </summary>
public sealed class EscalationService(ITenantDbContext db, DocumentService documents, StagedUploadService uploads, IClock clock)
{
    /// <summary>The active service that decided cases of <paramref name="fromType"/> escalate into.</summary>
    public static ComplaintTypeDef? Target(TenantConfiguration current, string fromType) =>
        current.ComplaintCategories.ComplaintTypes.FirstOrDefault(t => t.Active && t.Escalation is { } e && e.From.Contains(fromType));

    public async Task<EscalationCheck> CheckAsync(Complaint parent, TenantConfiguration current, TenantConfiguration pinned, CancellationToken ct)
    {
        var target = Target(current, parent.ComplaintTypeCode);
        if (target is null) return new EscalationCheck(null, null, null, null, null);
        // An application declared inadmissible ("rejected") does not block a corrected one.
        var child = await db.Complaints.AsNoTracking().Where(c => c.ParentComplaintId == parent.Id && c.StatusCode != "rejected")
            .OrderByDescending(c => c.SubmittedAt).FirstOrDefaultAsync(ct);
        if (child is not null) return new EscalationCheck(target, "escalation.done", null, null, child);
        var decision = await db.Decisions.AsNoTracking().Where(d => d.ComplaintId == parent.Id).OrderByDescending(d => d.DecidedAt).FirstOrDefaultAsync(ct);
        var e = target.Escalation!;
        var final = pinned.Workflow(parent.WorkflowCode)?.Stage(parent.StageCode)?.Final == true;
        if (e.RequireDecision && (decision is null || !final)) return new EscalationCheck(target, "escalation.noDecision", null, decision, null);
        DateTimeOffset? deadline = e.DeadlineDays is { } days && decision is not null ? decision.DecidedAt.AddDays(days) : null;
        if (deadline is { } d && d < clock.UtcNow) return new EscalationCheck(target, "escalation.deadline", deadline, decision, null);
        return new EscalationCheck(target, null, deadline, decision, null);
    }

    public async Task<EscalationPlan> PlanAsync(Complaint parent, ComplaintTypeDef target, Decision? decision, TenantConfiguration current, CancellationToken ct)
    {
        var e = target.Escalation!;
        var letter = e.ParentDecisionField is null ? null : await documents.LatestDecisionLetterAsync(parent.Id, current, ct);
        var files = new Dictionary<string, List<EvidenceItem>>();
        var fileSources = e.Prefill.Where(kv => kv.Value.StartsWith("files.")).ToList();
        if (fileSources.Count > 0)
        {
            var keys = fileSources.Select(kv => kv.Value[6..]).ToList();
            var evidence = await db.Evidence.AsNoTracking()
                .Where(x => x.ComplaintId == parent.Id && x.PurgedAt == null && x.FieldKey != null && keys.Contains(x.FieldKey))
                .OrderBy(x => x.UploadedAt).ToListAsync(ct);
            foreach (var (targetKey, source) in fileSources)
                files[targetKey] = evidence.Where(x => x.FieldKey == source[6..]).ToList();
        }
        return new EscalationPlan(parent, target, decision, letter, files);
    }

    /// <summary>The values that carry over: same-key fields, then the configured prefill (decision date, earlier units…).</summary>
    public EscalationPrefill Prefill(EscalationPlan plan, TenantConfiguration current, Labels l)
    {
        var parent = plan.Parent;
        var parentFields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(parent.FieldsJson) ?? [];
        var targetFields = FieldsOf(current, plan.Target.Code);
        var values = new Dictionary<string, JsonElement>();
        foreach (var f in targetFields.Where(f => f.Type != "file"))
            if (parentFields.TryGetValue(f.Key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                values[f.Key] = v;
        foreach (var (key, source) in plan.Target.Escalation!.Prefill)
        {
            var field = targetFields.FirstOrDefault(f => f.Key == key);
            if (field is null || field.Type == "file") continue;
            JsonElement? value = source switch
            {
                "decision.date" when plan.Decision is not null => JsonSerializer.SerializeToElement(LocalDate(plan.Decision.DecidedAt, current.Tenant.Timezone)),
                "decision.number" when plan.Decision is not null => JsonSerializer.SerializeToElement(plan.Decision.Number),
                "case.referenceNumber" => JsonSerializer.SerializeToElement(parent.ReferenceNumber),
                _ when source.StartsWith("fields.") && parentFields.TryGetValue(source[7..], out var pv) && pv.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) => pv,
                _ => null
            };
            if (value is { } set) values[key] = set;
        }
        var complainant = parent.Confidentiality == Confidentiality.Anonymous || parent.Complainant is null ? null
            : new ComplainantInput(parent.Complainant.FullName, parent.Complainant.Phone, parent.Complainant.Email, parent.Complainant.PreferredLanguage);
        return new EscalationPrefill(parent.ReferenceNumber, l.ComplaintType(plan.Target.Code), plan.Decision?.Number, plan.Decision?.DecidedAt,
            values, complainant, parent.Confidentiality == Confidentiality.Anonymous ? "public" : parent.Confidentiality.ToString().ToLowerInvariant(),
            plan.AutoFilledFields.ToList());
    }

    /// <summary>
    /// Attaches the earlier case's decision letter and matching documents to the new case, for the file fields the applicant
    /// did not fill. Returns the evidence ids per field. The caller saves the unit of work.
    /// </summary>
    public async Task<Dictionary<string, List<Guid>>> AttachAsync(Complaint child, EscalationPlan plan, TenantConfiguration config, IReadOnlySet<string> uploadedFields,
        Labels l, DateTimeOffset now, CancellationToken ct)
    {
        var result = new Dictionary<string, List<Guid>>();
        var fields = FieldsOf(config, plan.Target.Code);
        var actor = l.Message("systemActor");
        if (plan.DecisionLetter is { } letter && plan.Target.Escalation!.ParentDecisionField is { } decisionField && !uploadedFields.Contains(decisionField)
            && fields.FirstOrDefault(f => f.Key == decisionField) is { EvidenceType: { } type })
        {
            var item = await uploads.CopyAsync(child, letter.StoragePath, $"{letter.TemplateCode}-{letter.VerificationCode}.pdf", "application/pdf", type, decisionField,
                l.Message("parentDecisionFile", new Dictionary<string, object?> { ["reference"] = plan.Parent.ReferenceNumber }), actor, now, ct);
            result[decisionField] = [item.Id];
        }
        foreach (var (key, items) in plan.ParentFiles)
        {
            if (uploadedFields.Contains(key) || result.ContainsKey(key) || items.Count == 0) continue;
            if (fields.FirstOrDefault(f => f.Key == key) is not { EvidenceType: { } fileType } field) continue;
            var copied = new List<Guid>();
            foreach (var source in items.Take(Labels.FileFieldLimit(field)))
                copied.Add((await uploads.CopyAsync(child, source.StoragePath, source.FileName, source.ContentType, fileType, key,
                    plan.Parent.ReferenceNumber, actor, now, ct)).Id);
            result[key] = copied;
        }
        return result;
    }

    public static List<FieldDef> FieldsOf(TenantConfiguration config, string complaintType) =>
        config.ComplaintCategories.CommonFields
            .Concat(config.ComplaintCategories.Categories.Where(c => c.ComplaintType == complaintType).SelectMany(c => c.Fields))
            .GroupBy(f => f.Key).Select(g => g.First()).ToList();

    private static string LocalDate(DateTimeOffset at, string timezone)
    {
        var tz = TimeZoneInfo.TryFindSystemTimeZoneById(timezone, out var found) ? found : TimeZoneInfo.Utc;
        return TimeZoneInfo.ConvertTime(at, tz).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }
}
