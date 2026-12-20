using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Workflow;
using Gcmp.Configuration;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Records;

public sealed record RetentionRunResult(int Archived, int DisposalRequested, int Disposed, int EvidencePurged, int AuditPurged);
public sealed record LegalHoldRequest(string? Reason);
public sealed record DisposalDecisionRequest(string? Note);
public sealed record RecordsState(DateTimeOffset? ArchivedAt, bool LegalHold, string? LegalHoldReason, string? LegalHoldBy, DateTimeOffset? LegalHoldAt,
    DateTimeOffset? DisposedAt, bool LegalHoldEnabled, bool CanManageLegalHold);
public sealed record DisposalItem(Guid Id, Guid ComplaintId, string ReferenceNumber, DateTimeOffset ClosedAt, DateTimeOffset RetainUntil, string Status,
    DateTimeOffset RequestedAt, string? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote, DateTimeOffset? CompletedAt, bool LegalHold);
public sealed record RetentionPolicy(int ComplaintRetentionYears, int EvidenceRetentionYears, int AuditRetentionYears, int ArchiveAfterClosureMonths,
    bool LegalHoldEnabled, bool DisposalRequiresApproval);
public sealed record DisposalSummary(RetentionPolicy Policy, int Pending, int OnLegalHold, int Archived, int Disposed);

public sealed class DisposalListQuery : ListQuery
{
    public string? Status { get; set; }
}

