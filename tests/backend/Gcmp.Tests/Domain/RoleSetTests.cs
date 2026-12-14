using Gcmp.Application.Identity;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;

namespace Gcmp.Tests.Domain;

public class RoleSetTests
{
    private static readonly PlatformConfiguration Platform = ConfigurationFileLoader.LoadPlatform(TestPaths.ConfigurationRoot);

    private static RoleInfo Role(string code, bool active, params string[] permissions) =>
        new(Guid.NewGuid(), code, LocalizedText.Of("en", code), null, "assigned", false, active, permissions.ToHashSet());

    [Fact]
    public void Effective_permissions_combine_active_roles_and_ignore_platform_or_unknown_permissions()
    {
        var set = new TenantRoleSet([
            Role("clerk", true, "complaints.view", "tasks.view"),
            Role("viewer", true, "reports.view", "platform.tenants", "made.up"),
            Role("retired", false, "admin.users")
        ]);

        var permissions = set.PermissionsFor(["clerk", "viewer", "retired", "missing"], Platform);

        Assert.Equal(new HashSet<string> { "complaints.view", "tasks.view", "reports.view" }, permissions);
        Assert.Null(set.Active("retired"));
        Assert.NotNull(set.Get("retired"));
    }

    [Fact]
    public void Localized_names_round_trip_through_storage_without_blank_entries()
    {
        var json = LocalizedJson.Write(new LocalizedText { ["am"] = " መርማሪ ", ["EN"] = "Investigator", ["om"] = "  " });
        var back = LocalizedJson.Read(json)!;

        Assert.Equal("መርማሪ", back["am"]);
        Assert.Equal("Investigator", back["en"]);
        Assert.False(back.ContainsKey("om"));
        Assert.Null(LocalizedJson.WriteOrNull(new LocalizedText { ["en"] = "" }));
    }
}
