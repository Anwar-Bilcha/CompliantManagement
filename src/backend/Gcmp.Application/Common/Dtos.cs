namespace Gcmp.Application.Common;

public sealed record CodeLabel(string Code, string Label);
public sealed record OptionDto(string Value, string Label, string? Parent = null, string? Description = null, string? Tone = null);
public sealed record StatusRef(string Code, string Label, string Tone, string? Icon);
public sealed record PriorityRef(string Code, string Label, string Tone, int Rank);
public sealed record UserRef(Guid Id, string Name);

public sealed record FieldOptionsDto(string List, string? DependsOn, string? Role, bool Searchable, IReadOnlyList<string>? UnitTypes = null);
public sealed record FieldValidationDto(string? NotAfter, string? NotBefore, int? MinItems, int? MaxItems);

/// <summary>A configured form field. File fields add the slot's evidence type and how many files it takes.</summary>
public sealed record FieldDefinitionDto(
    string Key, string Type, string Label, string? Help, string? Placeholder, bool Required,
    int? MinLength, int? MaxLength, decimal? Min, decimal? Max, string? Pattern, string? PatternMessage,
    FieldOptionsDto? Options, object? VisibleWhen, FieldValidationDto? Validation,
    string? Group = null, string? EvidenceType = null, bool Multiple = false, int? MaxFiles = null);
