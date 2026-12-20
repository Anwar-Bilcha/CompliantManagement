using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gcmp.Configuration.Model;

/// <summary>A text value per language code, e.g. { "en": "Closed", "am": "ተዘግቷል" }.</summary>
public sealed class LocalizedText : Dictionary<string, string>
{
    public LocalizedText() : base(StringComparer.OrdinalIgnoreCase) { }
    public LocalizedText(IDictionary<string, string> values) : base(values, StringComparer.OrdinalIgnoreCase) { }

    public static LocalizedText Of(string language, string value) => new() { [language] = value };
}

/// <summary>
/// Declarative condition. Exactly one shape is used: all / any / not / (field, op, value).
/// Conditions are data, never executable code.
/// </summary>
public sealed class RuleCondition
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<RuleCondition>? All { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<RuleCondition>? Any { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RuleCondition? Not { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Field { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Op { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Value { get; set; }
}

public sealed class FieldOptionsDef
{
    public string List { get; set; } = "";
    public string? DependsOn { get; set; }
    public string? Role { get; set; }
    public bool Searchable { get; set; }
    /// <summary>For the organization-units list: only units of these types are offered (e.g. branch-office).</summary>
    public List<string>? UnitTypes { get; set; }
}

public sealed class FieldValidationDef
{
    public string? NotAfter { get; set; }
    public string? NotBefore { get; set; }
    public int? MinItems { get; set; }
    public int? MaxItems { get; set; }
}

/// <summary>Configurable form field used by complaint forms, workflow action forms and dynamic forms.</summary>
public sealed class FieldDef
{
    public string Key { get; set; } = "";
    public string Type { get; set; } = "text";
    public LocalizedText Label { get; set; } = new();
    public LocalizedText? Help { get; set; }
    public LocalizedText? Placeholder { get; set; }
    public bool Required { get; set; }
    public int? MinLength { get; set; }
    public int? MaxLength { get; set; }
    public decimal? Min { get; set; }
    public decimal? Max { get; set; }
    public string? Pattern { get; set; }
    public LocalizedText? PatternMessage { get; set; }
    public FieldOptionsDef? Options { get; set; }
    public RuleCondition? VisibleWhen { get; set; }
    public FieldValidationDef? Validation { get; set; }
    /// <summary>all | public | staff</summary>
    public string Audience { get; set; } = "all";
    /// <summary>Optional binding of a workflow action value to a complaint attribute (priority, closureReason).</summary>
    public string? Bind { get; set; }
    /// <summary>Complaint forms: the field group (complaint-categories.json fieldGroups) the field is shown in.</summary>
    public string? Group { get; set; }
    /// <summary>File fields: the evidence type given to the files uploaded in this slot.</summary>
    public string? EvidenceType { get; set; }
    /// <summary>File fields: more than one file may be attached.</summary>
    public bool Multiple { get; set; }
    /// <summary>File fields: the most files the slot accepts (default 1, or the upload policy limit when multiple).</summary>
    public int? MaxFiles { get; set; }
    /// <summary>Statistical value that is kept when personal data is disposed of at the end of the retention period.</summary>
    public bool Retain { get; set; }

    public static readonly string[] Types =
        ["text", "textarea", "number", "date", "daterange", "datetime", "select", "multiselect", "checkbox", "radio", "email", "phone", "url", "file"];

    public static readonly string[] Bindings = ["priority", "closureReason"];

    public bool IsCategorical => Type is "select" or "multiselect" or "radio";

    /// <summary>A copy with a different required flag (configuration objects are shared and must not be changed).</summary>
    public FieldDef WithRequired(bool required)
    {
        var copy = (FieldDef)MemberwiseClone();
        copy.Required = required;
        return copy;
    }
}
