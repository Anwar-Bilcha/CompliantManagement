using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gcmp.Tests.Integration;

/// <summary>A tenant package imported in production starts without users; the one-time bootstrap creates its first administrator.</summary>
public class TenantAdminBootstrapTests
{
    private const string AdminPassword = "Tenant!Bootstrap2026";

    private static Dictionary<string, string> Bootstrap(string tenantId = "harari-ag", string userName = "harari.admin", string password = AdminPassword) => new()
    {
        ["Bootstrap:TenantAdmin:Enabled"] = "true",
        ["Bootstrap:TenantAdmin:TenantId"] = tenantId,
        ["Bootstrap:TenantAdmin:UserName"] = userName,
        ["Bootstrap:TenantAdmin:FullName"] = "Harari Administrator",
        ["Bootstrap:TenantAdmin:Password"] = password
    };

    [Fact]
    public async Task Production_bootstrap_creates_a_tenant_administrator_once()
    {
        using var factory = new GcmpApiFactory(environment: "Production", settings: Bootstrap());

        var login = await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/auth/login", new { userName = "harari.admin", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.JsonAsync()).GetProperty("accessToken").GetString();
        var admin = factory.Client("harari-ag");
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var users = await admin.GetAsync("/api/v1/admin/users");
        Assert.Equal(HttpStatusCode.OK, users.StatusCode);
        Assert.Contains("harari.admin", await users.Content.ReadAsStringAsync());

        // A later start with the settings still present changes nothing.
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<Bootstrapper>().RunAsync(CancellationToken.None);
        await using var tenant = factory.Services.GetRequiredService<ITenantScopeFactory>().CreateScope("harari-ag");
        var db = tenant.Services.GetRequiredService<ITenantDbContext>();
        Assert.Equal(1, await db.Users.CountAsync());
        Assert.Equal(1, await db.AuditRecords.CountAsync(a => a.Action == "user.created"));
    }

    [Fact]
    public async Task Production_import_without_bootstrap_has_no_tenant_users()
    {
        using var factory = new GcmpApiFactory(environment: "Production");

        var login = await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/auth/login", new { userName = "harari.admin", password = AdminPassword });

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Theory]
    [InlineData("harari-ag", "harari.admin", "weak")]
    [InlineData("no-such-tenant", "harari.admin", AdminPassword)]
    [InlineData("harari-ag", "Bad Name", AdminPassword)]
    public void Production_bootstrap_refuses_to_start_when_misconfigured(string tenantId, string userName, string password)
    {
        using var factory = new GcmpApiFactory(environment: "Production", settings: Bootstrap(tenantId, userName, password));

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public void Development_rejects_tenant_admin_bootstrap_settings()
    {
        using var factory = new GcmpApiFactory(environment: "Development", settings: Bootstrap());

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }
}
