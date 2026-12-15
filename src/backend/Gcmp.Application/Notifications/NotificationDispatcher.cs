using Gcmp.Application.Abstractions;
using Gcmp.Application.Localization;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gcmp.Application.Notifications;

public sealed class AppOptions
{
    /// <summary>Public base URL of the web application, used for links in notifications.</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:5173";
}

/// <summary>Context of an event, used to fill placeholders.</summary>
public sealed class NotificationContext
{
    public string? TrackingCode { get; init; }
    public string? Remarks { get; init; }
    public Decision? Decision { get; init; }
    public string? ReferralInstitution { get; init; }
    public Guid? PanelId { get; init; }
    public bool IsTest { get; init; }
}

internal sealed record Recipient(Guid? UserId, string? Phone, string? Email, string? Language, string? Name);

/// <summary>
/// Turns workflow events into notifications using tenant-managed templates. Rendered content is stored
/// with each message, so previously dispatched notifications keep the exact text that was sent.
/// In-app notifications are delivered immediately; SMS/email are queued for the delivery worker.
/// </summary>
public sealed class NotificationDispatcher(ITenantDbContext db, IClock clock, IOptions<AppOptions> options)
{
    public async Task RaiseAsync(string eventCode, Complaint complaint, TenantConfiguration config, NotificationContext context, CancellationToken ct)
    {
        if (!config.IsModuleEnabled("notifications")) return;
        var ev = config.Notifications.Events.FirstOrDefault(e => e.Code == eventCode);
        if (ev is null || !ev.Enabled) return;

        var templates = await db.NotificationTemplates.AsNoTracking()
            .Where(t => t.EventCode == eventCode && t.IsActive).ToListAsync(ct);
        var sent = new HashSet<string>();
        var now = clock.UtcNow;

        foreach (var channel in ev.Channels)
        foreach (var recipientType in ev.Recipients)
        {
            var candidates = templates.Where(t => t.Channel == channel && t.RecipientList.Contains(recipientType)).ToList();
            if (candidates.Count == 0) continue;
            foreach (var r in await ResolveAsync(recipientType, complaint, config, ct))
            {
                var address = channel switch { "sms" => r.Phone, "email" => r.Email, _ => r.UserId?.ToString() };
                if (string.IsNullOrWhiteSpace(address) || !sent.Add($"{channel}:{address}")) continue;
                var template = Choose(candidates, r.Language, config);
                if (template is null) continue;
                var labels = new Labels(config, template.Language);
                var values = PlaceholderValues.Build(config, labels, complaint, context, options.Value.PublicBaseUrl);
                db.NotificationMessages.Add(new NotificationMessage
                {
                    EventCode = eventCode, Channel = channel, TemplateId = template.Id, TemplateVersion = template.CurrentVersion,
                    RecipientUserId = channel == "in-app" ? r.UserId : null,
                    RecipientAddress = channel == "in-app" ? null : address,
                    Language = template.Language,
                    Subject = template.Subject is null ? null : TemplateRenderer.Render(template.Subject, values),
                    Body = TemplateRenderer.Render(template.Body, values),
                    ComplaintId = complaint.Id,
                    Link = channel == "in-app" ? $"/complaints/{complaint.Id}" : null,
                    Status = channel == "in-app" ? DeliveryStatus.Sent : DeliveryStatus.Pending,
                    SentAt = channel == "in-app" ? now : null,
                    NextAttemptAt = channel == "in-app" ? null : now,
                    CreatedAt = now,
                    IsTest = context.IsTest
                });
            }
        }
    }

    /// <summary>
    /// Escalation: sends the event's messages to every holder of a role (e.g. the SLA escalation role), on the channels
    /// configured for the event. When the event is not configured the escalation is still delivered in-app.
    /// </summary>
    public async Task RaiseToRoleAsync(string eventCode, Complaint complaint, TenantConfiguration config, string roleCode, CancellationToken ct)
    {
        if (!config.IsModuleEnabled("notifications")) return;
        var ev = config.Notifications.Events.FirstOrDefault(e => e.Code == eventCode);
        var channels = ev is { Enabled: true } ? ev.Channels : ["in-app"];
        var templates = await db.NotificationTemplates.AsNoTracking().Where(t => t.EventCode == eventCode && t.IsActive).ToListAsync(ct);
        if (templates.Count == 0) return;
        var holders = await UsersAsync(db.Users.Where(u => u.Roles.Any(x => x.RoleCode == roleCode)), ct);
        var now = clock.UtcNow;
        foreach (var channel in channels)
        {
            var candidates = templates.Where(t => t.Channel == channel).ToList();
            if (candidates.Count == 0) continue;
            foreach (var r in holders)
            {
                var address = channel switch { "sms" => r.Phone, "email" => r.Email, _ => r.UserId?.ToString() };
                if (string.IsNullOrWhiteSpace(address)) continue;
                var template = Choose(candidates, r.Language, config);
                if (template is null) continue;
                var values = PlaceholderValues.Build(config, new Labels(config, template.Language), complaint, new NotificationContext(), options.Value.PublicBaseUrl);
                db.NotificationMessages.Add(new NotificationMessage
                {
                    EventCode = eventCode, Channel = channel, TemplateId = template.Id, TemplateVersion = template.CurrentVersion,
                    RecipientUserId = channel == "in-app" ? r.UserId : null, RecipientAddress = channel == "in-app" ? null : address,
                    Language = template.Language,
                    Subject = template.Subject is null ? null : TemplateRenderer.Render(template.Subject, values),
                    Body = TemplateRenderer.Render(template.Body, values),
                    ComplaintId = complaint.Id, Link = channel == "in-app" ? $"/complaints/{complaint.Id}" : null,
                    Status = channel == "in-app" ? DeliveryStatus.Sent : DeliveryStatus.Pending,
                    SentAt = channel == "in-app" ? now : null, NextAttemptAt = channel == "in-app" ? null : now, CreatedAt = now
                });
            }
        }
    }

