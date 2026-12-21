using System.Net;
using System.Net.Http.Json;

namespace Gcmp.Tests.Integration;

public class PlatformAdminBootstrapTests
{
    [Fact]
    public async Task Production_bootstrap_creates_a_platform_admin_that_can_sign_in()
    {
        using var factory = new GcmpApiFactory(
            environment: "Production",
            bootstrapAdminEnabled: true,
            bootstrapAdminUserName: "bootstrap.admin",
            bootstrapAdminFullName: "Bootstrap Administrator",
            bootstrapAdminEmail: "bootstrap@example.test",
            bootstrapAdminPassword: "Bootstrap!Password2026");
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/platform/auth/login",
            new { userName = "bootstrap.admin", password = "Bootstrap!Password2026" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Production_without_bootstrap_does_not_create_a_platform_admin()
    {
        using var factory = new GcmpApiFactory(environment: "Production");
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/platform/auth/login",
            new { userName = "bootstrap.admin", password = "Bootstrap!Password2026" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Production_bootstrap_rejects_a_password_that_does_not_meet_policy()
    {
        using var factory = new GcmpApiFactory(environment: "Production", bootstrapAdminEnabled: true,
            bootstrapAdminUserName: "bootstrap.admin", bootstrapAdminPassword: "weak");

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public void Development_rejects_production_admin_bootstrap_settings()
    {
        using var factory = new GcmpApiFactory(environment: "Development", bootstrapAdminEnabled: true,
            bootstrapAdminUserName: "bootstrap.admin", bootstrapAdminPassword: "Bootstrap!Password2026");

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }
}
