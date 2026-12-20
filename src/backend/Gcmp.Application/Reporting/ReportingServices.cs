using Gcmp.Application.Abstractions;
using Gcmp.Application.Common;
using Gcmp.Application.Complaints;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Workflow;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Reporting;

public sealed record SeriesPoint(string Code, string Label, decimal Value);
public sealed record WidgetItem(string Id, string Title, string? Subtitle, string Link, StatusRef? Status, DateTimeOffset? DueAt, bool IsOverdue);

public sealed record DashboardWidget(
    string Code, string Type, string Title, string? Tone, string? Link, decimal? Value, IReadOnlyList<SeriesPoint>? Series, IReadOnlyList<WidgetItem>? Items);

public sealed record ReportDefinitionDto(string Code, string Title, string? Description, bool Exportable);
public sealed record ReportColumn(string Key, string Label, string Type);
public sealed record ReportChart(string LabelKey, string ValueKey);
public sealed record ReportResult(string Code, string Title, DateTimeOffset GeneratedAt, IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<Dictionary<string, object?>> Rows, ReportChart? Chart);

public sealed class ReportQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? Unit { get; set; }
}

/// <summary>
/// Generic metric engine behind configurable dashboards and reports. Every metric is computed over
/// the cases the user is allowed to see, so reports always respect tenant boundaries and permissions.
/// </summary>
public sealed class MetricService(ITenantDbContext db, CaseAccessService access, TaskService tasks, LabelsFactory labelsFactory, IClock clock)
{
    public async Task<DashboardWidget> WidgetAsync(WidgetDef w, UserContext u, CancellationToken ct)
    {
        var l = labelsFactory.For(u.Config);
        var title = l.T(w.Title);
        var cases = access.Accessible(u);
        var now = clock.UtcNow;
        decimal? value = null;
        IReadOnlyList<SeriesPoint>? series = null;
        IReadOnlyList<WidgetItem>? items = null;

        switch (w.Metric)
        {
            case "tasks.mine.open": value = await tasks.Mine(u).CountAsync(t => t.State == TaskState.Open, ct); break;
            case "tasks.mine.overdue": value = await tasks.Mine(u).CountAsync(t => t.State == TaskState.Open && t.DueAt != null && t.DueAt < now, ct); break;
            case "tasks.team.open":
                var units = u.UnitSubtree.ToList();
                value = await db.Tasks.CountAsync(t => t.State == TaskState.Open && t.AssignedUnitCode != null && units.Contains(t.AssignedUnitCode), ct);
                break;
            case "tasks.mine.recent":
                var recent = await tasks.Mine(u).Where(t => t.State == TaskState.Open).Include(t => t.Complaint)
                    .OrderBy(t => t.DueAt == null).ThenBy(t => t.DueAt).Take(6).AsNoTracking().ToListAsync(ct);
                items = recent.Select(t =>
                {
                    var stage = u.Config.Workflow(t.Complaint!.WorkflowCode)?.Stage(t.StageCode);
                    var label = t.Kind == "panel-vote" ? l.Message("panelVoteTask") : stage?.TaskLabel is { } tl ? l.T(tl) : t.StageCode;
                    return new WidgetItem(t.Id.ToString(), label, $"{t.Complaint.ReferenceNumber} · {t.Complaint.Subject}",
                        $"/complaints/{t.ComplaintId}", l.Status(t.Complaint.StatusCode), t.DueAt, t.DueAt < now);
                }).ToList();
                break;
            case "complaints.total": value = await cases.CountAsync(ct); break;
            case "complaints.open": value = await cases.CountAsync(c => c.ClosedAt == null, ct); break;
            case "complaints.closed": value = await cases.CountAsync(c => c.ClosedAt != null, ct); break;
            case "complaints.overdue": value = await cases.CountAsync(c => c.ClosedAt == null && c.DueAt != null && c.DueAt < now, ct); break;
            case var m when m.StartsWith(KnownCatalogs.StatusMetricPrefix):
                var status = m[KnownCatalogs.StatusMetricPrefix.Length..];
                value = await cases.CountAsync(c => c.StatusCode == status, ct);
                break;
            default:
                series = (await SeriesAsync(w.Metric, cases, l, new ReportQuery(), ct)).Rows
                    .Select(r => new SeriesPoint((string)r["code"]!, (string)r["label"]!, Convert.ToDecimal(r["count"]))).ToList();
                break;
        }
        return new DashboardWidget(w.Code, w.Type, title, w.Tone, w.Link, value, series, items);
    }