    private static NotificationTemplate? Choose(List<NotificationTemplate> candidates, string? language, TenantConfiguration config)
    {
        var chain = new List<string?> { language, config.Notifications.FallbackLanguage };
        chain.AddRange(config.LanguageChain(language));
        foreach (var lang in chain.Where(l => l is not null).Distinct())
            if (candidates.FirstOrDefault(t => t.Language == lang) is { } match) return match;
        return null;
    }

    private async Task<List<Recipient>> ResolveAsync(string type, Complaint c, TenantConfiguration config, CancellationToken ct)
    {
        switch (type)
        {
            case "complainant":
                return c.Complainant is { } cp && c.Confidentiality != Confidentiality.Anonymous
                    ? [new Recipient(cp.UserId, cp.Phone, cp.Email, cp.PreferredLanguage, cp.FullName)]
                    : [];
            case "registered-account-holder":
                return c.Complainant?.UserId is { } uid ? await UsersAsync(db.Users.Where(u => u.Id == uid), ct) : [];
            case "assigned-officer":
                return c.AssignedUserId is { } aid ? await UsersAsync(db.Users.Where(u => u.Id == aid), ct) : [];
            case "supervising-officer":
            {
                var unit = config.Unit(c.AssignedUnitCode ?? c.RoutingUnitCode);
                if (unit?.HeadRole is null) return [];
                var role = unit.HeadRole;
                return await UsersAsync(db.Users.Where(u => u.UnitCode == unit.Code && u.Roles.Any(r => r.RoleCode == role)), ct);
            }
            case "responsible-role":
            {
                // Events are raised before the transition is saved: tracked (unsaved) task changes take precedence over the database.
                var stored = await db.Tasks.Where(t => t.ComplaintId == c.Id && t.State == TaskState.Open && t.Kind == "stage").ToListAsync(ct);
                var task = stored.Concat(db.Tasks.Local.Where(t => t.ComplaintId == c.Id && t.Kind == "stage"))
                    .Where(t => t.State == TaskState.Open).Distinct().OrderByDescending(t => t.CreatedAt).FirstOrDefault();
                if (task is null) return [];
                if (task.AssignedUserId is { } tu) return await UsersAsync(db.Users.Where(u => u.Id == tu), ct);
                var role = task.AssignedRoleCode;
                var q = db.Users.Where(u => u.Roles.Any(r => r.RoleCode == role));
                if (task.AssignedUnitCode is not null)
                {
                    var units = config.UnitSubtree(task.AssignedUnitCode).ToList();
                    q = q.Where(u => u.UnitCode != null && units.Contains(u.UnitCode));
                }
                return await UsersAsync(q, ct);
            }
            case "complaint-office":
                return await UsersAsync(db.Users.Where(u => u.UnitCode == c.RoutingUnitCode), ct);
            case "panel-member":
            case "panel-chair":
            {
                var role = type == "panel-chair" ? PanelRole.Chair : PanelRole.Member;
                var panel = db.Panels.Local.Where(p => p.ComplaintId == c.Id).OrderByDescending(p => p.CreatedAt).FirstOrDefault()
                    ?? await db.Panels.AsNoTracking().Include(p => p.Members).Where(p => p.ComplaintId == c.Id)
                        .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync(ct);
                var ids = panel?.Members.Where(m => m.Role == role).Select(m => m.UserId).ToList() ?? [];
                return await UsersAsync(db.Users.Where(u => ids.Contains(u.Id)), ct);
            }
            case "approving-authority":
            {
                var roles = await db.Roles.AsNoTracking().Where(r => r.IsActive && r.Permissions.Any(p => p.PermissionCode == "decisions.approve"))
                    .Select(r => r.Code).ToListAsync(ct);
                return await UsersAsync(db.Users.Where(u => u.Roles.Any(r => roles.Contains(r.RoleCode))), ct);
            }
            case "designated-email":
                return config.Notifications.DesignatedEmail is { } de ? [new Recipient(null, null, de, config.Tenant.DefaultLanguage, null)] : [];
            case "additional-recipient":
                return config.Notifications.AdditionalRecipients.Select(e => new Recipient(null, null, e, config.Tenant.DefaultLanguage, null)).ToList();
            default:
                return [];
        }
    }

