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
using Microsoft.Extensions.Options;

namespace Gcmp.Application.Documents;

public sealed record DocumentTemplateOption(string Code, string Name, string Type, bool Available);
public sealed record IssuedDocumentDto(Guid Id, string TemplateCode, string Title, string Language, string VerificationCode, string VerificationUrl,
    string Sha256, long SizeBytes, string IssuedByName, DateTimeOffset IssuedAt, DateTimeOffset? RevokedAt, string? RevokedBy, string? RevokedReason, bool FileAvailable);
public sealed record ComplaintDocuments(List<DocumentTemplateOption> Templates, List<IssuedDocumentDto> Issued, bool CanIssue);
public sealed record IssueDocumentRequest(string? TemplateCode, string? Language);
public sealed record RevokeDocumentRequest(string? Reason);
public sealed record DocumentVerification(bool Found, bool Valid, string? Title, string? ReferenceNumber, string? Institution, DateTimeOffset? IssuedAt,
    DateTimeOffset? RevokedAt, string? RevokedReason, string? Sha256);

/// <summary>
/// Letters and receipts from document-templates.json, rendered as PDF with the tenant's wording and placeholders. Each
/// issued document is stored unchanged, fingerprinted (SHA-256) and carries a verification code that the public can check
/// (QR code on the document). Revoked documents verify as revoked.
/// </summary>
public sealed class DocumentService(
    ITenantContext tenant, ITenantDbContext db, IUserContextAccessor users, CaseAccessService access, ITenantConfigurationProvider configs,
    LabelsFactory labelsFactory, IDocumentRenderer renderer, IQrCodeRenderer qr, IFileStorage storage, AuditService audit,
    IOptions<AppOptions> options, IClock clock)
{
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public async Task<ComplaintDocuments> ListAsync(Guid complaintId, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("complaints.view");
        var complaint = await access.GetAccessibleAsync(u, complaintId, ct);
        var config = await configs.GetVersionAsync(complaint.ConfigurationVersionId, ct);
        var labels = labelsFactory.For(config);
        var hasDecision = await db.Decisions.AnyAsync(d => d.ComplaintId == complaintId, ct);
        var templates = config.IsModuleEnabled("documents")
            ? config.DocumentTemplates.Templates.Select(t => new DocumentTemplateOption(t.Code, labels.T(t.Name), t.Type, Available(t, hasDecision, complaint))).ToList()
            : [];
        var issued = await db.IssuedDocuments.AsNoTracking().Where(d => d.ComplaintId == complaintId).OrderByDescending(d => d.IssuedAt).ToListAsync(ct);
        return new ComplaintDocuments(templates, issued.Select(Map).ToList(), u.Has("documents.issue") && config.IsModuleEnabled("documents") && complaint.DisposedAt is null);
    }

    private static bool Available(DocumentTemplateDef t, bool hasDecision, Complaint c) =>
        c.DisposedAt is null && (t.Type != "decision" || hasDecision);

    public async Task<IssuedDocumentDto> IssueAsync(Guid complaintId, IssueDocumentRequest request, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("documents.issue");
        var complaint = await access.GetAccessibleAsync(u, complaintId, ct);
        complaint.Complainant ??= complaint.ComplainantId is { } cid ? await db.Complainants.AsNoTracking().FirstOrDefaultAsync(cp => cp.Id == cid, ct) : null;
        var config = await configs.GetVersionAsync(complaint.ConfigurationVersionId, ct);
        var labels = labelsFactory.For(config);
        if (!config.IsModuleEnabled("documents")) throw new NotFoundException();
        var template = config.DocumentTemplates.Templates.FirstOrDefault(t => t.Code == request.TemplateCode);
        var decision = await db.Decisions.AsNoTracking().Where(d => d.ComplaintId == complaintId).OrderByDescending(d => d.DecidedAt).FirstOrDefaultAsync(ct);
        if (template is null || !Available(template, decision is not null, complaint))
            throw new ValidationFailedException([new FieldError("templateCode", "invalidOption", labels.Message("document.templateUnknown"))]);

        var doc = await IssueForAsync(complaint, template, config, decision, u.UserId, u.FullName, request.Language, ct);
        await db.SaveChangesAsync(ct);
        return Map(doc);
    }

    /// <summary>
    /// Renders and stores a document for a case on behalf of an actor (a user, or the system at submission or as the effect
    /// of a workflow action). The caller saves the unit of work. The complainant's preferred language is used unless given.
    /// </summary>
    public async Task<IssuedDocument> IssueForAsync(Complaint complaint, DocumentTemplateDef template, TenantConfiguration config, Decision? decision,
        Guid? actorId, string actorName, string? requestedLanguage, CancellationToken ct)
    {
        var language = new[] { requestedLanguage, complaint.Complainant?.PreferredLanguage, config.Tenant.DefaultLanguage }
            .First(l => l is not null && config.Tenant.SupportedLanguages.Contains(l))!;
        var docLabels = labelsFactory.For(config, language);
        var values = PlaceholderValues.Build(config, docLabels, complaint, new NotificationContext { Decision = decision }, options.Value.PublicBaseUrl);
        string Text(LocalizedText? t) => t is null ? "" : TemplateRenderer.Render(docLabels.T(t), values);

        var code = NewCode();
        var url = $"{options.Value.PublicBaseUrl.TrimEnd('/')}/verify/{code}?tenant={tenant.TenantId}";
        var now = clock.UtcNow;
        var title = Text(template.Title);
        var verificationText = $"{docLabels.Message("document.verifyAt")} {url}  ·  {code}";
        var pdf = renderer.Render(new DocumentRenderModel(
            docLabels.T(config.Tenant.Name), title, template.Sections.Select(s => (Text(s.Heading), Text(s.Body))).ToList(),
            template.Signature is null ? null : Text(template.Signature.Label), template.Footer is null ? null : Text(template.Footer), template.PageNumbers,
            template.QrVerification ? qr.Png(url, 4) : null, verificationText,
            $"{DateText.Format(now, config.Tenant.Timezone, config.Tenant.Calendar, language, includeTime: true)} · {complaint.ReferenceNumber}",
            config.Branding.Colors.Primary, language));

        var path = await storage.SaveAsync(tenant.TenantId!, "documents", new MemoryStream(pdf), ".pdf", ct);
        var doc = new IssuedDocument
        {
            ComplaintId = complaint.Id, TemplateCode = template.Code, Title = title, Language = language, VerificationCode = code,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(pdf)), StoragePath = path, SizeBytes = pdf.LongLength,
            IssuedByUserId = actorId, IssuedByName = actorName, IssuedAt = now
        };
        db.IssuedDocuments.Add(doc);
        db.CaseEvents.Add(new CaseEvent
        {
            ComplaintId = complaint.Id, Kind = CaseEventKind.System, ActionCode = "document.issued", ActorUserId = actorId, ActorName = actorName,
            OccurredAt = now, Remarks = $"{title} ({code})", IsPublic = true
        });
        audit.Record("document.issued", "IssuedDocument", doc.Id.ToString(), new { complaint.ReferenceNumber, templateCode = template.Code, verificationCode = code, doc.Sha256 },
            actorId, actorName);
        return doc;
    }

    /// <summary>Documents the complainant may download from the tracking page: issued, not revoked, file still kept.</summary>
    public async Task<List<IssuedDocument>> PublicDocumentsAsync(Guid complaintId, CancellationToken ct) =>
        await db.IssuedDocuments.AsNoTracking()
            .Where(d => d.ComplaintId == complaintId && d.RevokedAt == null && d.StoragePath != "")
            .OrderBy(d => d.IssuedAt).ToListAsync(ct);

    /// <summary>The latest valid decision letter of a case (template type "decision"), if one was issued.</summary>
    public async Task<IssuedDocument?> LatestDecisionLetterAsync(Guid complaintId, TenantConfiguration config, CancellationToken ct)
    {
        var codes = config.DocumentTemplates.Templates.Where(t => t.Type == "decision").Select(t => t.Code).ToList();
        return await db.IssuedDocuments.AsNoTracking()
            .Where(d => d.ComplaintId == complaintId && d.RevokedAt == null && d.StoragePath != "" && codes.Contains(d.TemplateCode))
            .OrderByDescending(d => d.IssuedAt).FirstOrDefaultAsync(ct);
    }

    /// <summary>Opens a document for the complainant (already authenticated by reference number and tracking code).</summary>
    public async Task<(Stream Content, string FileName)> OpenForComplainantAsync(Guid complaintId, Guid documentId, CancellationToken ct)
    {
        var doc = await db.IssuedDocuments.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ComplaintId == complaintId && d.RevokedAt == null && d.StoragePath != "", ct)
            ?? throw new NotFoundException();
        audit.Record("document.downloaded", "IssuedDocument", doc.Id.ToString(), new { doc.VerificationCode, by = "complainant" }, null, "public");
        await db.SaveChangesAsync(ct);
        return (await storage.OpenReadAsync(doc.StoragePath, ct), $"{doc.TemplateCode}-{doc.VerificationCode}.pdf");
    }

    public async Task<(Stream Content, string FileName)> OpenAsync(Guid complaintId, Guid documentId, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("complaints.view");
        await access.GetAccessibleAsync(u, complaintId, ct);
        var doc = await db.IssuedDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == documentId && d.ComplaintId == complaintId, ct) ?? throw new NotFoundException();
        if (doc.StoragePath.Length == 0) throw new NotFoundException();
        audit.Record("document.downloaded", "IssuedDocument", doc.Id.ToString(), new { doc.VerificationCode });
        await db.SaveChangesAsync(ct);
        return (await storage.OpenReadAsync(doc.StoragePath, ct), $"{doc.TemplateCode}-{doc.VerificationCode}.pdf");
    }

    public async Task<IssuedDocumentDto> RevokeAsync(Guid complaintId, Guid documentId, RevokeDocumentRequest request, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("documents.issue");
        await access.GetAccessibleAsync(u, complaintId, ct);
        var labels = labelsFactory.For(u.Config);
        var doc = await db.IssuedDocuments.FirstOrDefaultAsync(d => d.Id == documentId && d.ComplaintId == complaintId, ct) ?? throw new NotFoundException();
        if (doc.RevokedAt is not null) throw new BusinessRuleException("document.revoked", labels.Message("document.revoked"));
        var reason = FieldValidator.Sanitize(request.Reason ?? "", multiline: true);
        if (reason.Length < 5 || reason.Length > 500)
            throw new ValidationFailedException([new FieldError("reason", "required", labels.Message("document.reasonRequired"))]);
        var now = clock.UtcNow;
        (doc.RevokedAt, doc.RevokedBy, doc.RevokedReason) = (now, u.FullName, reason);
        db.CaseEvents.Add(new CaseEvent
        {
            ComplaintId = complaintId, Kind = CaseEventKind.System, ActionCode = "document.revoked", ActorUserId = u.UserId, ActorName = u.FullName,
            OccurredAt = now, Remarks = $"{doc.Title} ({doc.VerificationCode}): {reason}"
        });
        audit.Record("document.revoked", "IssuedDocument", doc.Id.ToString(), new { doc.VerificationCode, reason });
        await db.SaveChangesAsync(ct);
        return Map(doc);
    }

    /// <summary>Public check of a verification code: no personal data, only what the holder of the document already sees.</summary>
    public async Task<DocumentVerification> VerifyAsync(string code, CancellationToken ct)
    {
        var normalized = (code ?? "").Trim().ToUpperInvariant();
        var doc = normalized.Length is < 8 or > 40 ? null : await db.IssuedDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.VerificationCode == normalized, ct);
        if (doc is null) return new DocumentVerification(false, false, null, null, null, null, null, null, null);
        var reference = await db.Complaints.AsNoTracking().Where(c => c.Id == doc.ComplaintId).Select(c => c.ReferenceNumber).FirstOrDefaultAsync(ct);
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        return new DocumentVerification(true, doc.RevokedAt is null, doc.Title, reference, labelsFactory.For(config).T(config.Tenant.Name), doc.IssuedAt,
            doc.RevokedAt, doc.RevokedReason, doc.Sha256);
    }

    private static string NewCode()
    {
        var chars = Enumerable.Range(0, 12).Select(_ => CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)]).ToArray();
        return $"{new string(chars, 0, 4)}-{new string(chars, 4, 4)}-{new string(chars, 8, 4)}";
    }

    private IssuedDocumentDto Map(IssuedDocument d) => new(d.Id, d.TemplateCode, d.Title, d.Language, d.VerificationCode,
        $"{options.Value.PublicBaseUrl.TrimEnd('/')}/verify/{d.VerificationCode}?tenant={tenant.TenantId}", d.Sha256, d.SizeBytes, d.IssuedByName, d.IssuedAt,
        d.RevokedAt, d.RevokedBy, d.RevokedReason, d.StoragePath.Length > 0);
}
