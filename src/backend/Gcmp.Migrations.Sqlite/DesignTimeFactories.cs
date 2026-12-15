using Gcmp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Design;

namespace Gcmp.Migrations.Sqlite;

/// <summary>Lets the EF Core tools build the contexts for this provider without starting the web host.</summary>
public sealed class PlatformDesignTimeFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args) => DatabaseContexts.Platform("Sqlite", DatabaseContexts.DesignTimeConnection("Sqlite"));
}

public sealed class TenantDesignTimeFactory : IDesignTimeDbContextFactory<TenantDbContext>
{
    public TenantDbContext CreateDbContext(string[] args) => DatabaseContexts.Tenant("Sqlite", DatabaseContexts.DesignTimeConnection("Sqlite"));
}
