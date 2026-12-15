using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Identity;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Notifications;

public sealed class DeliveryListQuery : ListQuery
{
    public string? Status { get; set; }
    public string? Channel { get; set; }
    public string? Event { get; set; }
}

public sealed record DeliveryItem(Guid Id, DateTimeOffset CreatedAt, string EventCode, string Channel, string? Recipient, string Status, int Attempts,
    DateTimeOffset? NextAttemptAt, DateTimeOffset? SentAt, string? LastError, string? Provider, string? ProviderMessageId, Guid? ComplaintId,
    string? ReferenceNumber, string? Subject, bool IsTest);
public sealed record DeliverySummary(int Pending, int Failed, int SentLast24Hours);
public sealed record RetryResult(int Requeued);

/// <summary>
/// Email and SMS delivery log for tenant administrators: what was sent, through which provider, what failed and why, and
/// a way to send failed messages again once the cause (provider settings, a wrong address) has been fixed.
/// Recipient addresses are masked; message bodies are not shown.
/// </summary>
public sealed class DeliveryLogService(ITenantDbContext db, IUserContextAccessor users, AuditService audit, LabelsFactory labelsFactory, IClock clock)
{
    private static readonly string[] External = ["email", "sms"];

    public async Task<DeliverySummary> SummaryAsync(CancellationToken ct)
    {
        (await users.GetAsync(ct)).Require("admin.notifications");
        var since = clock.UtcNow.AddHours(-24);
        var q = db.NotificationMessages.AsNoTracking().Where(m => External.Contains(m.Channel));
        return new DeliverySummary(
            await q.CountAsync(m => m.Status == DeliveryStatus.Pending, ct),
            await q.CountAsync(m => m.Status == DeliveryStatus.Failed, ct),
            await q.CountAsync(m => m.Status == DeliveryStatus.Sent && m.SentAt >= since, ct));
    }

    public async Task<PagedResult<DeliveryItem>> ListAsync(DeliveryListQuery query, CancellationToken ct)
    {
        (await users.GetAsync(ct)).Require("admin.notifications");
        var q = db.NotificationMessages.AsNoTracking().Where(m => External.Contains(m.Channel));
        if (Enum.TryParse<DeliveryStatus>(query.Status, true, out var status)) q = q.Where(m => m.Status == status);
        if (query.Channel is "email" or "sms") q = q.Where(m => m.Channel == query.Channel);
        if (!string.IsNullOrWhiteSpace(query.Event)) q = q.Where(m => m.EventCode == query.Event);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var s = query.Search.Trim();
            var upper = s.ToUpperInvariant();
            var matching = db.Complaints.Where(c => c.ReferenceNumber.Contains(upper)).Select(c => (Guid?)c.Id);
            q = q.Where(m => m.EventCode.Contains(s) || (m.LastError != null && m.LastError.Contains(s)) || matching.Contains(m.ComplaintId));
        }
        var size = query.PageSize is > 0 and <= 100 ? query.PageSize : 25;
        var page = Math.Max(1, query.Page);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(m => m.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var ids = rows.Where(m => m.ComplaintId != null).Select(m => m.ComplaintId!.Value).Distinct().ToList();
        var references = await db.Complaints.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.ReferenceNumber, ct);
        return new PagedResult<DeliveryItem>(rows.Select(m => new DeliveryItem(m.Id, m.CreatedAt, m.EventCode, m.Channel, OneTimeCode.Mask(m.RecipientAddress),
            m.Status.ToString(), m.Attempts, m.NextAttemptAt, m.SentAt, m.LastError, m.Provider, m.ProviderMessageId, m.ComplaintId,
            m.ComplaintId is { } id && references.TryGetValue(id, out var r) ? r : null, m.Subject, m.IsTest)).ToList(), page, size, total);
    }

    public async Task<RetryResult> RetryAsync(Guid id, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("admin.notifications");
        var m = await db.NotificationMessages.FirstOrDefaultAsync(x => x.Id == id && External.Contains(x.Channel), ct) ?? throw new NotFoundException();
        if (m.Status != DeliveryStatus.Failed)
            throw new BusinessRuleException("delivery.notRetryable", labelsFactory.For(u.Config).Message("delivery.notRetryable"));
        Requeue(m);
        audit.Record("notification.retried", "NotificationMessage", m.Id.ToString(), new { m.EventCode, m.Channel });
        await db.SaveChangesAsync(ct);
        return new RetryResult(1);
    }

    public async Task<RetryResult> RetryFailedAsync(CancellationToken ct)
    {
        (await users.GetAsync(ct)).Require("admin.notifications");
        var failed = await db.NotificationMessages.Where(x => x.Status == DeliveryStatus.Failed && External.Contains(x.Channel))
            .OrderBy(x => x.CreatedAt).Take(1000).ToListAsync(ct);
        failed.ForEach(Requeue);
        if (failed.Count > 0) audit.Record("notification.retried", "NotificationMessage", null, new { count = failed.Count });
        await db.SaveChangesAsync(ct);
        return new RetryResult(failed.Count);
    }

    private void Requeue(NotificationMessage m)
    {
        m.Status = DeliveryStatus.Pending;
        m.Attempts = 0;
        m.NextAttemptAt = clock.UtcNow;
        m.LeaseOwner = null;
        m.LeaseUntil = null;
    }
}
