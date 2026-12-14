using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gcmp.SharedKernel;

namespace Gcmp.Configuration;

public sealed record ConfigAsset(string ContentType, string Base64)
{
    public byte[] Bytes() => Convert.FromBase64String(Base64);
}

/// <summary>
/// A complete, self-contained tenant configuration package: one JSON node per section
/// (file name without extension) plus small binary assets such as the logo.
/// This is the unit that is versioned, validated, approved and activated.
/// </summary>
public sealed class ConfigurationPackage
{
    public Dictionary<string, JsonNode> Sections { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ConfigAsset> Assets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string Serialize()
    {
        var root = new JsonObject
        {
            ["sections"] = new JsonObject(Sections.OrderBy(s => s.Key)
                .Select(s => KeyValuePair.Create(s.Key, (JsonNode?)s.Value.DeepClone()))),
            ["assets"] = new JsonObject(Assets.OrderBy(a => a.Key)
                .Select(a => KeyValuePair.Create(a.Key, (JsonNode?)new JsonObject
                {
                    ["contentType"] = a.Value.ContentType,
                    ["base64"] = a.Value.Base64
                })))
        };
        return root.ToJsonString(JsonDefaults.Options);
    }

    public static ConfigurationPackage Deserialize(string json)
    {
        var package = new ConfigurationPackage();
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })?.AsObject()
                   ?? throw new InvalidOperationException("Configuration package is empty.");
        if (root["sections"] is JsonObject sections)
            foreach (var (key, node) in sections)
                if (node is not null) package.Sections[key] = node.DeepClone();
        if (root["assets"] is JsonObject assets)
            foreach (var (key, node) in assets)
                if (node is JsonObject a)
                    package.Assets[key] = new ConfigAsset(a["contentType"]?.GetValue<string>() ?? "application/octet-stream",
                        a["base64"]?.GetValue<string>() ?? "");
        return package;
    }

    public ConfigurationPackage Clone() => Deserialize(Serialize());

    public string Checksum()
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Serialize()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
