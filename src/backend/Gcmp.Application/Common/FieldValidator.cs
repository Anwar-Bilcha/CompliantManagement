using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gcmp.Application.Localization;
using Gcmp.Application.Lookups;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Rules;
using Gcmp.SharedKernel;

namespace Gcmp.Application.Common;

/// <summary>
/// Centralised validation of configurable fields (complaint forms, workflow action forms).
/// Hidden fields (visibleWhen = false) are ignored and dropped; categorical values must belong
/// to the authorized option set; text is sanitised and length-checked; dates are checked against
/// business rules in the tenant's time zone.
/// </summary>
public sealed partial class FieldValidator(OptionValidator options, IClock clock)
{
    [GeneratedRegex(@"^\+?[0-9][0-9 ()\-]{6,19}$")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex("^[A-Za-z0-9_-]{20,100}$")]
    private static partial Regex UploadTokenRegex();

    public async Task<Dictionary<string, object?>> ValidateAsync(
        IReadOnlyList<FieldDef> fields, IReadOnlyDictionary<string, JsonElement> input, Labels labels,
        string errorPrefix, string valuePrefix, Func<string, object?> extraFacts, List<FieldError> errors, CancellationToken ct)
    {
        var raw = input.ToDictionary(kv => kv.Key, kv => RuleEngine.Normalize(kv.Value));
        object? Facts(string path) => path.StartsWith(valuePrefix) ? raw.GetValueOrDefault(path[valuePrefix.Length..]) : extraFacts(path);

        var result = new Dictionary<string, object?>();
        var today = TodayIn(labels.Config.Tenant.Timezone);

        foreach (var f in fields)
        {
            if (!RuleEngine.Evaluate(f.VisibleWhen, Facts)) continue;
            var name = errorPrefix + f.Key;
            input.TryGetValue(f.Key, out var element);
            var present = element.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)
                          && !(element.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(element.GetString()))
                          && !(element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 0)
                          && !(f.Type == "checkbox" && element.ValueKind == JsonValueKind.False && f.Required);

            if (!present)
            {
                if (f.Required) errors.Add(labels.Error(name, "required"));
                else if (f.Type == "checkbox") result[f.Key] = false;
                continue;
            }

            var value = await ValidateValueAsync(f, element, labels, name, raw, today, errors, ct);
            if (value is not null) result[f.Key] = value;
        }
        return result;
    }

    private async Task<object?> ValidateValueAsync(FieldDef f, JsonElement e, Labels labels, string name,
        IReadOnlyDictionary<string, object?> raw, DateOnly today, List<FieldError> errors, CancellationToken ct)
    {
        switch (f.Type)
        {
            case "text":
            case "textarea":
            case "email":
            case "phone":
            case "url":
            {
                if (e.ValueKind != JsonValueKind.String) { errors.Add(labels.Error(name, "invalidValue")); return null; }
                var text = Sanitize(e.GetString()!, multiline: f.Type == "textarea");
                var max = f.MaxLength ?? (f.Type == "textarea" ? 10000 : 1000);
                if (f.MinLength is { } min && text.Length < min) errors.Add(labels.Error(name, "minLength", Args("min", min)));
                if (text.Length > max) errors.Add(labels.Error(name, "maxLength", Args("max", max)));
                if (f.Pattern is not null && !Regex.IsMatch(text, f.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(200)))
                    errors.Add(new FieldError(name, "pattern", labels.TOrNull(f.PatternMessage) ?? labels.Message("pattern")));
                if (f.Type == "email" && !IsEmail(text)) errors.Add(labels.Error(name, "invalidEmail"));
                if (f.Type == "phone" && !PhoneRegex().IsMatch(text)) errors.Add(labels.Error(name, "invalidPhone"));
                if (f.Type == "url" && !(Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
                    errors.Add(labels.Error(name, "invalidUrl"));
                return text;
            }
            case "number":
            {
                decimal number;
                if (e.ValueKind == JsonValueKind.Number) number = e.GetDecimal();
                else if (e.ValueKind == JsonValueKind.String && decimal.TryParse(e.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)) number = parsed;
                else { errors.Add(labels.Error(name, "invalidNumber")); return null; }
                if (f.Min is { } mn && number < mn) errors.Add(labels.Error(name, "min", Args("min", mn)));
                if (f.Max is { } mx && number > mx) errors.Add(labels.Error(name, "max", Args("max", mx)));
                return number;
            }
            case "date":
            {
                if (!TryDate(e, out var date)) { errors.Add(labels.Error(name, "invalidDate")); return null; }
                CheckDateRules(f, date, labels, name, raw, today, errors);
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            case "datetime":
            {
                if (e.ValueKind != JsonValueKind.String || !DateTimeOffset.TryParse(e.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
                { errors.Add(labels.Error(name, "invalidDate")); return null; }
                return dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            }
            case "daterange":
            {
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("from", out var fe) || !e.TryGetProperty("to", out var te)
                    || !TryDate(fe, out var from) || !TryDate(te, out var to))
                { errors.Add(labels.Error(name, "invalidDate")); return null; }
                if (to < from) errors.Add(labels.Error(name, "dateBefore", Args("date", from.ToString("yyyy-MM-dd"))));
                CheckDateRules(f, to, labels, name, raw, today, errors);
                return new Dictionary<string, string> { ["from"] = from.ToString("yyyy-MM-dd"), ["to"] = to.ToString("yyyy-MM-dd") };
            }
            case "checkbox":
                if (e.ValueKind is JsonValueKind.True or JsonValueKind.False) return e.GetBoolean();
                errors.Add(labels.Error(name, "invalidValue"));
                return null;
            case "select":
            case "radio":
            {
                if (e.ValueKind != JsonValueKind.String) { errors.Add(labels.Error(name, "invalidOption")); return null; }
                var code = e.GetString()!;
                var parent = f.Options?.DependsOn is { } dep ? raw.GetValueOrDefault(dep)?.ToString() : null;
                if (f.Options is null || !await options.IsValidAsync(labels.Config, f.Options, code, parent, ct))
                { errors.Add(labels.Error(name, "invalidOption")); return null; }
                return code;
            }
            case "multiselect":
            {
                if (e.ValueKind != JsonValueKind.Array) { errors.Add(labels.Error(name, "invalidOption")); return null; }
                var codes = new List<string>();
                foreach (var item in e.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String || f.Options is null
                        || !await options.IsValidAsync(labels.Config, f.Options, item.GetString()!, null, ct))
                    { errors.Add(labels.Error(name, "invalidOption")); return null; }
                    if (!codes.Contains(item.GetString()!)) codes.Add(item.GetString()!);
                }
                if (f.Validation?.MinItems is { } minItems && codes.Count < minItems) errors.Add(labels.Error(name, "minItems", Args("min", minItems)));
                if (f.Validation?.MaxItems is { } maxItems && codes.Count > maxItems) errors.Add(labels.Error(name, "maxItems", Args("max", maxItems)));
                return codes;
            }
            case "file":
            {
                // Upload tokens of files staged before submission; the caller resolves them into stored files.
                var tokens = new List<string>();
                var items = e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().ToList() : [e];
                foreach (var item in items)
                {
                    if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } token || !UploadTokenRegex().IsMatch(token))
                    { errors.Add(labels.Error(name, "invalidValue")); return null; }
                    if (!tokens.Contains(token)) tokens.Add(token);
                }
                var limit = Labels.FileFieldLimit(f);
                if (tokens.Count > limit) { errors.Add(labels.Error(name, "tooManyFiles", Args("max", limit))); return null; }
                return tokens;
            }
            default:
                errors.Add(labels.Error(name, "invalidValue"));
                return null;
        }
    }

    private static void CheckDateRules(FieldDef f, DateOnly date, Labels labels, string name, IReadOnlyDictionary<string, object?> raw, DateOnly today, List<FieldError> errors)
    {
        if (Bound(f.Validation?.NotAfter, raw, today) is { } notAfter && date > notAfter)
            errors.Add(labels.Error(name, "dateAfter", Args("date", notAfter.ToString("yyyy-MM-dd"))));
        if (Bound(f.Validation?.NotBefore, raw, today) is { } notBefore && date < notBefore)
            errors.Add(labels.Error(name, "dateBefore", Args("date", notBefore.ToString("yyyy-MM-dd"))));
    }

    private static DateOnly? Bound(string? rule, IReadOnlyDictionary<string, object?> raw, DateOnly today)
    {
        if (rule is null) return null;
        if (rule == "today") return today;
        if (rule.StartsWith("field:"))
            return raw.GetValueOrDefault(rule[6..]) is string s && DateOnly.TryParseExact(s, "yyyy-MM-dd", out var d) ? d : null;
        return DateOnly.TryParseExact(rule, "yyyy-MM-dd", out var fixedDate) ? fixedDate : null;
    }

    private static bool TryDate(JsonElement e, out DateOnly date)
    {
        date = default;
        return e.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(e.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    public DateOnly TodayIn(string timezone)
    {
        var tz = TimeZoneInfo.TryFindSystemTimeZoneById(timezone, out var found) ? found : TimeZoneInfo.Utc;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, tz).DateTime);
    }

    /// <summary>Removes control characters (keeping line breaks in multi-line text) and trims. Unicode letters of any script are preserved.</summary>
    public static string Sanitize(string value, bool multiline)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Replace("\r\n", "\n"))
        {
            if (ch == '\n') { sb.Append(multiline ? '\n' : ' '); continue; }
            if (ch == '\t') { sb.Append(' '); continue; }
            if (char.IsControl(ch) || char.GetUnicodeCategory(ch) == UnicodeCategory.Format && ch != '\u200D' && ch != '\u200C') continue;
            sb.Append(ch);
        }
        return sb.ToString().Trim();
    }

    public static bool IsEmail(string value) =>
        value.Length <= 254 && MailAddress.TryCreate(value, out var address) && address.Address == value && value.Contains('.', StringComparison.Ordinal);

    public static bool IsPhone(string value) => PhoneRegex().IsMatch(value);

    private static Dictionary<string, object?> Args(string key, object? value) => new() { [key] = value };
}
