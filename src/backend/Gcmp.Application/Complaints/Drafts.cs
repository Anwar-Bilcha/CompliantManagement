using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Common;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Complaints;

/// <summary>
/// "Save as draft" for public applications. A draft is stored on the server with a draft number and a secret resume code
/// (only its hash is kept); the applicant continues on any device with both. Files already uploaded stay with the draft.
/// Drafts are kept for 30 days after the last save, then deleted with their files.
/// </summary>
public sealed class SubmissionDraftService(
    ITenantContext tenant, ITenantDbContext db, ITenantConfigurationProvider configs, LabelsFactory labelsFactory,
    StagedUploadService uploads, OneTimeCodeSender sender, IClock clock)
{
    public const int KeepDays = 30;
    private const int MaxDataBytes = 256 * 1024;
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public async Task<DraftSaveResult> SaveAsync(DraftSaveRequest request, CancellationToken ct)
    {
        var config = await RequireEnabledAsync(ct);
        var l = labelsFactory.For(config);
        var data = request.Data.ValueKind == JsonValueKind.Object ? request.Data.GetRawText() : "{}";
        if (Encoding.UTF8.GetByteCount(data) > MaxDataBytes) throw new ValidationFailedException([l.Error("data", "draft.tooLarge")], l.Message("draft.tooLarge"));
        var type = request.ComplaintType is { } t && config.ComplaintType(t) is { Active: true } ? t : null;
        var now = clock.UtcNow;

        string? newCode = null;
        SubmissionDraft draft;
        if (string.IsNullOrWhiteSpace(request.DraftNumber))
        {
            newCode = Code(9);
            draft = new SubmissionDraft { CreatedAt = now };
            for (var attempt = 0; ; attempt++)
            {
                var number = $"DR-{Code(9)}";
                if (!await db.SubmissionDrafts.AnyAsync(d => d.DraftNumber == number, ct)) { draft.DraftNumber = number; break; }
                if (attempt > 5) throw new InvalidOperationException("Could not allocate a draft number.");
            }
            draft.ResumeCodeHash = Hash(draft.DraftNumber, newCode);
            db.SubmissionDrafts.Add(draft);
        }
        else draft = await FindAsync(request.DraftNumber, request.ResumeCode, l, track: true, ct);

        draft.DataJson = data;
        draft.ComplaintTypeCode = type;
        draft.UpdatedAt = now;
        draft.ExpiresAt = now.AddDays(KeepDays);
        await uploads.LinkToDraftAsync(draft, request.Uploads ?? [], ct);
        await db.SaveChangesAsync(ct);

        var sent = false;
        if (newCode is not null) sent = await SendCodeAsync(config, l, draft, newCode, request.SendToEmail, request.SendToPhone, ct);
        return new DraftSaveResult(draft.DraftNumber, newCode, draft.ExpiresAt, sent);
    }

    public async Task<DraftContent> OpenAsync(DraftReference reference, CancellationToken ct)
    {
        var config = await RequireEnabledAsync(ct);
        var draft = await FindAsync(reference.DraftNumber, reference.ResumeCode, labelsFactory.For(config), track: false, ct);
        using var doc = JsonDocument.Parse(draft.DataJson);
        return new DraftContent(draft.DraftNumber, draft.ComplaintTypeCode, doc.RootElement.Clone(), draft.ExpiresAt);
    }

    public async Task DeleteAsync(DraftReference reference, CancellationToken ct)
    {
        var config = await RequireEnabledAsync(ct);
        var draft = await FindAsync(reference.DraftNumber, reference.ResumeCode, labelsFactory.For(config), track: true, ct);
        db.SubmissionDrafts.Remove(draft);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Removes the draft an application was submitted from (silently ignores an unknown or wrong reference).</summary>
    public async Task ConsumeAsync(DraftReference? reference, CancellationToken ct)
    {
        if (reference?.DraftNumber is not { Length: > 0 } number || reference.ResumeCode is not { Length: > 0 } code) return;
        var draft = await db.SubmissionDrafts.FirstOrDefaultAsync(d => d.DraftNumber == number.Trim().ToUpperInvariant(), ct);
        if (draft is null || !Matches(draft, code)) return;
        db.SubmissionDrafts.Remove(draft);
        await db.SaveChangesAsync(ct);
    }

    private async Task<TenantConfiguration> RequireEnabledAsync(CancellationToken ct)
    {
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        if (!config.IsModuleEnabled("public-portal") || !config.Feature("submissionDrafts")) throw new NotFoundException();
        return config;
    }

    private async Task<SubmissionDraft> FindAsync(string? number, string? code, Labels l, bool track, CancellationToken ct)
    {
        var notFound = new NotFoundException(l.Message("draft.notFound"));
        if (string.IsNullOrWhiteSpace(number) || string.IsNullOrWhiteSpace(code)) throw notFound;
        var normalized = number.Trim().ToUpperInvariant();
        var q = db.SubmissionDrafts.Where(d => d.DraftNumber == normalized && d.ExpiresAt > clock.UtcNow);
        var draft = await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        if (draft is null || !Matches(draft, code)) throw notFound;
        return draft;
    }

    private bool Matches(SubmissionDraft draft, string code) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromHexString(draft.ResumeCodeHash), Convert.FromHexString(Hash(draft.DraftNumber, code)));

    private string Hash(string number, string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{tenant.TenantId}|{number}|{code.Trim().ToUpperInvariant()}")));

    private static string Code(int length)
    {
        Span<char> chars = stackalloc char[length];
        for (var i = 0; i < length; i++) chars[i] = i == 4 ? '-' : Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(chars);
    }

    /// <summary>Sends the draft number and resume code to the applicant, if they asked for it. Delivery problems are not fatal.</summary>
    private async Task<bool> SendCodeAsync(TenantConfiguration config, Labels l, SubmissionDraft draft, string code, string? email, string? phone, CancellationToken ct)
    {
        var institution = l.T(config.Tenant.Name);
        var args = new Dictionary<string, object?>
        {
            ["institution"] = institution, ["number"] = draft.DraftNumber, ["code"] = code,
            ["expires"] = DateText.Format(draft.ExpiresAt, config.Tenant.Timezone, config.Tenant.Calendar, l.Language)
        };
        var sent = false;
        try
        {
            if (email is { Length: > 0 } && FieldValidator.IsEmail(email.Trim()))
            {
                await sender.SendAsync("email", email.Trim(), l.Message("draft.codeEmailSubject"), l.Message("draft.codeEmailBody", args), institution, l.Language, tenant.TenantId, config, ct);
                sent = true;
            }
            if (phone is { Length: > 0 } && FieldValidator.IsPhone(phone.Trim()))
            {
                await sender.SendAsync("sms", phone.Trim().Replace(" ", ""), "", l.Message("draft.codeSms", args), institution, l.Language, tenant.TenantId, config, ct);
                sent = true;
            }
        }
        catch (BusinessRuleException)
        {
            // The draft is saved; the applicant still sees the number and code on screen.
        }
        return sent;
    }
}
