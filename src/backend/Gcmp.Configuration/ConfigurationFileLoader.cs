using System.Text.Json;
using System.Text.Json.Nodes;
using Gcmp.Configuration.Model;
using Gcmp.SharedKernel;

namespace Gcmp.Configuration;

/// <summary>Reads platform and tenant configuration from the on-disk configuration directory.</summary>
public static class ConfigurationFileLoader
{
    private static readonly JsonDocumentOptions DocOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".svg"] = "image/svg+xml", [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg",
        [".ico"] = "image/x-icon", [".webp"] = "image/webp", [".ttf"] = "font/ttf", [".otf"] = "font/otf"
    };

    public static PlatformConfiguration LoadPlatform(string configurationRoot)
    {
        var dir = Path.Combine(configurationRoot, "platform");
        return new PlatformConfiguration
        {
            Platform = Read<PlatformSection>(dir, "platform.json"),
            Features = Read<FeatureCatalog>(dir, "feature-catalog.json"),
            Permissions = Read<PermissionCatalog>(dir, "permission-catalog.json"),
            Security = Read<SecurityDefaults>(dir, "security-defaults.json"),
            Notifications = Read<NotificationCatalog>(dir, "notification-catalog.json")
        };
    }

    public static ConfigurationPackage LoadPackage(string directory)
    {
        var package = new ConfigurationPackage();
        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            var node = JsonNode.Parse(File.ReadAllText(file), documentOptions: DocOptions)
                       ?? throw new InvalidOperationException($"{file} is empty.");
            package.Sections[Path.GetFileNameWithoutExtension(file)] = node;
        }
        var assets = Path.Combine(directory, "assets");
        if (Directory.Exists(assets))
            foreach (var file in Directory.EnumerateFiles(assets))
            {
                var ext = Path.GetExtension(file);
                if (!ContentTypes.TryGetValue(ext, out var contentType)) continue;
                package.Assets[$"assets/{Path.GetFileName(file)}"] = new ConfigAsset(contentType, Convert.ToBase64String(File.ReadAllBytes(file)));
            }
        return package;
    }

    public static IEnumerable<string> TenantDirectories(string configurationRoot)
    {
        var dir = Path.Combine(configurationRoot, "tenants");
        return Directory.Exists(dir) ? Directory.EnumerateDirectories(dir) : [];
    }

    public static IEnumerable<string> TemplateDirectories(string configurationRoot)
    {
        var dir = Path.Combine(configurationRoot, "templates");
        return Directory.Exists(dir) ? Directory.EnumerateDirectories(dir) : [];
    }

    private static T Read<T>(string dir, string file) where T : new()
    {
        var path = Path.Combine(dir, file);
        if (!File.Exists(path)) throw new FileNotFoundException($"Platform configuration file missing: {path}");
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonDefaults.Options) ?? new T();
    }
}
