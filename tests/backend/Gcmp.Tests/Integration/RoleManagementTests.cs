using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gcmp.Configuration;

namespace Gcmp.Tests.Integration;

/// <summary>Seeded permissions, roles built from them by administrators, and their effect on users.</summary>
public class RoleManagementTests(GcmpApiFactory factory) : IClassFixture<GcmpApiFactory>
{
    private const string Tenant = "harari-ag";

    private static IEnumerable<string> Fields(JsonElement problem) =>
        problem.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(x => x.GetProperty("field").GetString()!) : [];

    private static async Task<JsonElement> RoleAsync(HttpClient admin, string code)
    {
        var list = await (await admin.GetAsync($"/api/v1/admin/roles?search={code}&pageSize=100")).JsonAsync();
        return list.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("code").GetString() == code);
    }

    private static async Task<HashSet<string>> PermissionsOfAsync(HttpClient user) =>
        (await (await user.GetAsync("/api/v1/me")).JsonAsync()).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToHashSet();

    [Fact]
    public async Task Seeded_permissions_are_grouped_by_module_in_the_user_language()
    {
        var platform = ConfigurationFileLoader.LoadPlatform(TestPaths.ConfigurationRoot);
        var amharic = await factory.LoginAsync(Tenant, "admin", "am");
        var groups = await (await amharic.GetAsync("/api/v1/admin/roles/permissions")).JsonAsync();

        var codes = groups.EnumerateArray().SelectMany(g => g.GetProperty("permissions").EnumerateArray().Select(p => p.GetProperty("code").GetString()!)).ToList();
        var tenantPermissions = platform.Permissions.Permissions.Where(p => p.Scope != "platform").Select(p => p.Code).ToList();
        Assert.Equal(tenantPermissions.Order(), codes.Order());
        Assert.DoesNotContain("platform.tenants", codes);

        var administration = groups.EnumerateArray().First();
        Assert.Equal("administration", administration.GetProperty("module").GetProperty("code").GetString());
        Assert.Equal("አስተዳደር", administration.GetProperty("module").GetProperty("label").GetString());
        var manageUsers = administration.GetProperty("permissions").EnumerateArray().Single(p => p.GetProperty("code").GetString() == "admin.users");
        Assert.Equal("ተጠቃሚዎችን ማስተዳደር", manageUsers.GetProperty("label").GetString());

        var english = await factory.LoginAsync(Tenant, "admin", "en");
        var en = await (await english.GetAsync("/api/v1/admin/roles/permissions")).JsonAsync();
        Assert.Equal("Administration", en[0].GetProperty("module").GetProperty("label").GetString());
        Assert.Equal("Manage users", en[0].GetProperty("permissions").EnumerateArray().Single(p => p.GetProperty("code").GetString() == "admin.users").GetProperty("label").GetString());
    }

    [Fact]
    public async Task Configuration_roles_are_seeded_as_system_roles()
    {
        var admin = await factory.LoginAsync(Tenant, "admin");
        var investigator = await RoleAsync(admin, "investigator");
        Assert.True(investigator.GetProperty("isSystem").GetBoolean());
        Assert.True(investigator.GetProperty("isActive").GetBoolean());
        Assert.Equal(8, investigator.GetProperty("permissionCount").GetInt32());
        Assert.Equal("Investigator", investigator.GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_new_role_grants_exactly_the_chosen_permissions_until_it_is_deactivated()
    {
        var admin = await factory.LoginAsync(Tenant, "admin");
        var created = await admin.PostAsJsonAsync("/api/v1/admin/roles", new
        {
            code = "intake-clerk",
            name = new Dictionary<string, string> { ["am"] = "የመቀበያ ሠራተኛ", ["en"] = "Intake clerk" },
            scope = "unit",
            permissions = new[] { "complaints.view", "complaints.create", "tasks.view" }
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var role = await created.JsonAsync();
        Assert.False(role.GetProperty("isSystem").GetBoolean());
        Assert.Equal("Intake clerk", role.GetProperty("displayName").GetString());

        // The role can be picked for a user, and the user receives its permissions.
        var options = await (await admin.GetAsync("/api/v1/lookups/roles?pageSize=100")).JsonAsync();
        Assert.Contains(options.GetProperty("items").EnumerateArray(), o => o.GetProperty("value").GetString() == "intake-clerk");
        var user = await admin.PostAsJsonAsync("/api/v1/admin/users", new
        {
            userName = "clerk1", fullName = "Intake Clerk One", roles = new[] { "intake-clerk" }, unit = "COMPLAINT-OFFICE", password = GcmpApiFactory.Password
        });
        Assert.Equal(HttpStatusCode.OK, user.StatusCode);
        var clerk = await factory.LoginAsync(Tenant, "clerk1");
        Assert.Equal(new HashSet<string> { "complaints.view", "complaints.create", "tasks.view" }, await PermissionsOfAsync(clerk));
        Assert.Equal(HttpStatusCode.OK, (await clerk.GetAsync("/api/v1/complaints")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync("/api/v1/admin/users")).StatusCode);

        // Deactivating the role withdraws its permissions immediately and hides it from the role picker.
        var deactivated = await admin.PostAsJsonAsync($"/api/v1/admin/roles/{role.GetProperty("id").GetString()}/deactivate",
            new { concurrencyStamp = role.GetProperty("concurrencyStamp").GetString() });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        Assert.Empty(await PermissionsOfAsync(clerk));
        options = await (await admin.GetAsync("/api/v1/lookups/roles?pageSize=100")).JsonAsync();
        Assert.DoesNotContain(options.GetProperty("items").EnumerateArray(), o => o.GetProperty("value").GetString() == "intake-clerk");
    }

    [Fact]
    public async Task Changing_a_system_role_changes_what_its_holders_can_do()
    {
        var admin = await factory.LoginAsync(Tenant, "admin");
        var auditor = await factory.LoginAsync(Tenant, "auditor");
        Assert.Contains("audit.view", await PermissionsOfAsync(auditor));

        var summary = await RoleAsync(admin, "legal-auditor");
        var detail = await (await admin.GetAsync($"/api/v1/admin/roles/{summary.GetProperty("id").GetString()}")).JsonAsync();
        var permissions = detail.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).Where(p => p != "audit.view").ToList();
        var updated = await admin.PutAsJsonAsync($"/api/v1/admin/roles/{detail.GetProperty("id").GetString()}", new
        {
            name = detail.GetProperty("name"), description = detail.GetProperty("description"), scope = detail.GetProperty("scope").GetString(),
            permissions, concurrencyStamp = detail.GetProperty("concurrencyStamp").GetString()
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.DoesNotContain("audit.view", await PermissionsOfAsync(auditor));
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync("/api/v1/admin/audit")).StatusCode);

        // Saving again with the old stamp is refused: someone else changed the role in between.
        var stale = await admin.PutAsJsonAsync($"/api/v1/admin/roles/{detail.GetProperty("id").GetString()}", new
        {
            name = detail.GetProperty("name"), scope = "tenant", permissions, concurrencyStamp = detail.GetProperty("concurrencyStamp").GetString()
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task Invalid_roles_are_rejected_field_by_field()
    {
        var admin = await factory.LoginAsync(Tenant, "admin");

        // Only English given: the tenant's default language (Amharic) is required; bad code; no permissions.
        var missing = await admin.PostAsJsonAsync("/api/v1/admin/roles", new
        {
            code = "X", name = new Dictionary<string, string> { ["en"] = "Something" }, scope = "everyone", permissions = Array.Empty<string>()
        });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(new[] { "code", "name.am", "permissions", "scope" }, Fields(await missing.JsonAsync()).Order());

        // Platform permissions, unknown permissions, an existing code and an existing name are refused.
        var invalid = await admin.PostAsJsonAsync("/api/v1/admin/roles", new
        {
            code = "investigator", name = new Dictionary<string, string> { ["am"] = "መርማሪ" }, scope = "assigned",
            permissions = new[] { "complaints.view", "platform.tenants", "made.up" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = (await invalid.JsonAsync()).GetProperty("errors").EnumerateArray().ToList();
        Assert.Contains(errors, e => e.GetProperty("field").GetString() == "code" && e.GetProperty("code").GetString() == "duplicateRoleCode");
        Assert.Contains(errors, e => e.GetProperty("field").GetString() == "name.am" && e.GetProperty("code").GetString() == "duplicateRoleName");
        Assert.Contains(errors, e => e.GetProperty("field").GetString() == "permissions" && e.GetProperty("code").GetString() == "invalidOption");
    }

    [Fact]
    public async Task Administrators_cannot_lock_themselves_out_or_switch_off_workflow_roles()
    {
        var admin = await factory.LoginAsync(Tenant, "admin");
        var summary = await RoleAsync(admin, "tenant-admin");
        var detail = await (await admin.GetAsync($"/api/v1/admin/roles/{summary.GetProperty("id").GetString()}")).JsonAsync();
        var id = detail.GetProperty("id").GetString();

        var lockout = await admin.PutAsJsonAsync($"/api/v1/admin/roles/{id}", new
        {
            name = detail.GetProperty("name"), scope = detail.GetProperty("scope").GetString(),
            permissions = detail.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Where(p => p != "admin.roles"),
            concurrencyStamp = detail.GetProperty("concurrencyStamp").GetString()
        });
        Assert.Equal(HttpStatusCode.BadRequest, lockout.StatusCode);
        var lockoutErrors = (await lockout.JsonAsync()).GetProperty("errors").EnumerateArray();
        Assert.Contains(lockoutErrors, e => e.GetProperty("code").GetString() == "roleSelfLockout");

        var deactivate = await admin.PostAsJsonAsync($"/api/v1/admin/roles/{id}/deactivate", new { concurrencyStamp = detail.GetProperty("concurrencyStamp").GetString() });
        Assert.Equal(HttpStatusCode.BadRequest, deactivate.StatusCode);
        Assert.Equal("role.system", (await deactivate.JsonAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Only_holders_of_the_role_management_permission_can_manage_roles()
    {
        var registry = await factory.LoginAsync(Tenant, "registry");
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.GetAsync("/api/v1/admin/roles")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.GetAsync("/api/v1/admin/roles/permissions")).StatusCode);
        var create = await registry.PostAsJsonAsync("/api/v1/admin/roles", new { code = "sneaky", name = new { am = "ሚና" }, scope = "tenant", permissions = new[] { "admin.users" } });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

        // Roles of one tenant are invisible to another.
        var municipal = await factory.LoginAsync("demo-municipality", "admin");
        var list = await (await municipal.GetAsync("/api/v1/admin/roles?pageSize=100")).JsonAsync();
        Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(), r => r.GetProperty("code").GetString() == "investigator");
    }
}
