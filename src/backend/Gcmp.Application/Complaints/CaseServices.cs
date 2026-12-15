using System.Globalization;
using System.Security.Cryptography;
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
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Complaints;

/// <summary>Workflow actions and case notes on an accessible case.</summary>
public sealed class CaseService(
    ITenantDbContext db, IUserContextAccessor users, CaseAccessService access, ITenantConfigurationProvider configs,
    LabelsFactory labelsFactory, WorkflowEngine engine, IdempotencyService idempotency, IClock clock)
{
    public async Task ExecuteActionAsync(Guid id, string actionCode, WorkflowActionRequest request, string? idempotencyKey, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var operation = $"workflow:{id}:{actionCode}";
        if (!string.IsNullOrWhiteSpace(idempotencyKey) &&
            await db.IdempotencyRecords.AnyAsync(r => r.Key == idempotencyKey && r.Operation == operation, ct)) return;

        var complaint = await access.GetAccessibleAsync(u, id, ct, track: true);
        var config = await configs.GetVersionAsync(complaint.ConfigurationVersionId, ct);
        var labels = labelsFactory.For(config);
        await using var tx = await db.BeginTransactionAsync(ct);
        await engine.ExecuteAsync(complaint, actionCode, request, u, config, labels, ct);
        idempotency.Record(idempotencyKey, operation, u.UserId, null);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("workflow.stale", labels.Message("workflowStale"));
        }
        await tx.CommitAsync(ct);
    }

    public async Task<List<CaseNoteDto>> NotesAsync(Guid id, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        await access.GetAccessibleAsync(u, id, ct);
        var internalAllowed = u.Has("cases.notes.internal");
        return await db.CaseNotes.AsNoTracking().Where(n => n.ComplaintId == id && (internalAllowed || !n.IsInternal))
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new CaseNoteDto(n.Id, n.Body, n.IsInternal, n.AuthorName, n.CreatedAt)).ToListAsync(ct);
    }

    public async Task<CaseNoteDto> AddNoteAsync(Guid id, NoteRequest request, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("cases.notes");
        if (request.IsInternal) u.Require("cases.notes.internal");
        await access.GetAccessibleAsync(u, id, ct);
        var labels = labelsFactory.For(u.Config);
        var body = FieldValidator.Sanitize(request.Body ?? "", multiline: true);
        if (body.Length == 0) throw new ValidationFailedException([labels.Error("body", "required")]);
        if (body.Length > 5000) throw new ValidationFailedException([labels.Error("body", "maxLength", new Dictionary<string, object?> { ["max"] = 5000 })]);
        var note = new CaseNote { ComplaintId = id, Body = body, IsInternal = request.IsInternal, AuthorUserId = u.UserId, AuthorName = u.FullName, CreatedAt = clock.UtcNow };
        db.CaseNotes.Add(note);
        await db.SaveChangesAsync(ct);
        return new CaseNoteDto(note.Id, note.Body, note.IsInternal, note.AuthorName, note.CreatedAt);
    }
}

