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

    /// <summary>
    /// Every event a workflow raises is configured, reaches its recipients by email and SMS, and has a template for each
    /// channel and recipient (staff also get it in-app). Templates exist in the tenant's default language and in English.
    /// </summary>
    [Theory]
    [MemberData(nameof(Packages))]
    public void Every_raised_event_is_delivered_by_email_and_sms(string relativeDirectory)
    {
        var package = ConfigurationFileLoader.LoadPackage(Path.Combine(TestPaths.ConfigurationRoot, relativeDirectory));
        var report = new ConfigurationValidator(Platform).Validate(package);
        Assert.DoesNotContain(report.Warnings, w => w.Code == "template.missing");

        var (config, _) = TenantConfigurationFactory.Build(package, Guid.Empty, 0);
        var raised = config.Workflows.Workflows.SelectMany(w => w.Transitions).SelectMany(t => t.Notify)
            .Concat(["complaint-submitted", "deadline-approaching", "deadline-exceeded"]).Distinct().ToList();
        var languages = new[] { config.Tenant.DefaultLanguage, "en" }.Where(config.Tenant.SupportedLanguages.Contains).Distinct().ToList();
        foreach (var code in raised)
        {
            var ev = config.Notifications.Events.FirstOrDefault(e => e.Code == code);
            Assert.True(ev is { Enabled: true }, $"Event {code} is raised by a workflow but not enabled in notifications.json.");
            Assert.Contains("email", ev!.Channels);
            Assert.Contains("sms", ev.Channels);
            foreach (var channel in ev.Channels)
            foreach (var recipient in ev.Recipients.Where(r => channel != "in-app" || r != "complainant"))
            foreach (var language in languages)
                Assert.True(config.Notifications.Templates.Any(t => t.Event == code && t.Channel == channel && t.Language == language && t.Recipients.Contains(recipient)),
                    $"{relativeDirectory}: no {channel} template in '{language}' for {recipient} on {code}.");
        }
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
