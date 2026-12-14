using System.Globalization;
using System.Text.Json;
using Gcmp.Configuration.Model;

namespace Gcmp.Configuration.Rules;

/// <summary>
/// Controlled declarative rule engine. Supports a fixed set of operators over named facts;
/// it never executes code supplied through configuration.
/// </summary>
public static class RuleEngine
{
    public static readonly string[] Operators = ["eq", "neq", "in", "notIn", "gt", "gte", "lt", "lte", "exists", "notExists", "contains"];

    public static bool Evaluate(RuleCondition? condition, Func<string, object?> facts)
    {
        if (condition is null) return true;
        if (condition.All is { } all) return all.All(c => Evaluate(c, facts));
        if (condition.Any is { } any) return any.Any(c => Evaluate(c, facts));
        if (condition.Not is { } not) return !Evaluate(not, facts);
        if (condition.Field is null || condition.Op is null) return false;

        var fact = Normalize(facts(condition.Field));
        var value = condition.Value is { } v ? Normalize(v) : null;

        return condition.Op switch
        {
            "eq" => AreEqual(fact, value),
            "neq" => !AreEqual(fact, value),
            "in" => value is List<object?> list && list.Any(i => AreEqual(fact, i)),
            "notIn" => value is not List<object?> list2 || !list2.Any(i => AreEqual(fact, i)),
            "gt" => Compare(fact, value) is > 0,
            "gte" => Compare(fact, value) is >= 0,
            "lt" => Compare(fact, value) is < 0,
            "lte" => Compare(fact, value) is <= 0,
            "exists" => HasValue(fact),
            "notExists" => !HasValue(fact),
            "contains" => fact switch
            {
                List<object?> items => items.Any(i => AreEqual(i, value)),
                string s when value is string sub => s.Contains(sub, StringComparison.OrdinalIgnoreCase),
                _ => false
            },
            _ => false
        };
    }

    /// <summary>Structural validation used before a configuration can be activated.</summary>
    public static IEnumerable<string> Validate(RuleCondition? condition, Func<string, bool> isKnownField, string path = "")
    {
        if (condition is null) yield break;
        var shapes = (condition.All is not null ? 1 : 0) + (condition.Any is not null ? 1 : 0)
                     + (condition.Not is not null ? 1 : 0) + (condition.Field is not null ? 1 : 0);
        if (shapes != 1)
        {
            yield return $"{path}: a condition must use exactly one of 'all', 'any', 'not' or 'field'.";
            yield break;
        }
        if (condition.All is not null)
            for (var i = 0; i < condition.All.Count; i++)
                foreach (var e in Validate(condition.All[i], isKnownField, $"{path}.all[{i}]")) yield return e;
        if (condition.Any is not null)
            for (var i = 0; i < condition.Any.Count; i++)
                foreach (var e in Validate(condition.Any[i], isKnownField, $"{path}.any[{i}]")) yield return e;
        if (condition.Not is not null)
            foreach (var e in Validate(condition.Not, isKnownField, $"{path}.not")) yield return e;
        if (condition.Field is not null)
        {
            if (!isKnownField(condition.Field)) yield return $"{path}: unknown fact '{condition.Field}'.";
            if (condition.Op is null || !Operators.Contains(condition.Op)) yield return $"{path}: unsupported operator '{condition.Op}'.";
            else if (condition.Op is "in" or "notIn" && condition.Value is not { ValueKind: JsonValueKind.Array })
                yield return $"{path}: operator '{condition.Op}' requires an array value.";
            else if (condition.Op is not ("exists" or "notExists") && condition.Value is null)
                yield return $"{path}: operator '{condition.Op}' requires a value.";
        }
    }

    public static object? Normalize(object? value) => value switch
    {
        null => null,
        JsonElement e => FromJson(e),
        string s => s,
        bool b => b,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
        int or long or decimal or double or float => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
        IEnumerable<string> strings => strings.Cast<object?>().ToList(),
        System.Collections.IEnumerable items => items.Cast<object?>().Select(Normalize).ToList(),
        _ => value.ToString()
    };

    private static object? FromJson(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetDecimal(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => e.EnumerateArray().Select(x => FromJson(x)).ToList(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => e.GetRawText()
    };

    private static bool HasValue(object? v) => v switch
    {
        null => false,
        string s => s.Length > 0,
        List<object?> l => l.Count > 0,
        _ => true
    };

    private static bool AreEqual(object? a, object? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a is decimal da && b is decimal db) return da == db;
        if (a is bool ba && b is bool bb) return ba == bb;
        if (a is bool ba2 && b is string sb2) return bool.TryParse(sb2, out var pb) && pb == ba2;
        if (a is string sa2 && b is bool bb2) return bool.TryParse(sa2, out var pa) && pa == bb2;
        return string.Equals(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static int? Compare(object? a, object? b)
    {
        if (a is null || b is null) return null;
        if (a is decimal da && b is decimal db) return da.CompareTo(db);
        if (a is decimal && b is string sb && decimal.TryParse(sb, CultureInfo.InvariantCulture, out var pb)) return ((decimal)a).CompareTo(pb);
        if (a is string sa && b is decimal db2 && decimal.TryParse(sa, CultureInfo.InvariantCulture, out var pa)) return pa.CompareTo(db2);
        if (a is string s1 && b is string s2) return string.CompareOrdinal(s1, s2);
        return null;
    }
}
