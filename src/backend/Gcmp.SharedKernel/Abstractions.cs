namespace Gcmp.SharedKernel;

/// <summary>Marks an entity owned by a tenant. Tenant isolation is enforced by the persistence layer.</summary>
public interface ITenantOwned
{
    string TenantId { get; set; }
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
