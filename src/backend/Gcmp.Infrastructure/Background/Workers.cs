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

    /// <summary>Sends up to 50 due messages of one tenant. <paramref name="services"/> must belong to that tenant's scope.</summary>
    public static async Task DeliverPendingAsync(IServiceProvider services, string tenantId, ILogger logger, CancellationToken ct)
    {
        var db = services.GetRequiredService<ITenantDbContext>();
        var clock = services.GetRequiredService<IClock>();
        var now = clock.UtcNow;
        var pending = await db.NotificationMessages.Where(m => m.Status == DeliveryStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.CreatedAt).Take(50).ToListAsync(ct);
        if (pending.Count == 0) return;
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
        }
        await db.SaveChangesAsync(ct);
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
                task.WarningSentAt = now;
                await dispatcher.RaiseAsync("deadline-approaching", task.Complaint, config, new NotificationContext(), ct);
            }
        }
        if (tasks.Count > 0) await db.SaveChangesAsync(ct);
    }
}
