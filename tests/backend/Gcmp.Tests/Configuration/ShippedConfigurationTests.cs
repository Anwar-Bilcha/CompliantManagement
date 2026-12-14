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
}
