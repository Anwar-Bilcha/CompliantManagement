using System.Security.Cryptography;
using System.Text;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Complaints;

public sealed record StagedUploadDto(string Token, string FileName, string ContentType, long SizeBytes, DateTimeOffset ExpiresAt);

/// <summary>A file that passed the upload checks, ready to be stored.</summary>
public sealed record InspectedFile(byte[] Bytes, AllowedFileType Type, string SafeName, string Sha256)
{
    public string Extension => Path.GetExtension(SafeName).ToLowerInvariant();
}

public static class UploadPolicies
{
    /// <summary>The upload limits for a tenant: the platform policy, tightened by the tenant's own limits.</summary>
    public static UploadPolicy For(PlatformConfiguration platform, TenantConfiguration config) =>
        platform.Security.Uploads.EffectiveFor(config.Tenant.Uploads);
}

/// <summary>
/// The single place where an uploaded file is checked: allow-listed extension, size limit and content signature (the bytes
/// must really be of the claimed type), with a SHA-256 fingerprint.
/// </summary>
public static class UploadInspector
{
    public static async Task<InspectedFile> InspectAsync(UploadedFile file, UploadPolicy policy, Labels l, CancellationToken ct)
    {
        var safeName = EvidenceService.SafeFileName(file.FileName);
        var extension = Path.GetExtension(safeName).ToLowerInvariant();
        var type = policy.AllowedTypes.FirstOrDefault(t => t.Extension == extension)
                   ?? throw new ValidationFailedException([l.Error("file", "invalidFile")], l.Message("validationFailed"));
        var max = policy.MaxFileSizeMb * 1024L * 1024L;
        if (file.Length <= 0 || file.Length > max) throw TooLarge(policy, l);

        await using var buffer = new MemoryStream();
        await using (var source = file.OpenReadStream()) await source.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        if (bytes.LongLength == 0 || bytes.LongLength > max) throw TooLarge(policy, l);
        if (!EvidenceService.MatchesSignature(bytes, type))
            throw new ValidationFailedException([l.Error("file", "fileContent")], l.Message("validationFailed"));
        return new InspectedFile(bytes, type, safeName, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    private static ValidationFailedException TooLarge(UploadPolicy policy, Labels l) =>
        new([l.Error("file", "fileTooLarge", new Dictionary<string, object?> { ["max"] = policy.MaxFileSizeMb })], l.Message("validationFailed"));
}

/// <summary>
/// Files uploaded while an application is being filled in, before it is submitted. The applicant receives an unguessable
/// token per file (only its hash is stored). Submitting the application claims the tokens and turns the files into evidence
/// in the same unit of work, so a case never exists without the documents it was submitted with. Unclaimed files expire
/// after a day, or with the draft they belong to.
/// </summary>
public sealed class StagedUploadService(
    ITenantContext tenant, ITenantDbContext db, ITenantConfigurationProvider configs, LabelsFactory labelsFactory,
    IFileStorage storage, PlatformConfiguration platform, AuditService audit, IClock clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public async Task<StagedUploadDto> StageAsync(UploadedFile file, Guid? userId, CancellationToken ct)
    {
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        if (!config.IsModuleEnabled("evidence")) throw new NotFoundException();
        var l = labelsFactory.For(config);
        var inspected = await UploadInspector.InspectAsync(file, UploadPolicies.For(platform, config), l, ct);
        var path = await storage.SaveAsync(tenant.TenantId!, "evidence", new MemoryStream(inspected.Bytes), inspected.Extension, ct);
        var token = NewToken();
        var now = clock.UtcNow;
        var staged = new StagedUpload
        {
            TokenHash = Hash(token), FileName = inspected.SafeName, ContentType = inspected.Type.ContentType, SizeBytes = inspected.Bytes.LongLength,
            Sha256 = inspected.Sha256, StoragePath = path, UploadedByUserId = userId, CreatedAt = now, ExpiresAt = now.Add(Lifetime)
        };
        db.StagedUploads.Add(staged);
        await db.SaveChangesAsync(ct);
        return new StagedUploadDto(token, staged.FileName, staged.ContentType, staged.SizeBytes, staged.ExpiresAt);
    }

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Unexpired staged uploads for the given tokens (tracked, so they can be claimed). Unknown tokens are absent.</summary>
    public async Task<Dictionary<string, StagedUpload>> FindAsync(IEnumerable<string> tokens, CancellationToken ct)
    {
        var byHash = tokens.Distinct().ToDictionary(Hash, t => t);
        if (byHash.Count == 0) return [];
        var now = clock.UtcNow;
        var hashes = byHash.Keys.ToList();
        var rows = await db.StagedUploads.Where(s => hashes.Contains(s.TokenHash) && s.ExpiresAt > now).ToListAsync(ct);
        return rows.ToDictionary(r => byHash[r.TokenHash], r => r);
    }

    /// <summary>Turns a staged upload into evidence of the complaint. The stored file is kept; the staging record goes.</summary>
    public EvidenceItem Claim(Complaint complaint, StagedUpload staged, string evidenceType, string? fieldKey, string? description,
        Guid? userId, string userName, DateTimeOffset now)
    {
        var item = new EvidenceItem
        {
            ComplaintId = complaint.Id, EvidenceTypeCode = evidenceType, FieldKey = fieldKey, FileName = staged.FileName, ContentType = staged.ContentType,
            SizeBytes = staged.SizeBytes, Sha256 = staged.Sha256, StoragePath = staged.StoragePath, Description = description,
            UploadedByUserId = userId, UploadedByName = userName, UploadedAt = now
        };
        db.Evidence.Add(item);
        db.StagedUploads.Remove(staged);
        db.CaseEvents.Add(new CaseEvent
        {
            ComplaintId = complaint.Id, Kind = CaseEventKind.Evidence, ActionCode = "evidence", ActorUserId = userId, ActorName = userName,
            OccurredAt = now, Remarks = item.FileName
        });
        audit.Record("evidence.uploaded", "Evidence", item.Id.ToString(), new { complaint.ReferenceNumber, item.FileName, hash = item.Sha256, fieldKey }, userId, userName);
        return item;
    }

    /// <summary>Copies a stored file (an issued letter or another case's evidence) into new evidence of the complaint.</summary>
    public async Task<EvidenceItem> CopyAsync(Complaint complaint, string sourcePath, string fileName, string contentType, string evidenceType, string? fieldKey,
        string? description, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        byte[] bytes;
        await using (var source = await storage.OpenReadAsync(sourcePath, ct))
        await using (var buffer = new MemoryStream())
        {
            await source.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        var path = await storage.SaveAsync(tenant.TenantId!, "evidence", new MemoryStream(bytes), Path.GetExtension(fileName).ToLowerInvariant(), ct);
        var item = new EvidenceItem
        {
            ComplaintId = complaint.Id, EvidenceTypeCode = evidenceType, FieldKey = fieldKey, FileName = EvidenceService.SafeFileName(fileName), ContentType = contentType,
            SizeBytes = bytes.LongLength, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)), StoragePath = path, Description = description,
            UploadedByName = actorName, UploadedAt = now
        };
        db.Evidence.Add(item);
        audit.Record("evidence.copied-from-case", "Evidence", item.Id.ToString(), new { complaint.ReferenceNumber, item.FileName, hash = item.Sha256, fieldKey }, null, actorName);
        return item;
    }

    /// <summary>Keeps a draft's files for as long as the draft is kept.</summary>
    public async Task LinkToDraftAsync(SubmissionDraft draft, IEnumerable<string> tokens, CancellationToken ct)
    {
        foreach (var staged in (await FindAsync(tokens, ct)).Values)
        {
            staged.DraftId = draft.Id;
            staged.ExpiresAt = draft.ExpiresAt;
        }
    }

    /// <summary>Deletes expired staged files and drafts. Safe to run on several instances: each record is deleted once.</summary>
    public async Task<(int Uploads, int Drafts)> CleanupAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var expired = await db.StagedUploads.AsNoTracking().Where(s => s.ExpiresAt <= now).Take(500).ToListAsync(ct);
        var removed = 0;
        foreach (var staged in expired)
        {
            if (await db.StagedUploads.Where(s => s.Id == staged.Id).ExecuteDeleteAsync(ct) != 1) continue;
            await storage.DeleteAsync(staged.StoragePath, ct);
            removed++;
        }
        var drafts = await db.SubmissionDrafts.Where(d => d.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        return (removed, drafts);
    }
}