    public async Task<(IReadOnlyList<ReportColumn> Columns, List<Dictionary<string, object?>> Rows)> SeriesAsync(
        string metric, IQueryable<Complaint> cases, Labels l, ReportQuery q, CancellationToken ct)
    {
        if (q.From is { } from) { var f = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); cases = cases.Where(c => c.SubmittedAt >= f); }
        if (q.To is { } to) { var t = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); cases = cases.Where(c => c.SubmittedAt < t); }
        if (!string.IsNullOrWhiteSpace(q.Unit))
        {
            var units = l.Config.UnitSubtree(q.Unit).ToList();
            cases = cases.Where(c => units.Contains(c.RoutingUnitCode) || (c.AssignedUnitCode != null && units.Contains(c.AssignedUnitCode)));
        }
        var now = clock.UtcNow;
        var count = new ReportColumn("count", l.Message("export.records"), "number");
        List<Dictionary<string, object?>> Grouped(IEnumerable<(string Code, int Count)> groups, Func<string, string> label) =>
            groups.OrderByDescending(g => g.Count).Select(g => new Dictionary<string, object?> { ["code"] = g.Code, ["label"] = label(g.Code), ["count"] = g.Count }).ToList();

        switch (metric)
        {
            case "complaints.byCategory":
                var byCategory = await cases.GroupBy(c => c.CategoryCode).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
                return ([new("label", l.Message("col.category"), "text"), count], Grouped(byCategory.Select(x => (x.Key, x.Count)), k => l.Category(k).Label));
            case "complaints.byStatus":
                var byStatus = await cases.GroupBy(c => c.StatusCode).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
                return ([new("label", l.Message("col.status"), "text"), count], Grouped(byStatus.Select(x => (x.Key, x.Count)), k => l.Status(k).Label));
            case "complaints.byPriority":
                var byPriority = await cases.GroupBy(c => c.PriorityCode).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
                return ([new("label", l.Message("col.priority"), "text"), count], Grouped(byPriority.Select(x => (x.Key, x.Count)), k => l.Priority(k).Label));
            case "complaints.byUnit":
                var byUnit = await cases.GroupBy(c => c.AssignedUnitCode ?? c.RoutingUnitCode).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
                return ([new("label", l.Message("col.unit"), "text"), count], Grouped(byUnit.Select(x => (x.Key, x.Count)), k => l.Unit(k)!.Label));
            case "complaints.submittedByMonth":
                var dates = await cases.Select(c => c.SubmittedAt).ToListAsync(ct);
                var months = dates.GroupBy(d => d.ToString("yyyy-MM")).OrderBy(g => g.Key)
                    .Select(g => new Dictionary<string, object?> { ["code"] = g.Key, ["label"] = g.Key, ["count"] = g.Count() }).ToList();
                return ([new("label", l.Message("col.submittedAt"), "text"), count], months);
            case "complaints.processingTime":
                var closed = await cases.Select(c => new { c.CategoryCode, c.SubmittedAt, c.ClosedAt, c.StatusCode }).ToListAsync(ct);
                var rows = closed.GroupBy(c => c.CategoryCode).Select(g =>
                {
                    var done = g.Where(c => c.ClosedAt != null).ToList();
                    var resolved = done.Count(c => c.StatusCode == "closed");
                    return new Dictionary<string, object?>
                    {
                        ["code"] = g.Key, ["label"] = l.Category(g.Key).Label, ["count"] = g.Count(), ["closed"] = done.Count,
                        ["avgDays"] = done.Count == 0 ? null : Math.Round(done.Average(c => (c.ClosedAt!.Value - c.SubmittedAt).TotalDays), 1),
                        ["resolutionRate"] = g.Count() == 0 ? 0 : Math.Round(resolved * 100.0 / g.Count(), 1)
                    };
                }).OrderByDescending(r => r["count"]).ToList();
                return ([new("label", l.Message("col.category"), "text"), count, new("closed", l.Message("col.closed"), "number"),
                    new("avgDays", l.Message("col.avgDays"), "number"), new("resolutionRate", l.Message("col.resolutionRate"), "percent")], rows);
            case "complaints.overdueList":
                var overdue = await cases.Where(c => c.ClosedAt == null && c.DueAt != null && c.DueAt < now).OrderBy(c => c.DueAt).Take(500)
                    .Select(c => new { c.Id, c.ReferenceNumber, c.Subject, c.StatusCode, c.DueAt, c.AssignedUserName }).ToListAsync(ct);
                return ([new("label", l.Message("col.referenceNumber"), "text"), new("subject", l.Message("col.subject"), "text"),
                        new("status", l.Message("col.status"), "text"), new("assignedTo", l.Message("col.assignedTo"), "text"), new("dueAt", l.Message("col.dueAt"), "date")],
                    overdue.Select(o => new Dictionary<string, object?>
                    {
                        ["code"] = o.Id.ToString(), ["label"] = o.ReferenceNumber, ["subject"] = o.Subject, ["status"] = l.Status(o.StatusCode).Label,
                        ["assignedTo"] = o.AssignedUserName, ["dueAt"] = o.DueAt
                    }).ToList());
            case "complaints.byType":
                var byType = await cases.GroupBy(c => c.ComplaintTypeCode).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
                return ([new("label", l.Message("col.complaintType"), "text"), count], Grouped(byType.Select(x => (x.Key, x.Count)), k => l.ComplaintType(k).Label));
            case "ratings.byService":
                var rated = await (from r in db.ServiceRatings
                                   join c in cases on r.ComplaintId equals c.Id
                                   select new { c.ComplaintTypeCode, r.Stage, r.Stars }).ToListAsync(ct);
                static decimal? Average(IEnumerable<int> stars) => stars.Any() ? Math.Round((decimal)stars.Average(), 2) : null;
                var ratingRows = rated.GroupBy(r => r.ComplaintTypeCode).Select(g => new Dictionary<string, object?>
                {
                    ["code"] = g.Key, ["label"] = l.ComplaintType(g.Key).Label, ["count"] = g.Count(),
                    ["avgIntake"] = Average(g.Where(r => r.Stage == "intake").Select(r => r.Stars)),
                    ["avgDecision"] = Average(g.Where(r => r.Stage == "decision").Select(r => r.Stars))
                }).OrderByDescending(r => r["count"]).ToList();
                return ([new("label", l.Message("col.complaintType"), "text"), new("count", l.Message("col.ratings"), "number"),
                    new("avgIntake", l.Message("col.avgIntakeRating"), "number"), new("avgDecision", l.Message("col.avgDecisionRating"), "number")], ratingRows);
            case "appeals.byLevel":
                var ids = cases.Select(c => c.Id);
                var appeals = await db.Appeals.Where(a => ids.Contains(a.ComplaintId)).GroupBy(a => a.Level).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
                return ([new("label", l.Message("col.level"), "text"), count],
                    appeals.OrderBy(a => a.Key).Select(a => new Dictionary<string, object?>
                    {
                        ["code"] = a.Key.ToString(), ["label"] = l.T(l.Config.AppealLevel(a.Key)?.Name) is { Length: > 0 } n ? n : a.Key.ToString(), ["count"] = a.Count
                    }).ToList());
            default:
                throw new NotFoundException("Unknown metric.");
        }
    }
}

