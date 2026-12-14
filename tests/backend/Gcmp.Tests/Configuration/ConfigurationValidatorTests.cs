using System.Text.Json.Nodes;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Validation;

namespace Gcmp.Tests.Configuration;

public class ConfigurationValidatorTests
{
    private static readonly PlatformConfiguration Platform = ConfigurationFileLoader.LoadPlatform(TestPaths.ConfigurationRoot);
    private static ConfigurationPackage Harari() => ConfigurationFileLoader.LoadPackage(TestPaths.TenantDirectory("harari-ag"));
    private static ValidationReport Validate(ConfigurationPackage p) => new ConfigurationValidator(Platform).Validate(p);

    private static void Edit(ConfigurationPackage p, string section, Action<JsonObject> edit) => edit(p.Sections[section].AsObject());

    [Fact]
    public void Duplicate_unit_codes_are_rejected()
    {
        var p = Harari();
        Edit(p, "organization", o => o["units"]!.AsArray().Add(o["units"]![1]!.DeepClone()));
        Assert.Contains(Validate(p).Errors, e => e.Code == "duplicate.identifier" && e.Section == "organization");
    }

    [Fact]
    public void Organization_cycles_are_rejected()
    {
        var p = Harari();
        Edit(p, "organization", o => o["units"]![0]!["parent"] = "COMPLAINT-OFFICE");
        Assert.Contains(Validate(p).Errors, e => e.Code == "hierarchy.cycle");
    }

    [Fact]
    public void Transition_to_unknown_stage_is_rejected()
    {
        var p = Harari();
        Edit(p, "workflows", o => o["workflows"]![0]!["transitions"]![0]!["to"] = "nowhere");
        Assert.Contains(Validate(p).Errors, e => e.Path.EndsWith(".to") && e.Code == "reference.invalid");
    }

    [Fact]
    public void Unknown_permission_is_rejected()
    {
        var p = Harari();
        Edit(p, "permissions", o => o["assignments"]!["registry-officer"]!.AsArray().Add("complaints.delete-everything"));
        Assert.Contains(Validate(p).Errors, e => e.Code == "permission.unknown");
    }

    [Fact]
    public void Platform_permissions_cannot_be_granted_to_tenant_roles()
    {
        var p = Harari();
        Edit(p, "permissions", o => o["assignments"]!["tenant-admin"]!.AsArray().Add("platform.tenants"));
        Assert.Contains(Validate(p).Errors, e => e.Code == "permission.platformOnly");
    }

    [Fact]
    public void Categorical_field_without_option_list_is_rejected()
    {
        var p = Harari();
        Edit(p, "complaint-categories", o => o["commonFields"]![0]!.AsObject().Remove("options"));
        Assert.Contains(Validate(p).Errors, e => e.Code == "field.options");
    }

    [Fact]
    public void Internal_placeholder_cannot_be_sent_by_sms()
    {
        var p = Harari();
        Edit(p, "notifications", o => o["templates"]![0]!["body"] = "Ref {ReferenceNumber} handled by {AssignedOfficerName}");
        Assert.Contains(Validate(p).Errors, e => e.Code == "placeholder.sensitive");
    }

    [Fact]
    public void Module_dependencies_are_enforced()
    {
        var p = Harari();
        Edit(p, "modules", o => o["enabled"] = new JsonArray("administration", "workflow", "complaint-registry", "appeals"));
        Assert.Contains(Validate(p).Errors, e => e.Code == "module.dependency");
    }

    [Fact]
    public void Dedicated_database_requires_connection_string_name()
    {
        var p = Harari();
        Edit(p, "tenant", o => o["deploymentMode"] = "DedicatedDatabase");
        Assert.Contains(Validate(p).Errors, e => e.Path == "connectionStringName");
    }

    [Fact]
    public void Executable_or_unknown_rule_operators_are_rejected()
    {
        var p = Harari();
        Edit(p, "workflows", o => o["workflows"]![0]!["transitions"]![6]!["condition"] = JsonNode.Parse("""{ "field": "complaint.priority", "op": "eval", "value": "System.Exit()" }"""));
        Assert.Contains(Validate(p).Errors, e => e.Code == "rule.invalid");
    }

    [Fact]
    public void Diff_matches_array_items_by_code()
    {
        var before = Harari();
        var after = before.Clone();
        Edit(after, "organization", o => o["units"]![2]!["name"]!["en"] = "Renamed team");
        var diff = ConfigurationDiff.Compare(before, after);
        var entry = Assert.Single(diff);
        Assert.Equal("units[COMPLAINT-INVESTIGATION].name.en", entry.Path);
        Assert.Equal("modified", entry.Change);
    }
}
