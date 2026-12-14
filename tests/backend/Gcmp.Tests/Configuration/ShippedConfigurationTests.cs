using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Validation;

namespace Gcmp.Tests.Configuration;

/// <summary>Every configuration package shipped in the repository must pass validation.</summary>
public class ShippedConfigurationTests
{
    private static readonly PlatformConfiguration Platform = ConfigurationFileLoader.LoadPlatform(TestPaths.ConfigurationRoot);

    public static IEnumerable<object[]> Packages() =>
        ConfigurationFileLoader.TenantDirectories(TestPaths.ConfigurationRoot)
            .Concat(ConfigurationFileLoader.TemplateDirectories(TestPaths.ConfigurationRoot))
            .Select(d => new object[] { Path.GetRelativePath(TestPaths.ConfigurationRoot, d) });

    [Theory]
    [MemberData(nameof(Packages))]
    public void Shipped_package_is_valid(string relativeDirectory)
    {
        var package = ConfigurationFileLoader.LoadPackage(Path.Combine(TestPaths.ConfigurationRoot, relativeDirectory));
        var report = new ConfigurationValidator(Platform).Validate(package);
        Assert.True(report.IsValid, string.Join(Environment.NewLine, report.Errors.Select(e => $"{e.Section} {e.Path}: {e.Message}")));
    }

    /// <summary>Permission and module names are shown to end users when they build roles, so every interface language needs them.</summary>
    [Fact]
    public void Permissions_and_modules_are_named_in_every_interface_language()
    {
        var languages = Platform.Platform.Languages.Where(l => l.UiResources).Select(l => l.Code).ToList();
        Assert.NotEmpty(languages);
        foreach (var p in Platform.Permissions.Permissions)
            foreach (var language in languages)
            {
                Assert.False(string.IsNullOrWhiteSpace(p.Name.GetValueOrDefault(language)), $"Permission {p.Code} has no name in {language}.");
                Assert.False(string.IsNullOrWhiteSpace(p.Description?.GetValueOrDefault(language)), $"Permission {p.Code} has no description in {language}.");
            }
        foreach (var m in Platform.Features.Modules)
            foreach (var language in languages)
                Assert.False(string.IsNullOrWhiteSpace(m.Name.GetValueOrDefault(language)), $"Module {m.Code} has no name in {language}.");
        var moduleCodes = Platform.Features.Modules.Select(m => m.Code).ToHashSet();
        Assert.All(Platform.Permissions.Permissions.Where(p => p.Scope != "platform"), p => Assert.Contains(p.Module, moduleCodes));
        Assert.Equal(Platform.Permissions.Permissions.Count, Platform.Permissions.Permissions.Select(p => p.Code).Distinct().Count());
    }
}