/// <summary>
/// Records management (data-retention.json): closed complaints are archived after a period, evidence files and personal
/// data are removed when the retention period ends (after approval when the policy requires it), complaints under legal
/// hold are never touched, and old audit records are purged. Every step is audited. Statistics (reference, category,
/// dates, outcome) are kept after disposal.
/// </summary>
public sealed class RecordsService(
    ITenantDbContext db, IUserContextAccessor users, CaseAccessService access, IFileStorage storage, AuditService audit, LabelsFactory labelsFactory, IClock clock,
    Gcmp.Application.ConfigurationEngine.ITenantConfigurationProvider configs)
{
    private const string Removed = "[removed]";
    private const string System = "System";

    /// <summary>One retention pass for the current tenant (background worker). Safe to run on several instances at once.</summary>
    public async Task<RetentionRunResult> RunAsync(TenantConfiguration config, CancellationToken ct)
    {
        var policy = config.DataRetention;
        var now = clock.UtcNow;

        var archiveBefore = now.AddMonths(-Math.Max(1, policy.ArchiveAfterClosureMonths));
        var archived = await db.Complaints.Where(c => c.ClosedAt != null && c.ClosedAt <= archiveBefore && c.ArchivedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, now), ct);
        if (archived > 0) audit.Record("records.archived", "Complaint", null, new { count = archived }, null, System);

        var evidenceBefore = now.AddYears(-Math.Max(1, policy.EvidenceRetentionYears));
        var evidence = await (from e in db.Evidence
                              join c in db.Complaints on e.ComplaintId equals c.Id
                              where e.PurgedAt == null && c.ClosedAt != null && c.ClosedAt <= evidenceBefore && !c.LegalHold
                              select e).Take(500).ToListAsync(ct);
        foreach (var e in evidence)
        {
            await storage.DeleteAsync(e.StoragePath, ct);
            e.PurgedAt = now;
        }
        if (evidence.Count > 0) audit.Record("records.evidence-purged", "Evidence", null, new { count = evidence.Count }, null, System);
        await db.SaveChangesAsync(ct);

        var retainBefore = now.AddYears(-Math.Max(1, policy.ComplaintRetentionYears));
        var due = await db.Complaints.AsNoTracking()
            .Where(c => c.ClosedAt != null && c.ClosedAt <= retainBefore && c.DisposedAt == null && !c.LegalHold)
            .Select(c => new { c.Id, c.ReferenceNumber, ClosedAt = c.ClosedAt!.Value }).Take(500).ToListAsync(ct);
        int requested = 0, disposed = 0;
        foreach (var c in due)
        {
            var request = await db.DisposalRequests.FirstOrDefaultAsync(d => d.ComplaintId == c.Id, ct);
            if (!policy.DisposalRequiresApproval || request?.Status == DisposalStatus.Approved)
            {
                await DisposeAsync(c.Id, System, ct);
                disposed++;
            }
            else if (request is null)
            {
                db.DisposalRequests.Add(new DisposalRequest
                {
                    ComplaintId = c.Id, ReferenceNumber = c.ReferenceNumber, ClosedAt = c.ClosedAt,
                    RetainUntil = c.ClosedAt.AddYears(policy.ComplaintRetentionYears), RequestedAt = now
                });
                audit.Record("records.disposal-requested", "Complaint", c.Id.ToString(), new { c.ReferenceNumber }, null, System);
                requested++;
            }
            else if (request.Status == DisposalStatus.Rejected && request.DecidedAt < now.AddYears(-1))
            {
                // A rejected disposal is proposed again after a year.
                (request.Status, request.RequestedAt, request.DecidedBy, request.DecidedAt, request.DecisionNote) = (DisposalStatus.Pending, now, null, null, null);
                requested++;
            }
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                // Another instance proposed the same complaint at the same moment (unique index); keep going.
                db.ClearChanges();
            }
        }

        var auditBefore = now.AddYears(-Math.Max(1, policy.AuditRetentionYears));
        var auditPurged = await db.AuditRecords.Where(a => a.OccurredAt < auditBefore).ExecuteDeleteAsync(ct);
        if (auditPurged > 0)
        {
            audit.Record("records.audit-purged", "AuditRecord", null, new { count = auditPurged, before = auditBefore }, null, System);
            await db.SaveChangesAsync(ct);
        }
        return new RetentionRunResult(archived, requested, disposed, evidence.Count, auditPurged);
    }

    /// <summary>The field values configured as statistical ("retain": true, never file slots); everything else is removed at disposal.</summary>
    private async Task<string> RetainedFieldsAsync(Complaint c, CancellationToken ct)
    {
        var config = await configs.GetVersionAsync(c.ConfigurationVersionId, ct);
        var keep = config.ComplaintCategories.CommonFields.Concat(config.Category(c.CategoryCode)?.Fields ?? [])
            .Where(f => f.Retain && f.Type != "file").Select(f => f.Key).ToHashSet();
        if (keep.Count == 0) return "{}";
        var values = global::System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, global::System.Text.Json.JsonElement>>(c.FieldsJson) ?? [];
        return global::System.Text.Json.JsonSerializer.Serialize(values.Where(kv => keep.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
    }

    /// <summary>Removes personal data and files of a closed complaint; the reference, category, dates and outcome remain.</summary>
    public async Task DisposeAsync(Guid complaintId, string actor, CancellationToken ct)
    {
        var c = await db.Complaints.Include(x => x.Complainant).FirstAsync(x => x.Id == complaintId, ct);
        if (c.DisposedAt is not null) return;
        if (c.LegalHold) throw new BusinessRuleException("disposal.onHold", "The complaint is under legal hold and cannot be disposed of.");
        var now = clock.UtcNow;
        c.Subject = Removed;
        c.Description = Removed;
        c.FieldsJson = await RetainedFieldsAsync(c, ct);
        c.RequestedInformation = null;
        c.AssignedUserName = null;
        if (c.Complainant is { } person) (person.FullName, person.Phone, person.Email) = (null, null, null);
        foreach (var e in await db.Evidence.Where(e => e.ComplaintId == complaintId && e.PurgedAt == null).ToListAsync(ct))
        {
            await storage.DeleteAsync(e.StoragePath, ct);
            (e.PurgedAt, e.Description) = (now, null);
        }
        foreach (var d in await db.IssuedDocuments.Where(d => d.ComplaintId == complaintId && d.StoragePath != "").ToListAsync(ct))
        {
            await storage.DeleteAsync(d.StoragePath, ct);
            d.StoragePath = "";
        }
        await db.CaseNotes.Where(n => n.ComplaintId == complaintId).ExecuteUpdateAsync(s => s.SetProperty(n => n.Body, Removed), ct);
        await db.ServiceRatings.Where(r => r.ComplaintId == complaintId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Comment, (string?)null), ct);
        await db.CaseEvents.Where(e => e.ComplaintId == complaintId).ExecuteUpdateAsync(s => s.SetProperty(e => e.Remarks, (string?)null).SetProperty(e => e.DataJson, (string?)null), ct);
        await db.Decisions.Where(d => d.ComplaintId == complaintId).ExecuteUpdateAsync(s => s.SetProperty(d => d.Summary, Removed), ct);
        await db.Appeals.Where(a => a.ComplaintId == complaintId).ExecuteUpdateAsync(s => s.SetProperty(a => a.Grounds, Removed), ct);
        await db.ChecklistResponses.Where(r => r.ComplaintId == complaintId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ResponsesJson, "{}"), ct);
        await db.NotificationMessages.Where(m => m.ComplaintId == complaintId).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.Body, Removed).SetProperty(m => m.Subject, (string?)null).SetProperty(m => m.RecipientAddress, (string?)null), ct);
        c.DisposedAt = now;
        c.LastUpdatedAt = now;
        c.ConcurrencyStamp = Guid.NewGuid();
        if (await db.DisposalRequests.FirstOrDefaultAsync(d => d.ComplaintId == complaintId, ct) is { } request)
            (request.Status, request.CompletedAt) = (DisposalStatus.Completed, now);
        audit.Record("records.disposed", "Complaint", complaintId.ToString(), new { c.ReferenceNumber, actor }, null, actor);
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- legal hold (case level)

    public async Task<RecordsState> StateAsync(Guid complaintId, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var c = await access.GetAccessibleAsync(u, complaintId, ct);
        return State(c, u);
    }

    public async Task<RecordsState> SetLegalHoldAsync(Guid complaintId, LegalHoldRequest request, CancellationToken ct)
    {
        var (u, c, labels) = await HoldContextAsync(complaintId, ct);
        if (c.LegalHold) throw new BusinessRuleException("legalHold.already", labels.Message("legalHold.already"));
        var reason = FieldValidator.Sanitize(request.Reason ?? "", multiline: true);
        if (reason.Length < 5) throw new ValidationFailedException([labels.Error("reason", reason.Length == 0 ? "required" : "minLength", new Dictionary<string, object?> { ["min"] = 5 })]);
        if (reason.Length > 1000) throw new ValidationFailedException([labels.Error("reason", "maxLength", new Dictionary<string, object?> { ["max"] = 1000 })]);
        var now = clock.UtcNow;
        (c.LegalHold, c.LegalHoldReason, c.LegalHoldBy, c.LegalHoldAt) = (true, reason, u.FullName, now);
        db.CaseEvents.Add(new CaseEvent { ComplaintId = c.Id, Kind = CaseEventKind.System, ActionCode = "records.legal-hold", ActorUserId = u.UserId, ActorName = u.FullName, OccurredAt = now, Remarks = reason });
        audit.Record("records.legal-hold", "Complaint", c.Id.ToString(), new { c.ReferenceNumber, reason });
        await db.SaveChangesAsync(ct);
        return State(c, u);
    }

    public async Task<RecordsState> ReleaseLegalHoldAsync(Guid complaintId, LegalHoldRequest request, CancellationToken ct)
    {
        var (u, c, labels) = await HoldContextAsync(complaintId, ct);
        if (!c.LegalHold) throw new BusinessRuleException("legalHold.none", labels.Message("legalHold.none"));
        var reason = FieldValidator.Sanitize(request.Reason ?? "", multiline: true);
        if (reason.Length < 5) throw new ValidationFailedException([labels.Error("reason", reason.Length == 0 ? "required" : "minLength", new Dictionary<string, object?> { ["min"] = 5 })]);
        var now = clock.UtcNow;
        (c.LegalHold, c.LegalHoldReason, c.LegalHoldBy, c.LegalHoldAt) = (false, null, null, null);
        db.CaseEvents.Add(new CaseEvent { ComplaintId = c.Id, Kind = CaseEventKind.System, ActionCode = "records.legal-hold-released", ActorUserId = u.UserId, ActorName = u.FullName, OccurredAt = now, Remarks = reason });
        audit.Record("records.legal-hold-released", "Complaint", c.Id.ToString(), new { c.ReferenceNumber, reason });
        await db.SaveChangesAsync(ct);
        return State(c, u);
    }

    private async Task<(UserContext U, Complaint C, Labels L)> HoldContextAsync(Guid complaintId, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("records.legal-hold");
        var labels = labelsFactory.For(u.Config);
        if (!u.Config.DataRetention.LegalHoldEnabled) throw new BusinessRuleException("legalHold.disabled", labels.Message("legalHold.disabled"));
        var c = await access.GetAccessibleAsync(u, complaintId, ct, track: true);
        return (u, c, labels);
    }

    private static RecordsState State(Complaint c, UserContext u) => new(c.ArchivedAt, c.LegalHold, c.LegalHoldReason, c.LegalHoldBy, c.LegalHoldAt,
        c.DisposedAt, u.Config.DataRetention.LegalHoldEnabled, u.Has("records.legal-hold") && u.Config.DataRetention.LegalHoldEnabled);

    // ---------------------------------------------------------------- disposal decisions (records officer)

    public async Task<DisposalSummary> SummaryAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("records.dispose");
        var p = u.Config.DataRetention;
        return new DisposalSummary(
            new RetentionPolicy(p.ComplaintRetentionYears, p.EvidenceRetentionYears, p.AuditRetentionYears, p.ArchiveAfterClosureMonths, p.LegalHoldEnabled, p.DisposalRequiresApproval),
            await db.DisposalRequests.CountAsync(d => d.Status == DisposalStatus.Pending, ct),
            await db.Complaints.CountAsync(c => c.LegalHold, ct),
            await db.Complaints.CountAsync(c => c.ArchivedAt != null && c.DisposedAt == null, ct),
            await db.Complaints.CountAsync(c => c.DisposedAt != null, ct));
    }

    public async Task<PagedResult<DisposalItem>> ListAsync(DisposalListQuery q, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("records.dispose");
        var query = db.DisposalRequests.AsNoTracking();
        if (Enum.TryParse<DisposalStatus>(q.Status, true, out var status)) query = query.Where(d => d.Status == status);
        if (!string.IsNullOrWhiteSpace(q.Search)) { var s = q.Search.Trim().ToUpperInvariant(); query = query.Where(d => d.ReferenceNumber.Contains(s)); }
        var size = q.PageSize is > 0 and <= 100 ? q.PageSize : 25;
        var page = Math.Max(1, q.Page);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(d => d.Status).ThenBy(d => d.RequestedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var ids = rows.Select(r => r.ComplaintId).ToList();
        var holds = await db.Complaints.AsNoTracking().Where(c => ids.Contains(c.Id) && c.LegalHold).Select(c => c.Id).ToListAsync(ct);
        return new PagedResult<DisposalItem>(rows.Select(r => Map(r, holds.Contains(r.ComplaintId))).ToList(), page, size, total);
    }

    public async Task<DisposalItem> ApproveAsync(Guid id, DisposalDecisionRequest request, CancellationToken ct)
    {
        var (u, r, labels) = await DecisionContextAsync(id, ct);
        if (await db.Complaints.AnyAsync(c => c.Id == r.ComplaintId && c.LegalHold, ct))
            throw new BusinessRuleException("disposal.onHold", labels.Message("disposal.onHold"));
        (r.Status, r.DecidedBy, r.DecidedAt, r.DecisionNote) = (DisposalStatus.Approved, u.FullName, clock.UtcNow, Note(request.Note));
        audit.Record("records.disposal-approved", "Complaint", r.ComplaintId.ToString(), new { r.ReferenceNumber, note = r.DecisionNote });
        await db.SaveChangesAsync(ct);
        await DisposeAsync(r.ComplaintId, u.FullName, ct);
        return Map(r, false);
    }

    public async Task<DisposalItem> RejectAsync(Guid id, DisposalDecisionRequest request, CancellationToken ct)
    {
        var (u, r, labels) = await DecisionContextAsync(id, ct);
        var note = Note(request.Note);
        if (note is null || note.Length < 5) throw new ValidationFailedException([labels.Error("note", "required")]);
        (r.Status, r.DecidedBy, r.DecidedAt, r.DecisionNote) = (DisposalStatus.Rejected, u.FullName, clock.UtcNow, note);
        audit.Record("records.disposal-rejected", "Complaint", r.ComplaintId.ToString(), new { r.ReferenceNumber, note });
        await db.SaveChangesAsync(ct);
        return Map(r, await db.Complaints.AnyAsync(c => c.Id == r.ComplaintId && c.LegalHold, ct));
    }

    private async Task<(UserContext U, DisposalRequest R, Labels L)> DecisionContextAsync(Guid id, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("records.dispose");
        var labels = labelsFactory.For(u.Config);
        var r = await db.DisposalRequests.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException();
        if (r.Status != DisposalStatus.Pending) throw new BusinessRuleException("disposal.notPending", labels.Message("disposal.notPending"));
        return (u, r, labels);
    }

    private static string? Note(string? note) => string.IsNullOrWhiteSpace(note) ? null : FieldValidator.Sanitize(note, multiline: true) is { Length: > 1000 } n ? n[..1000] : FieldValidator.Sanitize(note, multiline: true);

    private static DisposalItem Map(DisposalRequest r, bool hold) => new(r.Id, r.ComplaintId, r.ReferenceNumber, r.ClosedAt, r.RetainUntil, r.Status.ToString(),
        r.RequestedAt, r.DecidedBy, r.DecidedAt, r.DecisionNote, r.CompletedAt, hold);
}
