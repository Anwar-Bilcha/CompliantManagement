using Gcmp.Application.Abstractions;
using Gcmp.Application.Common;
using Gcmp.Application.Complaints;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Localization;
using Gcmp.Application.Notifications;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Workflow;

public sealed class TaskListQuery : ListQuery
{
    public string? Scope { get; set; }
    public string? Status { get; set; }
    public string? Priority { get; set; }
    public bool? Overdue { get; set; }
}

public sealed record TaskItem(
    Guid Id, string Title, CodeLabel Stage, Guid ComplaintId, string ReferenceNumber, string ComplaintSubject, CodeLabel Category,
    string Status, StatusRef CaseStatus, PriorityRef Priority, DateTimeOffset AssignedAt, DateTimeOffset? DueAt, bool IsOverdue,
    DateTimeOffset? CompletedAt, CodeLabel? AssignedRole, CodeLabel? AssignedUnit, UserRef? AssignedUser);

public sealed record TaskSummary(int Open, int Overdue, int DueSoon);

/// <summary>The common task inbox ("My Work"): personal, team and tenant-wide queues.</summary>
public sealed class TaskService(
    ITenantDbContext db, IUserContextAccessor users, ITenantConfigurationProvider configs, LabelsFactory labelsFactory,
    IExportService exporter, IClock clock)
{
    public static readonly string[] SortFields = ["dueAt", "assignedAt", "priority", "referenceNumber", "title"];

    /// <summary>Tasks the user is personally responsible for: assigned to them, or pooled for one of their roles in their unit.</summary>
    public IQueryable<CaseTask> Mine(UserContext u)
    {
        var roles = u.Roles.ToList();
        var units = u.UnitSubtree.ToList();
        var tenantScope = u.HasScope("tenant");
        var id = u.UserId;
        return db.Tasks.Where(t => t.AssignedUserId == id
            || (t.AssignedUserId == null && t.AssignedRoleCode != null && roles.Contains(t.AssignedRoleCode)
                && (t.AssignedUnitCode == null || tenantScope || units.Contains(t.AssignedUnitCode))));
    }

    private IQueryable<CaseTask> Scoped(UserContext u, string? scope)
    {
        u.Require("tasks.view");
        switch (scope)
        {
            case "all":
                u.Require("tasks.view.all");
                return db.Tasks;
            case "team":
                u.Require("tasks.view.team");
                var units = u.UnitSubtree.ToList();
                return db.Tasks.Where(t => (t.AssignedUnitCode != null && units.Contains(t.AssignedUnitCode))
                    || db.Users.Any(x => x.Id == t.AssignedUserId && x.UnitCode != null && units.Contains(x.UnitCode)));
            default:
                return Mine(u);
        }
    }

    private IQueryable<CaseTask> Filter(UserContext u, TaskListQuery q)
    {
        var tasks = Scoped(u, q.Scope).Include(t => t.Complaint).AsNoTracking();
        tasks = q.Status == "completed" ? tasks.Where(t => t.State == TaskState.Completed) : tasks.Where(t => t.State == TaskState.Open);
        var now = clock.UtcNow;
        if (q.Overdue == true) tasks = tasks.Where(t => t.DueAt != null && t.DueAt < now);
        if (!string.IsNullOrWhiteSpace(q.Priority)) tasks = tasks.Where(t => t.Complaint!.PriorityCode == q.Priority);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            tasks = tasks.Where(t => t.Complaint!.ReferenceNumber.ToLower().Contains(s) || t.Complaint.Subject.ToLower().Contains(s));
        }
        var specs = q.ParseSort(SortFields);
        IOrderedQueryable<CaseTask>? ordered = null;
        foreach (var spec in specs)
        {
            ordered = spec.Field switch
            {
                "dueAt" => Order(tasks, ordered, t => t.DueAt, spec.Descending),
                "assignedAt" => Order(tasks, ordered, t => t.CreatedAt, spec.Descending),
                "referenceNumber" => Order(tasks, ordered, t => t.Complaint!.ReferenceNumber, spec.Descending),
                "title" => Order(tasks, ordered, t => t.StageCode, spec.Descending),
                "priority" => Order(tasks, ordered, PriorityRank(u), spec.Descending),
                _ => ordered
            };
        }
        return ordered?.ThenBy(t => t.CreatedAt) ?? tasks.OrderBy(t => t.DueAt == null).ThenBy(t => t.DueAt).ThenBy(t => t.CreatedAt);
    }

    private static System.Linq.Expressions.Expression<Func<CaseTask, int>> PriorityRank(UserContext u)
    {
        var p = System.Linq.Expressions.Expression.Parameter(typeof(CaseTask), "t");
        var code = System.Linq.Expressions.Expression.Property(System.Linq.Expressions.Expression.Property(p, nameof(CaseTask.Complaint)), nameof(Complaint.PriorityCode));
        System.Linq.Expressions.Expression body = System.Linq.Expressions.Expression.Constant(0);
        foreach (var item in u.Config.List("priority")?.Items ?? [])
            body = System.Linq.Expressions.Expression.Condition(System.Linq.Expressions.Expression.Equal(code, System.Linq.Expressions.Expression.Constant(item.Code)),
                System.Linq.Expressions.Expression.Constant(item.Rank), body);
        return System.Linq.Expressions.Expression.Lambda<Func<CaseTask, int>>(body, p);
    }

    private static IOrderedQueryable<CaseTask> Order<TKey>(IQueryable<CaseTask> q, IOrderedQueryable<CaseTask>? ordered, System.Linq.Expressions.Expression<Func<CaseTask, TKey>> key, bool desc) =>
        ordered is null ? desc ? q.OrderByDescending(key) : q.OrderBy(key) : desc ? ordered.ThenByDescending(key) : ordered.ThenBy(key);

    public async Task<PagedResult<TaskItem>> ListAsync(TaskListQuery query, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var (page, size) = query.Normalize(u.PreferredPageSize ?? u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
        var q = Filter(u, query);
        var total = await q.CountAsync(ct);
        var rows = await q.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<TaskItem>(await MapAsync(rows, ct), page, size, total);
    }

    public async Task<ExportFile> ExportAsync(TaskListQuery query, string format, string scope, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var l = labelsFactory.For(u.Config);
        var q = Filter(u, query);
        if (scope == "page")
        {
            var (page, size) = query.Normalize(u.Config.Ui.Listing.DefaultPageSize, u.Config.Ui.Listing.MaxPageSize);
            q = q.Skip((page - 1) * size).Take(size);
        }
        else q = q.Take(u.Config.Ui.Listing.MaxExportRows);
        var items = await MapAsync(await q.ToListAsync(ct), ct);
        var tz = u.Config.Tenant.Timezone;
        var cal = u.Config.Tenant.Calendar;
        var columns = new[] { "col.task", "col.referenceNumber", "col.subject", "col.status", "col.priority", "col.assignedTo", "col.assignedAt", "col.dueAt", "col.overdue" }
            .Select(k => new ExportColumn(l.Message(k))).ToList();
        var rows = items.Select(i => new object?[]
        {
            i.Title, i.ReferenceNumber, i.ComplaintSubject, i.CaseStatus.Label, i.Priority.Label,
            i.AssignedUser?.Name ?? i.AssignedRole?.Label, DateText.Format(i.AssignedAt, tz, cal, l.Language, true),
            DateText.Format(i.DueAt, tz, cal, l.Language), i.IsOverdue ? l.Message("yes") : l.Message("no")
        }).ToList();
        return exporter.Export(ExportBuilder.Document(l, u, l.Message("export.tasks"), columns, rows, clock.UtcNow), format);
    }

    public async Task<TaskSummary> SummaryAsync(CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var now = clock.UtcNow;
        var soon = now.AddDays(2);
        var open = Mine(u).Where(t => t.State == TaskState.Open);
        return new TaskSummary(
            await open.CountAsync(ct),
            await open.CountAsync(t => t.DueAt != null && t.DueAt < now, ct),
            await open.CountAsync(t => t.DueAt != null && t.DueAt >= now && t.DueAt < soon, ct));
    }

    /// <summary>Claims a pooled task so that it becomes the user's personal responsibility.</summary>
    public async Task<TaskItem> ClaimAsync(Guid id, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        var task = await Mine(u).Include(t => t.Complaint).FirstOrDefaultAsync(t => t.Id == id && t.State == TaskState.Open, ct)
                   ?? throw new NotFoundException();
        if (task.AssignedUserId is not null && task.AssignedUserId != u.UserId)
            throw new ConflictException("task.claimed", "This task has already been claimed by someone else.");
        task.AssignedUserId = u.UserId;
        task.AssignedUserName = u.FullName;
        await db.SaveChangesAsync(ct);
        return (await MapAsync([task], ct))[0];
    }

    private async Task<List<TaskItem>> MapAsync(List<CaseTask> tasks, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var cache = new Dictionary<Guid, Labels>();
        var result = new List<TaskItem>();
        foreach (var t in tasks)
        {
            var c = t.Complaint!;
            if (!cache.TryGetValue(c.ConfigurationVersionId, out var l))
                cache[c.ConfigurationVersionId] = l = labelsFactory.For(await configs.GetVersionAsync(c.ConfigurationVersionId, ct));
            var stage = l.Config.Workflow(c.WorkflowCode)?.Stage(t.StageCode);
            var title = t.Kind == "panel-vote" ? l.Message("panelVoteTask") : stage?.TaskLabel is { } tl ? l.T(tl) : l.Stage(c.WorkflowCode, t.StageCode).Label;
            result.Add(new TaskItem(
                t.Id, title, l.Stage(c.WorkflowCode, t.StageCode), c.Id, c.ReferenceNumber, c.Subject, l.Category(c.CategoryCode),
                t.State.ToString().ToLowerInvariant(), l.Status(c.StatusCode), l.Priority(c.PriorityCode), t.CreatedAt, t.DueAt,
                t.State == TaskState.Open && t.DueAt < now, t.CompletedAt, l.Role(t.AssignedRoleCode), l.Unit(t.AssignedUnitCode),
                t.AssignedUserId is { } uid ? new UserRef(uid, t.AssignedUserName ?? "") : null));
        }
        return result;
    }
}
