using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Domain;
using Gcmp.SharedKernel;

namespace Gcmp.Application.Administration;

/// <summary>
/// Adds audit records to the current unit of work so they are committed atomically with the audited change.
/// </summary>
public sealed class AuditService(ITenantDbContext db, ICurrentUser user, IClock clock)
{
    public void Record(string action, string entityType, string? entityId, object? details = null, Guid? userId = null, string? userName = null)
    {
        db.AuditRecords.Add(new AuditRecord
        {
            OccurredAt = clock.UtcNow,
            UserId = userId ?? user.UserId,
            UserName = userName ?? user.UserName,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details switch { null => null, string s => s, _ => JsonSerializer.Serialize(details, JsonDefaults.Options) },
            IpAddress = user.IpAddress
        });
    }
}
