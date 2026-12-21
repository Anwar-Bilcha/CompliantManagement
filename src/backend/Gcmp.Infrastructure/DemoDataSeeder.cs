using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Complaints;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Workflow;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Rules;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gcmp.Infrastructure;

/// <summary>
/// Development-only sample data. Values are derived generically from the tenant's own configuration (services,
/// categories, fields, option lists, workflows), so the seeder contains no tenant-specific knowledge. Samples go through
/// the portal's submission path: each service's identity modes and contact rule are respected, required document slots
/// receive a small sample PDF staged like an upload, and offices chosen in the form vary between samples, so routed
/// cases reach different offices.
/// </summary>
public sealed class DemoDataSeeder(ITenantScopeFactory scopes, PlatformConfiguration platform, ILogger<DemoDataSeeder> logger)
{
    private const string Sentence = "Sample record created for demonstration and training purposes. ";
    private static readonly string[] FontFamilies = ["Noto Sans", "Noto Sans Ethiopic"];

    public async Task SeedAsync(string tenantId, CancellationToken ct)
    {
        await using var scope = scopes.CreateScope(tenantId);
        var sp = scope.Services;
        var db = sp.GetRequiredService<ITenantDbContext>();
        if (await db.Complaints.AnyAsync(ct)) return;
        var config = await sp.GetRequiredService<ITenantConfigurationProvider>().GetActiveAsync(tenantId, ct);
        var submissions = sp.GetRequiredService<ComplaintSubmissionService>();
        var uploads = sp.GetRequiredService<StagedUploadService>();
        var language = config.LanguageChain(config.Tenant.DefaultLanguage);
        var created = new List<Guid>();
        var n = 0;

        foreach (var category in config.ComplaintCategories.Categories.Where(c => c.Active))
        {
            var type = config.ComplaintType(category.ComplaintType);
            if (type is not { Active: true }) continue;
            var modes = ComplaintFormService.AllowedIdentityModes(type, config);
            if (modes.Count == 0) continue;
            var subcategory = category.Subcategories.FirstOrDefault(s => s.Active && !s.RequiresExplanation)?.Code;
            var form = config.ComplaintCategories.CommonFields.Concat(category.Fields).Where(f => f.Audience is "all" or "public").ToList();

            for (var i = 0; i < 2; i++)
            {
                n++;
                // Every fourth sample uses the most protective identity mode the service offers.
                var mode = n % 4 == 0 && modes.Contains("anonymous") ? "anonymous"
                    : n % 4 == 0 && modes.Contains("confidential") ? "confidential"
                    : modes.Contains("public") ? "public" : modes[0];
                var fields = new Dictionary<string, JsonElement>();
                foreach (var f in form.Where(f => f.Type != "file"))
                    if (await SampleValueAsync(f, config, db, fields, n, ct) is { } v) fields[f.Key] = v;
                object? Facts(string path) => path switch
                {
                    "complaintType" => category.ComplaintType, "category" => category.Code, "subcategory" => subcategory, "confidentiality" => mode,
                    _ when path.StartsWith("fields.", StringComparison.Ordinal) && fields.TryGetValue(path[7..], out var value) => RuleEngine.Normalize(value),
                    _ => null
                };

                try
                {
                    // Required documents: one sample PDF per required slot, and per required attachment no slot provides.
                    var slots = form.Where(f => f.Type == "file" && f.Required && RuleEngine.Evaluate(f.VisibleWhen, Facts)).ToList();
                    foreach (var slot in slots)
                        fields[slot.Key] = JsonSerializer.SerializeToElement(new[] { await StageSampleAsync(uploads, config, slot.Key, slot.Label, ct) });
                    var attachments = new List<AttachmentInput>();
                    if (type.AdditionalEvidence)
                        foreach (var evidenceType in category.RequiredAttachments.Where(t => slots.All(s => s.EvidenceType != t)))
                            attachments.Add(new AttachmentInput(
                                await StageSampleAsync(uploads, config, evidenceType, config.ListItem("evidence-type", evidenceType)?.Label, ct), evidenceType, null));

                    var result = await submissions.SubmitAsync(new ComplaintSubmission(
                        category.ComplaintType, category.Code, subcategory, mode,
                        type.SubjectMode == "hidden" ? null : $"{LocalizedTextResolver.Resolve(category.Label, language)} #{n}",
                        type.DescriptionMode == "hidden" ? null : string.Concat(Enumerable.Repeat(Sentence, 1 + config.ComplaintCategories.Description.MinLength / Sentence.Length)),
                        fields,
                        mode == "anonymous" ? null : new ComplainantInput($"Sample Complainant {n}", $"+1000000{n:0000}",
                            type.ContactRule is "email" or "phone-and-email" ? $"sample{n}@example.org" : null, config.Tenant.DefaultLanguage),
                        null, attachments), staff: false, idempotencyKey: null, ct);
                    created.Add(result.Id);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Sample complaint for {Category} skipped: {Message}", category.Code, Describe(ex));
                }
            }
        }

        // Advance every second complaint through the first available workflow action, taken by someone responsible for
        // the office the case is with (an action on an office's task is open only to that office).
        var engine = sp.GetRequiredService<WorkflowEngine>();
        var roleSet = await sp.GetRequiredService<IRoleDirectory>().GetAsync(ct);
        var labels = new Labels(config, config.Tenant.DefaultLanguage) { RoleSet = roleSet };
        foreach (var id in created.Where((_, i) => i % 2 == 0))
        {
            db.ClearChanges();
            var complaint = await db.Complaints.Include(c => c.Complainant).FirstAsync(c => c.Id == id, ct);
            var wf = config.Workflow(complaint.WorkflowCode)!;
            var transition = wf.Transitions.FirstOrDefault(t => t.From.Contains(complaint.StageCode) && t.Condition is null && t.Checklist is null && t.Panel is null);
            if (transition is null) continue;
            var candidates = await db.Users.AsNoTracking().Include(u => u.Roles)
                .Where(u => u.IsActive && !u.IsCitizen && u.Roles.Any(r => transition.Roles.Contains(r.RoleCode)))
                .OrderBy(u => u.UserName).ToListAsync(ct);
            var office = complaint.AssignedUnitCode ?? complaint.RoutingUnitCode;
            var user = candidates.FirstOrDefault(u => config.UnitSubtree(u.UnitCode).Contains(office)) ?? candidates.FirstOrDefault();
            if (user is null) continue;
            var roles = user.Roles.Select(r => r.RoleCode).Where(r => roleSet.Active(r) is not null).ToHashSet();
            var ctx = new UserContext
            {
                UserId = user.Id, UserName = user.UserName, FullName = user.FullName, UnitCode = user.UnitCode, Roles = roles,
                Permissions = roleSet.PermissionsFor(roles, platform), UnitSubtree = config.UnitSubtree(user.UnitCode), Config = config, RoleSet = roleSet
            };
            var values = new Dictionary<string, JsonElement>();
            foreach (var f in transition.Fields)
                if (await SampleValueAsync(f, config, db, values, 1, ct) is { } v) values[f.Key] = v;
            try
            {
                await engine.ExecuteAsync(complaint, transition.Code, new WorkflowActionRequest(complaint.StageCode, values, null), ctx, config, labels, ct);
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Sample workflow action {Action} skipped: {Message}", transition.Code, Describe(ex));
            }
        }
        logger.LogInformation("Seeded {Count} sample complaints for {Tenant}.", created.Count, tenantId);
    }