    private static async Task<List<Recipient>> UsersAsync(IQueryable<User> users, CancellationToken ct) =>
        await users.Where(u => u.IsActive).AsNoTracking()
            .Select(u => new Recipient(u.Id, u.Phone, u.Email, u.PreferredLanguage, u.FullName)).ToListAsync(ct);
}

public static class PlaceholderValues
{
    public static Dictionary<string, string?> Build(TenantConfiguration c, Labels l, Complaint? complaint, NotificationContext ctx, string baseUrl)
    {
        var tz = c.Tenant.Timezone;
        var cal = c.Tenant.Calendar;
        var lang = l.Language;
        var institution = l.T(c.Tenant.Name);
        var contact = string.Join(" · ", new[] { l.TOrNull(c.Branding.Contact.Address), c.Branding.Contact.Phone, c.Branding.Contact.Email }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        var now = DateTimeOffset.UtcNow;
        var values = new Dictionary<string, string?>
        {
            ["InstitutionName"] = institution,
            ["InstitutionAddress"] = l.TOrNull(c.Branding.Contact.Address),
            ["InstitutionPhone"] = c.Branding.Contact.Phone,
            ["InstitutionEmail"] = c.Branding.Contact.Email,
            ["InstitutionWebsite"] = c.Branding.Contact.Website,
            ["InstitutionContactInformation"] = contact,
            ["InstitutionSignature"] = institution,
            ["CurrentDate"] = DateText.Format(now, tz, cal, lang),
            ["CurrentTime"] = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var z) ? z : TimeZoneInfo.Utc).ToString("HH:mm"),
            ["TrackingCode"] = ctx.TrackingCode,
            ["Remarks"] = ctx.Remarks,
            ["ReferralInstitution"] = ctx.ReferralInstitution
        };
        if (complaint is not null)
        {
            var wf = c.Workflow(complaint.WorkflowCode);
            values["ComplainantName"] = complaint.Complainant?.FullName;
            values["PreferredLanguage"] = complaint.Complainant?.PreferredLanguage;
            values["ReferenceNumber"] = complaint.ReferenceNumber;
            values["ComplaintReference"] = complaint.ReferenceNumber;
            values["ComplaintCategory"] = l.Category(complaint.CategoryCode).Label;
            values["ComplaintStatus"] = l.Status(complaint.StatusCode).Label;
            values["ComplaintSubject"] = complaint.Subject;
            values["SubmissionDate"] = DateText.Format(complaint.SubmittedAt, tz, cal, lang);
            values["Priority"] = l.Priority(complaint.PriorityCode).Label;
            values["AssignedUnitName"] = l.Unit(complaint.AssignedUnitCode ?? complaint.RoutingUnitCode)?.Label;
            values["AssignedOfficerName"] = complaint.AssignedUserName;
            values["NextActionDate"] = DateText.Format(complaint.DueAt, tz, cal, lang);
            values["ResponseDeadline"] = DateText.Format(complaint.DueAt, tz, cal, lang);
            values["CurrentStage"] = wf?.Stage(complaint.StageCode) is { } st ? l.T(st.Name) : complaint.StageCode;
            values["RequiredAction"] = complaint.RequestedInformation;
            values["CaseLink"] = $"{baseUrl.TrimEnd('/')}/complaints/{complaint.Id}";
        }
        if (ctx.Decision is { } d)
        {
            values["DecisionNumber"] = d.Number;
            values["DecisionDate"] = DateText.Format(d.DecidedAt, tz, cal, lang);
            values["DecisionType"] = l.ListItem("decision-type", d.TypeCode)?.Label;
            values["DecisionSummary"] = d.Summary;
            values["DecisionVerificationLink"] = null;
        }
        return values;
    }

    /// <summary>Sample values used by the template preview.</summary>
    public static Dictionary<string, string?> Samples(PlatformConfiguration platform, TenantConfiguration c, Labels l)
    {
        var values = platform.Notifications.AllPlaceholders.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => (string?)g.First().Sample);
        var real = Build(c, l, null, new NotificationContext(), "");
        foreach (var key in new[] { "InstitutionName", "InstitutionAddress", "InstitutionPhone", "InstitutionEmail", "InstitutionWebsite", "InstitutionContactInformation", "InstitutionSignature", "CurrentDate", "CurrentTime" })
            if (!string.IsNullOrWhiteSpace(real[key])) values[key] = real[key];
        return values;
    }
}
