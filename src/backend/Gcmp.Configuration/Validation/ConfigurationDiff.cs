using System.Text.Json.Nodes;

namespace Gcmp.Configuration.Validation;

public sealed record ConfigDiffEntry(string Section, string Path, string Change, string? Before, string? After);

/// <summary>
/// Produces a human-readable difference summary between two configuration packages.
/// Arrays of objects carrying a "code" or "key" are matched by identifier so that
/// re-ordering does not show up as a change.
/// </summary>
public static class ConfigurationDiff
{
    private const int MaxValueLength = 300;

    public static List<ConfigDiffEntry> Compare(ConfigurationPackage before, ConfigurationPackage after)
    {
        var result = new List<ConfigDiffEntry>();
        foreach (var section in before.Sections.Keys.Union(after.Sections.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(x => x))
        {
            before.Sections.TryGetValue(section, out var b);
            after.Sections.TryGetValue(section, out var a);
            CompareNode(section, "", b, a, result);
        }
        foreach (var asset in before.Assets.Keys.Union(after.Assets.Keys, StringComparer.OrdinalIgnoreCase))
        {
            before.Assets.TryGetValue(asset, out var b);
            after.Assets.TryGetValue(asset, out var a);
            if (b is null) result.Add(new("assets", asset, "added", null, a!.ContentType));
            else if (a is null) result.Add(new("assets", asset, "removed", b.ContentType, null));
            else if (a.Base64 != b.Base64) result.Add(new("assets", asset, "modified", "previous file", "new file"));
        }
        return result;
    }

    private static void CompareNode(string section, string path, JsonNode? before, JsonNode? after, List<ConfigDiffEntry> result)
    {
        if (before is null && after is null) return;
        if (before is null) { result.Add(new(section, Display(path), "added", null, Text(after))); return; }
        if (after is null) { result.Add(new(section, Display(path), "removed", Text(before), null)); return; }

        switch (before, after)
        {
            case (JsonObject bo, JsonObject ao):
                foreach (var key in bo.Select(p => p.Key).Union(ao.Select(p => p.Key)))
                    CompareNode(section, Join(path, key), bo[key], ao[key], result);
                break;
            case (JsonArray ba, JsonArray aa) when IsKeyed(ba) && IsKeyed(aa):
                var bmap = ba.OfType<JsonObject>().GroupBy(Id).ToDictionary(g => g.Key, g => g.First());
                var amap = aa.OfType<JsonObject>().GroupBy(Id).ToDictionary(g => g.Key, g => g.First());
                foreach (var id in bmap.Keys.Union(amap.Keys))
                {
                    bmap.TryGetValue(id, out var bi);
                    amap.TryGetValue(id, out var ai);
                    CompareNode(section, $"{path}[{id}]", bi, ai, result);
                }
                break;
            default:
                if (!JsonNode.DeepEquals(before, after))
                    result.Add(new(section, Display(path), "modified", Text(before), Text(after)));
                break;
        }
    }

    private static bool IsKeyed(JsonArray array) =>
        array.Count > 0 && array.All(n => n is JsonObject o && (o["code"] is JsonValue || o["key"] is JsonValue || o["date"] is JsonValue));

    private static string Id(JsonObject o) =>
        o["code"]?.ToString() ?? o["key"]?.ToString() ?? o["date"]?.ToString() ?? "?";

    private static string Join(string path, string key) => path.Length == 0 ? key : $"{path}.{key}";
    private static string Display(string path) => path.Length == 0 ? "$" : path;

    private static string? Text(JsonNode? node)
    {
        if (node is null) return null;
        var text = node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node.ToJsonString();
        return text.Length > MaxValueLength ? text[..MaxValueLength] + "…" : text;
    }
}
