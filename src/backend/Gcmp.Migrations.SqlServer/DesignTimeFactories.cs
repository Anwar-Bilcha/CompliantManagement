using Gcmp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Design;

namespace Gcmp.Migrations.SqlServer;

/// <summary>Lets the EF Core tools build the contexts for this provider without starting the web host.</summary>
public sealed class PlatformDesignTimeFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args) => DatabaseContexts.Platform("SqlServer", DatabaseContexts.DesignTimeConnection("SqlServer"));
}

public sealed class TenantDesignTimeFactory : IDesignTimeDbContextFactory<TenantDbContext>
{
    public TenantDbContext CreateDbContext(string[] args) => DatabaseContexts.Tenant("SqlServer", DatabaseContexts.DesignTimeConnection("SqlServer"));
}