/// <summary>
/// Digital evidence: allow-listed types verified by content signature (not just extension), size limits,
/// SHA-256 fingerprint at upload, immutable originals in tenant-namespaced storage, integrity
/// verification and an access log on every retrieval.
/// </summary>
public sealed class EvidenceService(
    ITenantContext tenant, ITenantDbContext db, IUserContextAccessor users, CaseAccessService access,
    ITenantConfigurationProvider configs, LabelsFactory labelsFactory, IFileStorage storage, PlatformConfiguration platform,
    AuditService audit, IEvidenceWatermarker watermarker, IClock clock)
{
    public async Task<List<EvidenceItemDto>> ListAsync(Guid complaintId, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("evidence.view");
        await access.GetAccessibleAsync(u, complaintId, ct);
        var l = labelsFactory.For(u.Config);
        var items = await db.Evidence.AsNoTracking().Where(e => e.ComplaintId == complaintId).OrderBy(e => e.UploadedAt).ToListAsync(ct);
        return items.Select(e => Map(e, l)).ToList();
    }

    public async Task<EvidenceItemDto> UploadAsStaffAsync(Guid complaintId, UploadedFile file, string? evidenceType, string? description, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("evidence.upload");
        var complaint = await access.GetAccessibleAsync(u, complaintId, ct);
        var config = await configs.GetVersionAsync(complaint.ConfigurationVersionId, ct);
        if (config.Workflow(complaint.WorkflowCode)?.Stage(complaint.StageCode)?.Final == true)
            throw new BusinessRuleException("evidence.closed", "Evidence cannot be added to a closed case.");
        return await StoreAsync(complaint, file, evidenceType, description, u.UserId, u.FullName, ct);
    }

    public async Task<EvidenceItemDto> StoreAsync(Complaint complaint, UploadedFile file, string? evidenceType, string? description,
        Guid? userId, string userName, CancellationToken ct)
    {
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        if (!config.IsModuleEnabled("evidence")) throw new NotFoundException();
        var l = labelsFactory.For(config);
        var policy = platform.Security.Uploads;
        var errors = new List<FieldError>();
        if (config.ListItem("evidence-type", evidenceType) is not { Active: true }) errors.Add(l.Error("evidenceType", string.IsNullOrEmpty(evidenceType) ? "required" : "invalidOption"));
        var desc = description is null ? null : FieldValidator.Sanitize(description, multiline: true);
        if (desc is { Length: > 1000 }) errors.Add(l.Error("description", "maxLength", new Dictionary<string, object?> { ["max"] = 1000 }));

        var safeName = SafeFileName(file.FileName);
        var extension = Path.GetExtension(safeName).ToLowerInvariant();
        var type = policy.AllowedTypes.FirstOrDefault(t => t.Extension == extension);
        if (type is null) errors.Add(l.Error("file", "invalidFile"));
        else if (file.Length <= 0 || file.Length > policy.MaxFileSizeMb * 1024L * 1024L)
            errors.Add(l.Error("file", "fileTooLarge", new Dictionary<string, object?> { ["max"] = policy.MaxFileSizeMb }));
        if (errors.Count > 0) throw new ValidationFailedException(errors, l.Message("validationFailed"));

        await using var buffer = new MemoryStream();
        await using (var source = file.OpenReadStream()) await source.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        if (!MatchesSignature(bytes, type!))
            throw new ValidationFailedException([l.Error("file", "fileContent")], l.Message("validationFailed"));

        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        buffer.Position = 0;
        var path = await storage.SaveAsync(tenant.TenantId!, "evidence", buffer, extension, ct);
        var now = clock.UtcNow;
        var item = new EvidenceItem
        {
            ComplaintId = complaint.Id, EvidenceTypeCode = evidenceType!, FileName = safeName, ContentType = type!.ContentType,
            SizeBytes = bytes.LongLength, Sha256 = hash, StoragePath = path, Description = string.IsNullOrWhiteSpace(desc) ? null : desc,
            UploadedByUserId = userId, UploadedByName = userName, UploadedAt = now
        };
        db.Evidence.Add(item);
        db.CaseEvents.Add(new CaseEvent
        {
            ComplaintId = complaint.Id, Kind = CaseEventKind.Evidence, ActionCode = "evidence", ActorUserId = userId, ActorName = userName,
            OccurredAt = now, Remarks = $"{safeName} ({l.ListItem("evidence-type", evidenceType)?.Label})"
        });
        audit.Record("evidence.uploaded", "Evidence", item.Id.ToString(), new { complaint.ReferenceNumber, safeName, hash }, userId, userName);
        await db.SaveChangesAsync(ct);
        return Map(item, l);
    }

    public async Task<(Stream Content, string ContentType, string FileName)> OpenAsync(Guid evidenceId, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("evidence.view");
        var item = await db.Evidence.AsNoTracking().FirstOrDefaultAsync(e => e.Id == evidenceId, ct) ?? throw new NotFoundException();
        await access.GetAccessibleAsync(u, item.ComplaintId, ct);
        if (item.PurgedAt is not null) throw new BusinessRuleException("evidence.purged", labelsFactory.For(u.Config).Message("evidence.purged"));

        await using var stream = await storage.OpenReadAsync(item.StoragePath, ct);
        var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        var verified = Convert.ToHexString(SHA256.HashData(copy.ToArray())).ToLowerInvariant() == item.Sha256;
        db.EvidenceAccessLogs.Add(new EvidenceAccessLog
        {
            EvidenceId = item.Id, UserId = u.UserId, UserName = u.FullName, Action = "download", OccurredAt = clock.UtcNow, HashVerified = verified
        });
        if (!verified) audit.Record("evidence.integrity-failure", "Evidence", item.Id.ToString());
        await db.SaveChangesAsync(ct);
        if (!verified) throw new ConflictException("evidence.integrity", "The stored file failed its integrity check and cannot be served. The incident has been recorded.");
        copy.Position = 0;
        return (copy, item.ContentType, item.FileName);
    }

    /// <summary>
    /// A watermarked working copy (PDF) naming the case, the person and the time, for sharing or printing. The original stays
    /// sealed; its integrity is checked first and the copy is recorded in the evidence access log.
    /// </summary>
    public async Task<(Stream Content, string FileName)> CopyAsync(Guid evidenceId, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("evidence.view");
        var l = labelsFactory.For(u.Config);
        var item = await db.Evidence.AsNoTracking().FirstOrDefaultAsync(e => e.Id == evidenceId, ct) ?? throw new NotFoundException();
        var complaint = await access.GetAccessibleAsync(u, item.ComplaintId, ct);
        if (item.PurgedAt is not null) throw new BusinessRuleException("evidence.purged", l.Message("evidence.purged"));
        if (!watermarker.Supports(item.ContentType)) throw new BusinessRuleException("evidence.copyUnsupported", l.Message("evidence.copyUnsupported"));

        byte[] bytes;
        await using (var stream = await storage.OpenReadAsync(item.StoragePath, ct))
        await using (var buffer = new MemoryStream())
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        var verified = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() == item.Sha256;
        var now = clock.UtcNow;
        db.EvidenceAccessLogs.Add(new EvidenceAccessLog { EvidenceId = item.Id, UserId = u.UserId, UserName = u.FullName, Action = "copy", OccurredAt = now, HashVerified = verified });
        if (!verified)
        {
            audit.Record("evidence.integrity-failure", "Evidence", item.Id.ToString());
            await db.SaveChangesAsync(ct);
            throw new ConflictException("evidence.integrity", "The stored file failed its integrity check and cannot be served. The incident has been recorded.");
        }
        byte[] copy;
        try
        {
            copy = watermarker.Watermark(bytes, item.ContentType,
                $"{complaint.ReferenceNumber} · {u.FullName} · {DateText.Format(now, u.Config.Tenant.Timezone, "gregory", "en", includeTime: true)}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new BusinessRuleException("evidence.copyFailed", l.Message("evidence.copyFailed"));
        }
        audit.Record("evidence.copied", "Evidence", item.Id.ToString(), new { complaint.ReferenceNumber, item.FileName });
        await db.SaveChangesAsync(ct);
        return (new MemoryStream(copy), $"{Path.GetFileNameWithoutExtension(item.FileName)}-copy.pdf");
    }

    private static EvidenceItemDto Map(EvidenceItem e, Labels l) =>
        new(e.Id, e.FileName, e.ContentType, e.SizeBytes, l.ListItem("evidence-type", e.EvidenceTypeCode)!, e.Description, e.Sha256, e.UploadedByName, e.UploadedAt,
            e.PurgedAt, e.PurgedAt is null && e.ContentType is "application/pdf" or "image/jpeg" or "image/png");

    public static bool MatchesSignature(byte[] bytes, AllowedFileType type)
    {
        if (type.Signatures.Count == 0) return true;
        foreach (var signature in type.Signatures)
        {
            var offset = 0;
            var hex = signature;
            if (signature.StartsWith('@'))
            {
                var parts = signature[1..].Split(':');
                offset = int.Parse(parts[0], CultureInfo.InvariantCulture);
                hex = parts[1];
            }
            var expected = Convert.FromHexString(hex);
            if (bytes.Length >= offset + expected.Length && bytes.AsSpan(offset, expected.Length).SequenceEqual(expected)) return true;
        }
        return false;
    }

    public static string SafeFileName(string name)
    {
        var fileName = Path.GetFileName(name.Replace('\\', '/'));
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(fileName.Where(ch => !invalid.Contains(ch) && !char.IsControl(ch)).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = "file";
        return cleaned.Length > 150 ? cleaned[^150..] : cleaned;
    }
}

/// <summary>Public tracking with reference number + secret tracking code, and responses to information requests.</summary>
public sealed class PublicTrackingService(
    ITenantContext tenant, ITenantDbContext db, ITenantConfigurationProvider configs, LabelsFactory labelsFactory,
    EvidenceService evidence, ITokenService tokens, AuditService audit, NotificationDispatcher notifications, IClock clock)
{
    public async Task<PublicTrackingResult> TrackAsync(TrackingRequest request, CancellationToken ct)
    {
        var (complaint, _) = await FindAsync(request.ReferenceNumber, request.TrackingCode, ct);
        return await BuildAsync(complaint, ct);
    }

    public async Task<PublicTrackingResult> RespondAsync(RespondRequest request, CancellationToken ct)
    {
        var (complaint, config) = await FindAsync(request.ReferenceNumber, request.TrackingCode, ct, track: true);
        return await RespondToAsync(complaint, config, request.Message, ct);
    }

    /// <summary>The public view of a complaint the caller is entitled to (signed-in citizen).</summary>
    public Task<PublicTrackingResult> ViewAsync(Complaint complaint, CancellationToken ct) => BuildAsync(complaint, ct);

    /// <summary>Records the complainant's answer to an information request (tracking page or citizen account).</summary>
    public async Task<PublicTrackingResult> RespondToAsync(Complaint complaint, TenantConfiguration config, string? responseMessage, CancellationToken ct)
    {
        var request = new RespondRequest(complaint.ReferenceNumber, null, responseMessage);
        var l = labelsFactory.For(config);
        var wf = config.Workflow(complaint.WorkflowCode)!;
        var stage = wf.Stage(complaint.StageCode);
        var transition = wf.Transitions.FirstOrDefault(t => t.ComplainantResponse && t.From.Contains(complaint.StageCode));
        if (stage?.WaitingOn != "complainant" || transition is null)
            throw new BusinessRuleException("tracking.noRequest", "There is no pending request for information on this complaint.");
        var message = FieldValidator.Sanitize(request.Message ?? "", multiline: true);
        if (message.Length < 5) throw new ValidationFailedException([l.Error("message", message.Length == 0 ? "required" : "minLength", new Dictionary<string, object?> { ["min"] = 5 })]);
        if (message.Length > 3000) throw new ValidationFailedException([l.Error("message", "maxLength", new Dictionary<string, object?> { ["max"] = 3000 })]);

        var now = clock.UtcNow;
        var toCode = transition.To == TransitionDef.PreviousStage ? complaint.PreviousStageCode ?? wf.InitialStage : transition.To;
        var toStage = wf.Stage(toCode)!;
        foreach (var task in await db.Tasks.Where(t => t.ComplaintId == complaint.Id && t.State == TaskState.Open).ToListAsync(ct))
        {
            task.State = TaskState.Completed;
            task.CompletedAt = now;
        }
        var fromStage = complaint.StageCode;
        complaint.PreviousStageCode = fromStage;
        complaint.StageCode = toCode;
        complaint.StatusCode = toStage.Status;
        complaint.StageEnteredAt = now;
        complaint.RequestedInformation = null;
        var newTask = StageTasks.Create(complaint, toStage, config, now);
        if (newTask is not null) db.Tasks.Add(newTask);
        complaint.DueAt = newTask?.DueAt;
        complaint.LastUpdatedAt = now;
        complaint.ConcurrencyStamp = Guid.NewGuid();
        db.CaseEvents.Add(new CaseEvent
        {
            ComplaintId = complaint.Id, Kind = CaseEventKind.Transition, ActionCode = "complainant-response", FromStage = fromStage, ToStage = toCode,
            ActorName = l.Message("complainantActor"), OccurredAt = now, Remarks = message, IsPublic = true
        });
        audit.Record("complaint.complainant-response", "Complaint", complaint.Id.ToString(), null, null, "public");
        foreach (var eventCode in transition.Notify.Distinct())
            await notifications.RaiseAsync(eventCode, complaint, config, new NotificationContext { Remarks = message }, ct);
        await db.SaveChangesAsync(ct);
        return await BuildAsync(complaint, ct);
    }

    public async Task<EvidenceItemDto> UploadAsync(string referenceNumber, string? uploadToken, UploadedFile file, string? evidenceType, string? description, CancellationToken ct)
    {
        var complaintId = uploadToken is null ? null : tokens.ValidateUploadToken(tenant.TenantId!, uploadToken, clock.UtcNow);
        var complaint = complaintId is null ? null
            : await db.Complaints.Include(c => c.Complainant).FirstOrDefaultAsync(c => c.Id == complaintId && c.ReferenceNumber == referenceNumber, ct);
        if (complaint is null) throw new ForbiddenException("The upload link has expired. Please contact the institution to add documents.", "upload.expired");
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var count = await db.Evidence.CountAsync(e => e.ComplaintId == complaint.Id, ct);
        if (count >= 10) throw new BusinessRuleException("upload.limit", "The maximum number of files has been reached.");
        var name = complaint.Confidentiality == Confidentiality.Anonymous ? labelsFactory.For(config).Message("anonymous") : complaint.Complainant?.FullName ?? "";
        return await evidence.StoreAsync(complaint, file, evidenceType, description, null, name, ct);
    }

    private async Task<(Complaint, TenantConfiguration)> FindAsync(string? reference, string? code, CancellationToken ct, bool track = false)
    {
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var l = labelsFactory.For(config);
        if (!config.Feature("publicTracking")) throw new NotFoundException();
        var notFound = new NotFoundException(l.Message("trackingNotFound"));
        if (string.IsNullOrWhiteSpace(reference) || string.IsNullOrWhiteSpace(code)) throw notFound;
        var q = db.Complaints.Include(c => c.Complainant).Where(c => c.ReferenceNumber == reference.Trim().ToUpperInvariant());
        var complaint = await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        var expected = complaint is null ? "0000" : complaint.TrackingCodeHash;
        var actual = ComplaintSubmissionService.HashTrackingCode(tenant.TenantId!, reference.Trim().ToUpperInvariant(), code);
        if (complaint is null || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expected.PadLeft(64, '0')), Convert.FromHexString(actual)))
            throw notFound;
        return (complaint, await configs.GetVersionAsync(complaint.ConfigurationVersionId, ct));
    }

    private async Task<PublicTrackingResult> BuildAsync(Complaint c, CancellationToken ct)
    {
        var config = await configs.GetVersionAsync(c.ConfigurationVersionId, ct);
        var l = labelsFactory.For(config);
        var wf = config.Workflow(c.WorkflowCode);
        var stage = wf?.Stage(c.StageCode);
        var events = await db.CaseEvents.AsNoTracking().Where(e => e.ComplaintId == c.Id && e.IsPublic).OrderBy(e => e.OccurredAt).ToListAsync(ct);
        var decision = await db.Decisions.AsNoTracking().Where(d => d.ComplaintId == c.Id).OrderByDescending(d => d.DecidedAt).FirstOrDefaultAsync(ct);
        return new PublicTrackingResult(
            c.ReferenceNumber, l.Status(c.StatusCode), stage is null ? c.StageCode : l.T(stage.Name), l.Category(c.CategoryCode).Label,
            c.SubmittedAt, c.LastUpdatedAt, stage?.WaitingOn == "complainant", stage?.WaitingOn == "complainant" ? c.RequestedInformation : null,
            events.Select(e => new TimelinePoint(e.OccurredAt,
                e.ActionCode is "submission" or "complainant-response" ? l.Message($"event.{e.ActionCode}")
                : e.ToStage is not null && wf?.Stage(e.ToStage) is { } st ? l.Status(st.Status).Label : e.ActionCode ?? "")).ToList(),
            decision is null ? null : new PublicDecisionDto(decision.Number, l.ListItem("decision-type", decision.TypeCode)?.Label ?? decision.TypeCode, decision.DecidedAt));
    }
}
