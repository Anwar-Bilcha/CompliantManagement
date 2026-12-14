using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Complaints;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Workflow;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gcmp.Infrastructure;

/// <summary>
/// Development-only sample data. Values are derived generically from the tenant's own configuration
/// (categories, fields, option lists, workflows), so the seeder contains no tenant-specific knowledge.
/// </summary>
public sealed class DemoDataSeeder(ITenantScopeFactory scopes, PlatformConfiguration platform, ILogger<DemoDataSeeder> logger)
{
    private const string Sentence = "Sample record created for demonstration and training purposes. ";

    public async Task SeedAsync(string tenantId, CancellationToken ct)
    {
        await using var scope = scopes.CreateScope(tenantId);
        var sp = scope.Services;
        var db = sp.GetRequiredService<ITenantDbContext>();
        if (await db.Complaints.AnyAsync(ct)) return;
        var config = await sp.GetRequiredService<ITenantConfigurationProvider>().GetActiveAsync(tenantId, ct);
        var submissions = sp.GetRequiredService<ComplaintSubmissionService>();
        var created = new List<Guid>();
        var n = 0;

        foreach (var category in config.ComplaintCategories.Categories.Where(c => c.Active))
            for (var i = 0; i < 2; i++)
            {
                n++;
                var fields = new Dictionary<string, JsonElement>();
                foreach (var f in config.ComplaintCategories.CommonFields.Concat(category.Fields))
                    if (await SampleValueAsync(f, config, db, fields, ct) is { } v) fields[f.Key] = v;
                var anonymous = config.Feature("anonymousSubmission") && n % 4 == 0;
                try
                {
                    var result = await submissions.SubmitAsync(new ComplaintSubmission(
                        category.ComplaintType, category.Code, category.Subcategories.FirstOrDefault(s => s.Active && !s.RequiresExplanation)?.Code,
                        anonymous ? "anonymous" : "public",
                        $"{LocalizedTextResolver.Resolve(category.Label, config.LanguageChain(config.Tenant.DefaultLanguage))} #{n}",
                        string.Concat(Enumerable.Repeat(Sentence, 1 + config.ComplaintCategories.Description.MinLength / Sentence.Length)),
                        fields,
                        anonymous ? null : new ComplainantInput($"Sample Complainant {n}", $"+1000000{n:0000}", null, config.Tenant.DefaultLanguage),
                        null), staff: false, idempotencyKey: null, ct);
                    created.Add(result.Id);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Sample complaint for {Category} skipped: {Message}", category.Code, ex.Message);
                }
            }

        // Advance every second complaint through the first available workflow action.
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
            var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.IsActive && u.Roles.Any(r => transition.Roles.Contains(r.RoleCode)), ct);
            if (user is null) continue;
            var roles = user.Roles.Select(r => r.RoleCode).Where(r => roleSet.Active(r) is not null).ToHashSet();
            var ctx = new UserContext
            {
                UserId = user.Id, UserName = user.UserName, FullName = user.FullName, UnitCode = user.UnitCode, Roles = roles,
                Permissions = roleSet.PermissionsFor(roles, platform), UnitSubtree = config.UnitSubtree(user.UnitCode), Config = config, RoleSet = roleSet
            };
            var values = new Dictionary<string, JsonElement>();
            foreach (var f in transition.Fields)
                if (await SampleValueAsync(f, config, db, values, ct) is { } v) values[f.Key] = v;
            try
            {
                await engine.ExecuteAsync(complaint, transition.Code, new WorkflowActionRequest(complaint.StageCode, values, null), ctx, config, labels, ct);
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Sample workflow action {Action} skipped: {Message}", transition.Code, ex.Message);
            }
        }
        logger.LogInformation("Seeded {Count} sample complaints for {Tenant}.", created.Count, tenantId);
    }

    private static async Task<JsonElement?> SampleValueAsync(FieldDef f, TenantConfiguration c, ITenantDbContext db, Dictionary<string, JsonElement> siblings, CancellationToken ct)
    {
        object? value = f.Type switch
        {
            "text" or "textarea" => SampleText(f),
            "number" => f.Min ?? 1,
            "date" => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)).ToString("yyyy-MM-dd"),
            "checkbox" => false,
            "email" => "sample@example.org",
            "phone" => "+10000000000",
            "select" or "radio" => await OptionAsync(f, c, db, siblings, ct),
            "multiselect" => await OptionAsync(f, c, db, siblings, ct) is { } one ? new[] { one } : null,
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

    private static async Task<string?> OptionAsync(FieldDef f, TenantConfiguration c, ITenantDbContext db, Dictionary<string, JsonElement> siblings, CancellationToken ct)
    {
        var list = f.Options?.List;
        string? parent = f.Options?.DependsOn is { } dep && siblings.TryGetValue(dep, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        return list switch
        {
            null => null,
            "users" => (await db.Users.Where(u => u.IsActive && (f.Options!.Role == null || u.Roles.Any(r => r.RoleCode == f.Options.Role)))
                .OrderBy(u => u.FullName).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct))?.ToString(),
            "organization-units" => c.Organization.Units.FirstOrDefault(u => u.Active && u.AssignmentEligible)?.Code,
            _ => c.List(list)?.Items.FirstOrDefault(i => i.Active && !i.RequiresExplanation && (parent is null || i.Parent == parent))?.Code
        };
    }
}
