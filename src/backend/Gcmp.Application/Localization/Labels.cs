using Gcmp.Application.Common;
using Gcmp.Application.Identity;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.SharedKernel;

namespace Gcmp.Application.Localization;

/// <summary>Resolves configured codes into localized display values for one configuration version and language.</summary>
public sealed class Labels(TenantConfiguration config, string language)
{
    public TenantConfiguration Config { get; } = config;
    public string Language { get; } = language;
    public IReadOnlyList<string> Chain { get; } = config.LanguageChain(language);
    /// <summary>The tenant's roles from the database, when loaded; role names come from here before the configuration.</summary>
    public TenantRoleSet? RoleSet { get; init; }

    public string T(LocalizedText? text) => LocalizedTextResolver.Resolve(text, Chain);
    public string? TOrNull(LocalizedText? text) => LocalizedTextResolver.ResolveOrNull(text, Chain);

    public string Message(string key, IReadOnlyDictionary<string, object?>? args = null) => ServerMessages.Get(key, Chain, args);

    public FieldError Error(string field, string code, IReadOnlyDictionary<string, object?>? args = null) =>
        new(field, code, Message(code, args), args);

    public StatusRef Status(string code)
    {
        var s = Config.Status(code);
        return new StatusRef(code, s is null ? code : T(s.Label), s?.Tone ?? "neutral", s?.Icon);
    }

    public PriorityRef Priority(string code)
    {
        var p = Config.ListItem("priority", code);
        return new PriorityRef(code, p is null ? code : T(p.Label), p?.Tone ?? "neutral", p?.Rank ?? 0);
    }

    public CodeLabel ComplaintType(string code) => new(code, T(Config.ComplaintType(code)?.Label) is { Length: > 0 } l ? l : code);
    public CodeLabel Category(string code) => new(code, T(Config.Category(code)?.Label) is { Length: > 0 } l ? l : code);

    public CodeLabel? Subcategory(string category, string? code)
    {
        if (code is null) return null;
        var sub = Config.Category(category)?.Subcategories.FirstOrDefault(s => s.Code == code);
        return new CodeLabel(code, sub is null ? code : T(sub.Label));
    }

    public CodeLabel? Unit(string? code) => code is null ? null : new CodeLabel(code, Config.Unit(code) is { } u ? T(u.Name) : code);
    public CodeLabel? Role(string? code) => code is null ? null
        : new CodeLabel(code, RoleSet?.Get(code) is { } dbRole ? T(dbRole.Name) : Config.Role(code) is { } r ? T(r.Name) : code);
    public CodeLabel? ListItem(string list, string? code) => code is null ? null : new CodeLabel(code, Config.ListItem(list, code) is { } i ? T(i.Label) : code);

    public CodeLabel Stage(string workflow, string code)
    {
        var stage = Config.Workflow(workflow)?.Stage(code);
        return new CodeLabel(code, stage is null ? code : T(stage.Name));
    }

    public FieldDefinitionDto Field(FieldDef f) => new(
        f.Key, f.Type, T(f.Label), TOrNull(f.Help), TOrNull(f.Placeholder), f.Required,
        f.MinLength, f.MaxLength, f.Min, f.Max, f.Pattern, TOrNull(f.PatternMessage),
        f.Options is null ? null : new FieldOptionsDto(f.Options.List, f.Options.DependsOn, f.Options.Role, f.Options.Searchable, f.Options.UnitTypes),
        f.VisibleWhen,
        f.Validation is null ? null : new FieldValidationDto(f.Validation.NotAfter, f.Validation.NotBefore, f.Validation.MinItems, f.Validation.MaxItems),
        f.Group, f.EvidenceType, f.Multiple, f.Type == "file" ? FileFieldLimit(f) : f.MaxFiles);

    /// <summary>How many files a file field accepts.</summary>
    public static int FileFieldLimit(FieldDef f) => f.Multiple ? f.MaxFiles ?? 10 : 1;
}
