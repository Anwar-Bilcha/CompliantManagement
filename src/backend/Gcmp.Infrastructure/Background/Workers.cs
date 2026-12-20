using Gcmp.Application.Abstractions;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using Gcmp.Domain;
using Gcmp.Infrastructure.Notifications;
using Gcmp.Infrastructure.Persistence;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Gcmp.Infrastructure.Background;

public abstract class TenantWorker(IServiceScopeFactory scopes, ILogger logger, TimeSpan interval) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                List<string> tenants;
                using (var scope = scopes.CreateScope())
                {
                    tenants = await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Tenants.AsNoTracking()
                        .Where(t => t.Status == TenantStatus.Active).Select(t => t.Id).ToListAsync(stoppingToken);
                }
                foreach (var tenantId in tenants)
                {
                    try
                    {
                        await using var tenantScope = scopes.CreateScope().ServiceProvider.GetRequiredService<ITenantScopeFactory>().CreateScope(tenantId);
                        await RunForTenantAsync(tenantScope.Services, tenantId, stoppingToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogError(ex, "{Worker} failed for tenant {Tenant}.", GetType().Name, tenantId);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "{Worker} cycle failed.", GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    protected abstract Task RunForTenantAsync(IServiceProvider services, string tenantId, CancellationToken ct);
}

/// <summary>Delivers queued SMS/email with retries and delivery tracking.</summary>
public sealed class NotificationDeliveryWorker(IServiceScopeFactory scopes, ILogger<NotificationDeliveryWorker> logger)
    : TenantWorker(scopes, logger, TimeSpan.FromSeconds(15))
{
    private readonly ILogger _logger = logger;

    protected override Task RunForTenantAsync(IServiceProvider services, string tenantId, CancellationToken ct) =>
        DeliverPendingAsync(services, tenantId, _logger, ct);

    /// <summary>Identifies this process in delivery leases.</summary>
    public static readonly string Instance = $"{Environment.MachineName}:{Environment.ProcessId}";

    /// <summary>
    /// Sends up to 50 due messages of one tenant. <paramref name="services"/> must belong to that tenant's scope.
    /// Each message is claimed with a short database lease first, so several API instances never send the same message twice.
    /// </summary>
    public static async Task DeliverPendingAsync(IServiceProvider services, string tenantId, ILogger logger, CancellationToken ct)
    {
        var db = services.GetRequiredService<ITenantDbContext>();
        var clock = services.GetRequiredService<IClock>();
        var now = clock.UtcNow;
        var candidates = await db.NotificationMessages.AsNoTracking()
            .Where(m => m.Status == DeliveryStatus.Pending && m.NextAttemptAt <= now && (m.LeaseUntil == null || m.LeaseUntil < now))
            .OrderBy(m => m.CreatedAt).Select(m => m.Id).Take(50).ToListAsync(ct);
        if (candidates.Count == 0) return;
        var leaseUntil = now.AddMinutes(5);
        var claimed = new List<Guid>();
        foreach (var id in candidates)
            if (await db.NotificationMessages
                    .Where(m => m.Id == id && m.Status == DeliveryStatus.Pending && (m.LeaseUntil == null || m.LeaseUntil < now))
                    .ExecuteUpdateAsync(u => u.SetProperty(m => m.LeaseUntil, leaseUntil).SetProperty(m => m.LeaseOwner, Instance), ct) == 1)
                claimed.Add(id);
        if (claimed.Count == 0) return;
        var pending = await db.NotificationMessages.Where(m => claimed.Contains(m.Id)).OrderBy(m => m.CreatedAt).ToListAsync(ct);
        var config = await services.GetRequiredService<ITenantConfigurationProvider>().GetActiveAsync(tenantId, ct);
        var sender = services.GetRequiredService<ChannelDispatcher>();
        foreach (var message in pending)
        {
            message.Attempts++;
            try
            {
                var receipt = await sender.SendAsync(message, config, ct);
                message.Status = DeliveryStatus.Sent;
                message.SentAt = clock.UtcNow;
                message.LastError = null;
                message.Provider = receipt.Provider;
                message.ProviderMessageId = receipt.ProviderMessageId is { Length: > 200 } id ? id[..200] : receipt.ProviderMessageId;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                var permanent = ex is DeliveryException { Permanent: true };
                message.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                if (permanent || message.Attempts >= config.Notifications.Delivery.MaxRetries) message.Status = DeliveryStatus.Failed;
                else message.NextAttemptAt = clock.UtcNow.AddSeconds(config.Notifications.Delivery.RetryDelaySeconds * message.Attempts);
                logger.LogWarning("Delivery of {Channel} notification {Id} failed (attempt {Attempt}{Final}): {Error}",
                    message.Channel, message.Id, message.Attempts, message.Status == DeliveryStatus.Failed ? ", giving up" : "", message.LastError);
            }
            message.LeaseOwner = null;
            message.LeaseUntil = null;
            // Saved per message so a crash part-way through never resends what was already delivered.
            await db.SaveChangesAsync(ct);
        }
    }
}

/// <summary>Raises deadline warnings, overdue alerts and escalations based on SLA deadlines.</summary>
public sealed class SlaMonitorWorker(IServiceScopeFactory scopes, ILogger<SlaMonitorWorker> logger)
    : TenantWorker(scopes, logger, TimeSpan.FromMinutes(5))
{
    protected override async Task RunForTenantAsync(IServiceProvider services, string tenantId, CancellationToken ct)
    {
        var db = services.GetRequiredService<ITenantDbContext>();
        var configs = services.GetRequiredService<ITenantConfigurationProvider>();
        var dispatcher = services.GetRequiredService<NotificationDispatcher>();
        var now = services.GetRequiredService<IClock>().UtcNow;
        var tasks = await db.Tasks.Include(t => t.Complaint).ThenInclude(c => c!.Complainant)
            .Where(t => t.State == TaskState.Open && t.Kind == "stage" && t.DueAt != null &&
                        ((t.WarnAt <= now && t.WarningSentAt == null) || (t.DueAt <= now && t.OverdueSentAt == null)))
            .Take(200).ToListAsync(ct);
        foreach (var task in tasks)
        {
            var config = await configs.GetVersionAsync(task.Complaint!.ConfigurationVersionId, ct);
            if (task.DueAt <= now && task.OverdueSentAt is null)
            {
                // Claim the alert in the database first: with several API instances only one raises it.
                if (await db.Tasks.Where(t => t.Id == task.Id && t.OverdueSentAt == null)
                        .ExecuteUpdateAsync(u => u.SetProperty(t => t.OverdueSentAt, now).SetProperty(t => t.WarningSentAt, t => t.WarningSentAt ?? now), ct) != 1)
                    continue;
                task.OverdueSentAt = now;
                task.WarningSentAt ??= now;
                await dispatcher.RaiseAsync("deadline-exceeded", task.Complaint, config, new NotificationContext(), ct);
                var rule = config.Sla(task.SlaCode);
                if (rule?.EscalateToRole is { } role)
                {
                    await dispatcher.RaiseToRoleAsync("deadline-exceeded", task.Complaint, config, role, ct);
                    db.CaseEvents.Add(new CaseEvent
                    {
                        ComplaintId = task.ComplaintId, Kind = CaseEventKind.System, ActionCode = "sla.escalated", ActorName = "System",
                        OccurredAt = now, Remarks = role
                    });
                }
            }
            else if (task.WarningSentAt is null)
            {
                if (await db.Tasks.Where(t => t.Id == task.Id && t.WarningSentAt == null)
                        .ExecuteUpdateAsync(u => u.SetProperty(t => t.WarningSentAt, now), ct) != 1)
                    continue;
                task.WarningSentAt = now;
                await dispatcher.RaiseAsync("deadline-approaching", task.Complaint, config, new NotificationContext(), ct);
            }
            await db.SaveChangesAsync(ct);
        }
    }
}

/// <summary>Deletes files uploaded for applications that were never submitted, and expired drafts, every hour.</summary>
public sealed class StagingCleanupWorker(IServiceScopeFactory scopes, ILogger<StagingCleanupWorker> logger)
    : TenantWorker(scopes, logger, TimeSpan.FromHours(1))
{
    private readonly ILogger _logger = logger;

    protected override async Task RunForTenantAsync(IServiceProvider services, string tenantId, CancellationToken ct)
    {
        var (uploads, drafts) = await services.GetRequiredService<Gcmp.Application.Complaints.StagedUploadService>().CleanupAsync(ct);
        if (uploads + drafts > 0)
            _logger.LogInformation("Clean-up for {Tenant}: {Uploads} unused uploads and {Drafts} expired drafts deleted.", tenantId, uploads, drafts);
    }
}

/// <summary>Applies the records retention policy (archive, evidence purge, disposal proposals, audit purge) every six hours.</summary>
public sealed class RetentionWorker(IServiceScopeFactory scopes, ILogger<RetentionWorker> logger)
    : TenantWorker(scopes, logger, TimeSpan.FromHours(6))
{
    private readonly ILogger _logger = logger;

    protected override async Task RunForTenantAsync(IServiceProvider services, string tenantId, CancellationToken ct)
    {
        var config = await services.GetRequiredService<ITenantConfigurationProvider>().GetActiveAsync(tenantId, ct);
        var result = await services.GetRequiredService<Gcmp.Application.Records.RecordsService>().RunAsync(config, ct);
        if (result.Archived + result.DisposalRequested + result.Disposed + result.EvidencePurged + result.AuditPurged > 0)
            _logger.LogInformation("Retention for {Tenant}: {Archived} archived, {Requested} disposals proposed, {Disposed} disposed, {Evidence} evidence files and {Audit} audit records purged.",
                tenantId, result.Archived, result.DisposalRequested, result.Disposed, result.EvidencePurged, result.AuditPurged);
    }
}