    /// <summary>Validation failures name their fields and error codes, so a configuration the seeder cannot satisfy is easy to find.</summary>
    private static string Describe(Exception ex) =>
        ex is ValidationFailedException v && v.Errors.Count > 0 ? string.Join("; ", v.Errors.Select(e => $"{e.Field}: {e.Code}")) : ex.Message;

    /// <summary><paramref name="n"/> is the sample's number: choices among offices rotate with it.</summary>
    private static async Task<JsonElement?> SampleValueAsync(FieldDef f, TenantConfiguration c, ITenantDbContext db, Dictionary<string, JsonElement> siblings, int n, CancellationToken ct)
    {
        object? value = f.Type switch
        {
            "text" or "textarea" => SampleText(f),
            "number" => SampleNumber(f),
            "date" => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)).ToString("yyyy-MM-dd"),
            "checkbox" => false,
            "email" => "sample@example.org",
            "phone" => "+10000000000",
            "select" or "radio" => await OptionAsync(f, c, db, siblings, n, ct),
            "multiselect" => await OptionAsync(f, c, db, siblings, n, ct) is { } one ? new[] { one } : null,
            _ => null
        };
        return value is null ? null : JsonSerializer.SerializeToElement(value);
    }

    private static string SampleText(FieldDef f)
    {
        if (f.Pattern is not null) return "SAMPLE-001";
        var text = f.Type == "textarea" ? Sentence.Trim() : "Sample";
        while (text.Length < (f.MinLength ?? 0)) text += " " + Sentence.Trim();
        return f.MaxLength is { } max && text.Length > max ? text[..max] : text;
    }

    /// <summary>A plausible middle value (an age, a count) within the field's limits.</summary>
    private static decimal SampleNumber(FieldDef f)
    {
        var value = 35m;
        if (f.Max is { } max && value > max) value = max;
        if (f.Min is { } min && value < min) value = min;
        return value;
    }

    private static async Task<string?> OptionAsync(FieldDef f, TenantConfiguration c, ITenantDbContext db, Dictionary<string, JsonElement> siblings, int n, CancellationToken ct)
    {
        var list = f.Options?.List;
        string? parent = f.Options?.DependsOn is { } dep && siblings.TryGetValue(dep, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        return list switch
        {
            null => null,
            "users" => (await db.Users.Where(u => u.IsActive && (f.Options!.Role == null || u.Roles.Any(r => r.RoleCode == f.Options.Role)))
                .OrderBy(u => u.FullName).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct))?.ToString(),
            // Offices of the types the field offers (e.g. branch offices), taken in turn; otherwise units that take assignments.
            "organization-units" => Rotate(c.Organization.Units
                .Where(u => u.Active && (f.Options!.UnitTypes is { Count: > 0 } types ? types.Contains(u.Type) : u.AssignmentEligible))
                .Select(u => u.Code).ToList(), n),
            _ => c.List(list)?.Items.FirstOrDefault(i => i.Active && !i.RequiresExplanation && (parent is null || i.Parent == parent))?.Code
        };
    }

    private static string? Rotate(List<string> codes, int n) => codes.Count == 0 ? null : codes[(Math.Max(n, 1) - 1) % codes.Count];

    /// <summary>Stages a one-page sample PDF titled with the document's name, as the portal stages an uploaded file.</summary>
    private static async Task<string> StageSampleAsync(StagedUploadService uploads, TenantConfiguration config, string name, LocalizedText? label, CancellationToken ct)
    {
        var title = label is null ? name : LocalizedTextResolver.Resolve(label, config.LanguageChain(config.Tenant.DefaultLanguage));
        var english = label is null ? null : LocalizedTextResolver.Resolve(label, config.LanguageChain("en"));
        var bytes = SamplePdf(title, english == title ? null : english);
        var staged = await uploads.StageAsync(new UploadedFile($"sample-{name}.pdf", bytes.LongLength, () => new MemoryStream(bytes)), null, ct);
        return staged.Token;
    }

    private static byte[] SamplePdf(string title, string? subtitle) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(2, Unit.Centimetre);
        page.DefaultTextStyle(t => t.FontSize(11).FontFamily(FontFamilies));
        page.Content().Column(column =>
        {
            column.Spacing(6);
            column.Item().Text(title).FontSize(16).SemiBold();
            if (subtitle is not null) column.Item().Text(subtitle).FontColor(Colors.Grey.Darken1);
            column.Item().PaddingTop(14).Text(Sentence.Trim());
        });
    })).GeneratePdf();
}
