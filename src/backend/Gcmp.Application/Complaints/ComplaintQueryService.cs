using System.Linq.Expressions;
using System.Text.Json;
using Gcmp.Application.Abstractions;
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

public sealed class ComplaintQueryService(
    ITenantDbContext db, IUserContextAccessor users, CaseAccessService access, ITenantConfigurationProvider configs,
    LabelsFactory labelsFactory, IExportService exporter, IClock clock)
{
    public static readonly string[] SortFields = ["referenceNumber", "submittedAt", "category", "status", "priority", "assignedUser", "dueAt", "unit", "lastUpdatedAt"];

    public async Task<PagedResult<ComplaintListItem>> ListAsync(ComplaintListQuery query, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var labels = labelsFactory.For(u.Config);
        var (page, size) = query.Normalize(u.PreferredPageSize ?? u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
        var q = Filter(access.Accessible(u), query, u);
        var total = await q.CountAsync(ct);
        var rows = await Sort(q, query, labels).Skip((page - 1) * size).Take(size).Include(c => c.Complainant).AsNoTracking().ToListAsync(ct);
        return new PagedResult<ComplaintListItem>(await MapAsync(rows, u, ct), page, size, total);
    }

    public async Task<ExportFile> ExportAsync(ComplaintListQuery query, string format, string scope, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("complaints.export");
        var labels = labelsFactory.For(u.Config);
        var q = Sort(Filter(access.Accessible(u), query, u), query, labels);
        if (scope == "page")
        {
            var (page, size) = query.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
            q = q.Skip((page - 1) * size).Take(size);
        }
        else q = q.Take(u.Config.Ui.Listing.MaxExportRows);
        var items = await MapAsync(await q.Include(c => c.Complainant).AsNoTracking().ToListAsync(ct), u, ct);
        var l = labels;
        var tz = u.Config.Tenant.Timezone;
        var cal = u.Config.Tenant.Calendar;
        var columns = new[] { "col.referenceNumber", "col.subject", "col.complaintType", "col.category", "col.status", "col.priority", "col.unit", "col.assignedTo", "col.submittedAt", "col.dueAt", "col.overdue" }
            .Select(k => new ExportColumn(l.Message(k), k is "col.submittedAt" or "col.dueAt" ? "date" : "text")).ToList();
        var rows = items.Select(i => new object?[]
        {
            i.ReferenceNumber, i.Subject, i.ComplaintType.Label, i.Category.Label, i.Status.Label, i.Priority.Label,
            i.AssignedUnit?.Label, i.AssignedUser?.Name, DateText.Format(i.SubmittedAt, tz, cal, l.Language, true),
            DateText.Format(i.DueAt, tz, cal, l.Language), i.IsOverdue ? l.Message("yes") : l.Message("no")
        }).ToList();
        return exporter.Export(ExportBuilder.Document(l, u, l.Message("export.complaints"), columns, rows, clock.UtcNow), format);
    }

    private IQueryable<Complaint> Filter(IQueryable<Complaint> q, ComplaintListQuery f, UserContext u)
    {
        var now = clock.UtcNow;
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var s = f.Search.Trim().ToLower();
            q = q.Where(c => c.ReferenceNumber.ToLower().Contains(s) || c.Subject.ToLower().Contains(s));
        }
        if (!string.IsNullOrWhiteSpace(f.Status)) { var list = f.Status.Split(','); q = q.Where(c => list.Contains(c.StatusCode)); }
        if (!string.IsNullOrWhiteSpace(f.ComplaintType)) q = q.Where(c => c.ComplaintTypeCode == f.ComplaintType);
        if (!string.IsNullOrWhiteSpace(f.Category)) q = q.Where(c => c.CategoryCode == f.Category);
        if (!string.IsNullOrWhiteSpace(f.Priority)) q = q.Where(c => c.PriorityCode == f.Priority);
        if (!string.IsNullOrWhiteSpace(f.Unit))
        {
            var units = u.Config.UnitSubtree(f.Unit).ToList();
            q = q.Where(c => units.Contains(c.RoutingUnitCode) || (c.AssignedUnitCode != null && units.Contains(c.AssignedUnitCode)));
        }
        if (f.AssignedTo == "me") q = q.Where(c => c.AssignedUserId == u.UserId);
        else if (Guid.TryParse(f.AssignedTo, out var assignee)) q = q.Where(c => c.AssignedUserId == assignee);
        if (f.Confidentiality is { } conf && Enum.TryParse<Confidentiality>(conf, true, out var cv)) q = q.Where(c => c.Confidentiality == cv);
        if (f.SubmittedFrom is { } from)
        {
            var fromUtc = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            q = q.Where(c => c.SubmittedAt >= fromUtc);
        }
        if (f.SubmittedTo is { } to)
        {
            var toUtc = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            q = q.Where(c => c.SubmittedAt < toUtc);
        }
        if (f.Overdue == true) q = q.Where(c => c.ClosedAt == null && c.DueAt != null && c.DueAt < now);
        if (f.Open == true) q = q.Where(c => c.ClosedAt == null);
        if (f.Open == false) q = q.Where(c => c.ClosedAt != null);
        return q;
    }

    private static IQueryable<Complaint> Sort(IQueryable<Complaint> q, ListQuery query, Labels l)
    {
        var specs = query.ParseSort(SortFields);
        if (specs.Count == 0) return q.OrderByDescending(c => c.SubmittedAt);
        IOrderedQueryable<Complaint>? ordered = null;
        foreach (var spec in specs)
        {
            ordered = spec.Field switch
            {
                "referenceNumber" => Order(q, ordered, c => c.ReferenceNumber, spec.Descending),
                "submittedAt" => Order(q, ordered, c => c.SubmittedAt, spec.Descending),
                "lastUpdatedAt" => Order(q, ordered, c => c.LastUpdatedAt, spec.Descending),
                "dueAt" => Order(q, ordered, c => c.DueAt, spec.Descending),
                "assignedUser" => Order(q, ordered, c => c.AssignedUserName, spec.Descending),
                "unit" => Order(q, ordered, Rank(c => c.AssignedUnitCode ?? c.RoutingUnitCode, l.Config.Organization.Units.Select(x => (x.Code, l.T(x.Name)))), spec.Descending),
                "category" => Order(q, ordered, Rank(c => c.CategoryCode, l.Config.ComplaintCategories.Categories.Select(x => (x.Code, l.T(x.Label)))), spec.Descending),
                "status" => Order(q, ordered, Rank(c => c.StatusCode, l.Config.Workflows.Statuses.Select(x => (x.Code, l.T(x.Label)))), spec.Descending),
                "priority" => Order(q, ordered, RankBy(c => c.PriorityCode, (l.Config.List("priority")?.Items ?? []).Select(i => (i.Code, i.Rank))), spec.Descending),
                _ => ordered
            };
        }
        return ordered!.ThenByDescending(c => c.SubmittedAt);
    }

    private static IOrderedQueryable<Complaint> Order<TKey>(IQueryable<Complaint> q, IOrderedQueryable<Complaint>? ordered, Expression<Func<Complaint, TKey>> key, bool desc) =>
        ordered is null
            ? desc ? q.OrderByDescending(key) : q.OrderBy(key)
            : desc ? ordered.ThenByDescending(key) : ordered.ThenBy(key);

    /// <summary>Builds a server-side ordering expression that sorts codes by their localized label.</summary>
    private static Expression<Func<Complaint, int>> Rank(Expression<Func<Complaint, string>> code, IEnumerable<(string Code, string Label)> items) =>
        RankBy(code, items.OrderBy(i => i.Label, StringComparer.CurrentCultureIgnoreCase).Select((i, index) => (i.Code, index)));

    private static Expression<Func<Complaint, int>> RankBy(Expression<Func<Complaint, string>> code, IEnumerable<(string Code, int Rank)> ranks)
    {
        Expression body = Expression.Constant(int.MaxValue);
        foreach (var (c, rank) in ranks.Reverse())
            body = Expression.Condition(Expression.Equal(code.Body, Expression.Constant(c)), Expression.Constant(rank), body);
        return Expression.Lambda<Func<Complaint, int>>(body, code.Parameters);
    }

    private async Task<List<ComplaintListItem>> MapAsync(List<Complaint> rows, UserContext u, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var result = new List<ComplaintListItem>(rows.Count);
        var labelCache = new Dictionary<Guid, Labels>();
        foreach (var c in rows)
        {
            if (!labelCache.TryGetValue(c.ConfigurationVersionId, out var l))
                labelCache[c.ConfigurationVersionId] = l = labelsFactory.For(await configs.GetVersionAsync(c.ConfigurationVersionId, ct));
            result.Add(new ComplaintListItem(
                c.Id, c.ReferenceNumber, c.Subject, l.ComplaintType(c.ComplaintTypeCode), l.Category(c.CategoryCode), l.Status(c.StatusCode),
                l.Priority(c.PriorityCode), c.Confidentiality.ToString().ToLowerInvariant(),
                l.Unit(c.AssignedUnitCode ?? c.RoutingUnitCode), c.AssignedUserId is { } id ? new UserRef(id, c.AssignedUserName ?? "") : null,
                c.Confidentiality == Confidentiality.Anonymous || !u.Has("complaints.view.identity") ? null : c.Complainant?.FullName,
                c.SubmittedAt, c.LastUpdatedAt, c.DueAt, c.ClosedAt is null && c.DueAt < now));
        }
        return result;
    }

    // ---- detail ----------------------------------------------------------
    public async Task<ComplaintDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var c = await access.GetAccessibleAsync(u, id, ct);
        var config = await configs.GetVersionAsync(c.ConfigurationVersionId, ct);
        var l = labelsFactory.For(config);
        var wf = config.Workflow(c.WorkflowCode)!;
        var stage = wf.Stage(c.StageCode);
        var task = await db.Tasks.AsNoTracking().Where(t => t.ComplaintId == c.Id && t.State == TaskState.Open && t.Kind == "stage")
            .OrderByDescending(t => t.CreatedAt).FirstOrDefaultAsync(ct);
        var panel = await db.Panels.AsNoTracking().Include(p => p.Members).Where(p => p.ComplaintId == c.Id)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync(ct);
        var decisions = await db.Decisions.AsNoTracking().Where(d => d.ComplaintId == c.Id).OrderBy(d => d.DecidedAt).ToListAsync(ct);
        var now = clock.UtcNow;

        // Actions are evaluated against the user's current roles but the case's pinned workflow definition.
        var ctxForCase = new UserContext
        {
            UserId = u.UserId, UserName = u.UserName, FullName = u.FullName, UnitCode = u.UnitCode, Roles = u.Roles,
            Permissions = u.Permissions, UnitSubtree = u.UnitSubtree, Config = u.Config, RoleSet = u.RoleSet
        };
        var actions = WorkflowEngine.AvailableActions(c, wf, ctxForCase, task, panel).Select(t => new WorkflowActionDefinition(
            t.Code, l.T(t.Label), l.TOrNull(t.Outcome), t.Tone, t.Confirm is not null, l.TOrNull(t.Confirm?.Message),
            t.Fields.Select(l.Field).ToList(),
            config.Checklist(t.Checklist) is { } cl ? new ChecklistDefinitionDto(cl.Code, l.T(cl.Name),
                cl.Questions.Select(q => new ChecklistQuestionDto(q.Code, l.T(q.Text), q.ResponseType, q.Required, q.CommentRequired)).ToList()) : null,
            t.To == TransitionDef.PreviousStage
                ? (c.PreviousStageCode is { } prev ? l.Stage(wf.Code, prev) : null)
                : l.Stage(wf.Code, t.To))).ToList();

        var workflow = new WorkflowState(
            wf.Code, l.T(wf.Name), l.Stage(wf.Code, c.StageCode), l.Status(c.StatusCode), stage?.Final ?? false,
            new ResponsibleDto(l.Role(task?.AssignedRoleCode), l.Unit(task?.AssignedUnitCode),
                task?.AssignedUserId is { } tu ? new UserRef(tu, task.AssignedUserName ?? "") : null, stage?.WaitingOn),
            stage?.TaskLabel is null || stage.Final ? null : l.T(stage.TaskLabel),
            c.DueAt, c.ClosedAt is null && c.DueAt < now, actions,
            panel is null ? null : PanelDto(panel, config, l, u.UserId));

        var complainant = c.Confidentiality == Confidentiality.Anonymous || c.Complainant is null
            ? new ComplainantDto(null, null, null, null, c.Confidentiality == Confidentiality.Anonymous, false)
            : u.Has("complaints.view.identity")
                ? new ComplainantDto(c.Complainant.FullName, c.Complainant.Phone, c.Complainant.Email, c.Complainant.PreferredLanguage, false, false)
                : new ComplainantDto(Mask(c.Complainant.FullName), Mask(c.Complainant.Phone), Mask(c.Complainant.Email), c.Complainant.PreferredLanguage, false, true);

        var evidenceOn = config.IsModuleEnabled("evidence");
        // Linked tiers: the earlier case this one escalates, and the later cases escalating it.
        var accessibleIds = access.Accessible(u).Select(x => x.Id);
        async Task<CaseLinkDto> Link(Complaint other)
        {
            var otherConfig = await configs.GetVersionAsync(other.ConfigurationVersionId, ct);
            var ol = labelsFactory.For(otherConfig);
            return new CaseLinkDto(other.Id, other.ReferenceNumber, ol.ComplaintType(other.ComplaintTypeCode), ol.Status(other.StatusCode),
                await accessibleIds.AnyAsync(id => id == other.Id, ct));
        }
        var parentCase = c.ParentComplaintId is { } pid ? await db.Complaints.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid, ct) : null;
        var children = await db.Complaints.AsNoTracking().Where(x => x.ParentComplaintId == c.Id).OrderBy(x => x.SubmittedAt).ToListAsync(ct);
        var escalatedTo = new List<CaseLinkDto>();
        foreach (var child in children) escalatedTo.Add(await Link(child));
        var ratings = await db.ServiceRatings.AsNoTracking().Where(r => r.ComplaintId == c.Id).OrderBy(r => r.CreatedAt)
            .Select(r => new ServiceRatingDto(r.Stage, r.Stars, r.Comment, r.UpdatedAt ?? r.CreatedAt)).ToListAsync(ct);

        return new ComplaintDetail(
            c.Id, c.ReferenceNumber, c.Subject, c.Description, l.ComplaintType(c.ComplaintTypeCode), l.Category(c.CategoryCode),
            l.Subcategory(c.CategoryCode, c.SubcategoryCode), l.Priority(c.PriorityCode), l.Status(c.StatusCode),
            c.Confidentiality.ToString().ToLowerInvariant(), l.ListItem("intake-channel", c.IntakeChannel),
            c.SubmittedAt, c.RegisteredAt, c.ClosedAt, c.LastUpdatedAt, c.DueAt, c.ClosedAt is null && c.DueAt < now,
            complainant, l.Unit(c.AssignedUnitCode ?? c.RoutingUnitCode),
            c.AssignedUserId is { } au ? new UserRef(au, c.AssignedUserName ?? "") : null,
            await FieldValuesAsync(c, config, l, ct), c.AppealLevel,
            decisions.Select(d => new DecisionDto(d.Id, d.Number, l.ListItem("decision-type", d.TypeCode)!, d.Summary, d.DecidedAt, d.DecidedByName, d.AppealLevel)).ToList(),
            workflow,
            new CapabilitiesDto(u.Has("cases.notes"), u.Has("cases.notes.internal"),
                evidenceOn && u.Has("evidence.upload") && !(stage?.Final ?? false), evidenceOn && u.Has("evidence.view")),
            config.ComplaintType(c.ComplaintTypeCode)?.Tier, parentCase is null ? null : await Link(parentCase), escalatedTo, ratings);
    }

    private static PanelState PanelDto(Panel p, TenantConfiguration config, Labels l, Guid me)
    {
        var rules = config.AppealRules.Panels;
        string VoteLabel(string code) => code == PanelService.NoMajority ? l.Message("noMajority") : l.T(rules.VoteOptions.FirstOrDefault(o => o.Code == code)?.Label) is { Length: > 0 } s ? s : code;
        var concluded = p.Status == PanelStatus.Concluded;
        var mine = p.Members.FirstOrDefault(m => m.UserId == me);
        return new PanelState(
            p.Id, concluded ? "concluded" : "voting", p.Size, p.MajorityRule,
            p.Members.OrderBy(m => m.Role).ThenBy(m => m.Name).Select(m => new PanelMemberDto(m.UserId, m.Name, m.Role.ToString().ToLowerInvariant(),
                m.Conflict.ToString().ToLowerInvariant(), m.VoteOption is not null)).ToList(),
            rules.VoteOptions.Select(o => new OptionDto(o.Code, l.T(o.Label))).ToList(),
            mine is null ? null : new PanelMeDto(mine.Role.ToString().ToLowerInvariant(), mine.Conflict.ToString().ToLowerInvariant(), mine.VoteOption),
            concluded && p.OutcomeCode is { } oc ? new CodeLabel(oc, VoteLabel(oc)) : null,
            concluded ? p.Members.Where(m => m.VoteOption is not null).GroupBy(m => m.VoteOption!)
                .Select(g => new TallyDto(new CodeLabel(g.Key, VoteLabel(g.Key)), g.Count())).ToList() : null,
            concluded && rules.AllowDissentingOpinions
                ? p.Members.Where(m => m.VoteOption is not null && m.VoteOption != p.OutcomeCode && m.VoteOpinion is not null)
                    .Select(m => new DissentDto(m.Name, VoteLabel(m.VoteOption!), m.VoteOpinion!)).ToList()
                : null);
    }

    private async Task<List<FieldValueDto>> FieldValuesAsync(Complaint c, TenantConfiguration config, Labels l, CancellationToken ct)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(c.FieldsJson) ?? [];
        var defs = config.ComplaintCategories.CommonFields.Concat(config.Category(c.CategoryCode)?.Fields ?? []);
        var result = new List<FieldValueDto>();
        foreach (var f in defs)
        {
            if (!values.TryGetValue(f.Key, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
            result.Add(new FieldValueDto(f.Key, l.T(f.Label), await DisplayAsync(f, v, config, l, ct), f.Type));
        }
        return result;
    }

    public async Task<string> DisplayAsync(FieldDef f, JsonElement v, TenantConfiguration config, Labels l, CancellationToken ct)
    {
        async Task<string> Option(string code)
        {
            var list = f.Options?.List;
            return list switch
            {
                "users" when Guid.TryParse(code, out var uid) => await db.Users.Where(x => x.Id == uid).Select(x => x.FullName).FirstOrDefaultAsync(ct) ?? code,
                "organization-units" => l.Unit(code)!.Label,
                null => code,
                _ => l.ListItem(list, code)?.Label ?? code
            };
        }
        switch (f.Type)
        {
            case "checkbox": return v.ValueKind == JsonValueKind.True ? l.Message("yes") : l.Message("no");
            case "file" when v.ValueKind == JsonValueKind.Array:
                // Document slots hold evidence ids: show the file names.
                var ids = v.EnumerateArray().Select(x => Guid.TryParse(x.GetString(), out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
                var names = await db.Evidence.AsNoTracking().Where(e => ids.Contains(e.Id)).OrderBy(e => e.UploadedAt).Select(e => e.FileName).ToListAsync(ct);
                return string.Join(", ", names);
            case "select" or "radio" when v.ValueKind == JsonValueKind.String: return await Option(v.GetString()!);
            case "multiselect" when v.ValueKind == JsonValueKind.Array:
                var parts = new List<string>();
                foreach (var item in v.EnumerateArray()) parts.Add(await Option(item.GetString() ?? ""));
                return string.Join(", ", parts);
            // Dates stay ISO (YYYY-MM-DD) so the client formats them with the same locale/calendar as every other date.
            case "date" when v.ValueKind == JsonValueKind.String: return v.GetString()!;
            case "daterange" when v.ValueKind == JsonValueKind.Object:
                return $"{v.GetProperty("from").GetString()} – {v.GetProperty("to").GetString()}";
            default:
                return v.ValueKind == JsonValueKind.String ? v.GetString()! : v.ToString();
        }
    }

    private static string? Mask(string? value) => value switch
    {
        null => null,
        { Length: <= 2 } => "••",
        _ => value[0] + new string('•', Math.Min(value.Length - 2, 8)) + value[^1]
    };

    // ---- history ---------------------------------------------------------
    public async Task<List<TimelineEntry>> HistoryAsync(Guid id, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var c = await access.GetAccessibleAsync(u, id, ct);
        var config = await configs.GetVersionAsync(c.ConfigurationVersionId, ct);
        var l = labelsFactory.For(config);
        var wf = config.Workflow(c.WorkflowCode);
        var events = await db.CaseEvents.AsNoTracking().Where(e => e.ComplaintId == id).OrderBy(e => e.OccurredAt).ToListAsync(ct);
        return events.Select(e => new TimelineEntry(
            e.Id, e.OccurredAt, e.Kind.ToString().ToLowerInvariant(), ActionLabel(e, wf, l), e.ActionCode,
            e.FromStage is null || wf is null ? null : l.Stage(wf.Code, e.FromStage).Label,
            e.ToStage is null || wf is null ? null : l.Stage(wf.Code, e.ToStage).Label,
            e.ActorName, e.Remarks)).ToList();
    }

    public static string ActionLabel(CaseEvent e, WorkflowDef? wf, Labels l)
    {
        if (e.ActionCode is null) return e.Kind.ToString();
        if (wf?.Transition(e.ActionCode) is { } t) return l.T(t.Label);
        var key = $"event.{e.ActionCode}";
        var msg = l.Message(key);
        return msg == key ? e.ActionCode : msg;
    }
}

public static class ExportBuilder
{
    public static ExportDocument Document(Labels l, UserContext u, string title, IReadOnlyList<ExportColumn> columns, IReadOnlyList<object?[]> rows, DateTimeOffset now) =>
        new(title, l.T(u.Config.Tenant.Name), columns, rows,
            [
                (l.Message("export.generatedAt"), DateText.Format(now, u.Config.Tenant.Timezone, u.Config.Tenant.Calendar, l.Language, true)),
                (l.Message("export.generatedBy"), u.FullName),
                (l.Message("export.records"), rows.Count.ToString())
            ],
            u.Config.Branding.FontFamily ?? "");
}