public sealed class DashboardService(IUserContextAccessor users, MetricService metrics)
{
    public async Task<List<DashboardWidget>> GetAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var reporting = u.Config.Reporting;
        var codes = reporting.Dashboards.Where(d => d.Roles.Any(u.Roles.Contains)).SelectMany(d => d.Widgets).Distinct().ToList();
        // Roles created by administrators are not named in the dashboard configuration: offer every configured
        // widget instead, filtered below by the permissions the user actually holds.
        if (codes.Count == 0) codes = reporting.Dashboards.SelectMany(d => d.Widgets).Distinct().ToList();
        var result = new List<DashboardWidget>();
        foreach (var code in codes)
        {
            var widget = reporting.Widgets.FirstOrDefault(w => w.Code == code);
            if (widget is null) continue;
            if (widget.Metric.StartsWith("complaints.") && !u.Has("complaints.view")) continue;
            if (widget.Metric.StartsWith("tasks.") && !u.Has("tasks.view")) continue;
            result.Add(await metrics.WidgetAsync(widget, u, ct));
        }
        return result;
    }
}

public sealed class ReportService(IUserContextAccessor users, MetricService metrics, CaseAccessService access, LabelsFactory labelsFactory,
    IExportService exporter, IClock clock)
{
    public async Task<List<ReportDefinitionDto>> ListAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        if (!u.Config.IsModuleEnabled("reporting")) return [];
        var l = labelsFactory.For(u.Config);
        return u.Config.Reporting.Reports.Where(r => u.Has(r.Permission))
            .Select(r => new ReportDefinitionDto(r.Code, l.T(r.Title), l.TOrNull(r.Description), r.Exportable && u.Has("reports.export"))).ToList();
    }

    public async Task<ReportResult> RunAsync(string code, ReportQuery query, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var report = u.Config.Reporting.Reports.FirstOrDefault(r => r.Code == code) ?? throw new NotFoundException();
        u.Require(report.Permission);
        var l = labelsFactory.For(u.Config);
        var (columns, rows) = await metrics.SeriesAsync(report.Metric, access.Accessible(u), l, query, ct);
        var chart = columns.Any(c => c.Key == "count") && report.Metric != "complaints.overdueList" ? new ReportChart("label", "count") : null;
        return new ReportResult(code, l.T(report.Title), clock.UtcNow, columns, rows, chart);
    }

    public async Task<ExportFile> ExportAsync(string code, ReportQuery query, string format, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("reports.export");
        var result = await RunAsync(code, query, ct);
        var l = labelsFactory.For(u.Config);
        var columns = result.Columns.Select(c => new ExportColumn(c.Label, c.Type)).ToList();
        var rows = result.Rows.Select(r => result.Columns.Select(c => r.GetValueOrDefault(c.Key)).ToArray()).ToList();
        return exporter.Export(ExportBuilder.Document(l, u, result.Title, columns, rows, clock.UtcNow), format);
    }
}
