using System.Text.Json;
using System.Text.RegularExpressions;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Common;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Gcmp.Application.Platform;

public sealed record IntegrationProviderDto(string Code, bool Delivers, IReadOnlyList<IntegrationFieldDef> Fields);
public sealed record IntegrationChannelDto(string Channel, List<IntegrationProviderDto> Providers);
public sealed record IntegrationScopeDto(string Scope, string Name, string? Status);
public sealed record IntegrationOverviewItem(string Scope, string Channel, string Provider, string Source, bool HasOverride, bool? OverrideEnabled,
    DateTimeOffset? LastTestedAt, bool? LastTestSucceeded);
public sealed record IntegrationOverview(List<IntegrationChannelDto> Catalog, List<IntegrationScopeDto> Scopes, List<IntegrationOverviewItem> Items);
public sealed record IntegrationSettingDto(string Scope, string Channel, bool Exists, string Provider, bool IsEnabled,
    Dictionary<string, string?> Settings, Dictionary<string, bool> Secrets, DateTimeOffset? UpdatedAt, string? UpdatedBy,
    DateTimeOffset? LastTestedAt, bool? LastTestSucceeded, string? LastTestMessage, string EffectiveProvider, string EffectiveSource);
public sealed record SaveIntegrationRequest(string? Provider, bool? IsEnabled, Dictionary<string, string?>? Settings, Dictionary<string, string?>? Secrets);
public sealed record TestIntegrationRequest(string? Mode, string? Recipient);
public sealed record IntegrationTestResult(bool Succeeded, string Message, DateTimeOffset TestedAt);

/// <summary>
/// Platform administrators configure the email server and SMS gateway: a platform default used by every tenant,
/// and optional per-tenant overrides. Secrets are write-only: the API reports whether a secret is set, never its value.
/// </summary>
public sealed partial class IntegrationAdminService(
    IPlatformDbContext db, ICurrentUser user, IntegrationResolver resolver, IMessageTransport transport,
    ITenantConfigurationProvider configs, IMemoryCache cache, IClock clock)
{
    /// <summary>The API name of the platform-wide default scope.</summary>
    public const string PlatformScope = "platform";
    private const string PlatformName = "Grievance and Complaint Management Platform";

    [GeneratedRegex(@"^\+?[0-9]{7,15}$")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex("^[0-9]{1,4}$")]
    private static partial Regex CountryCodeRegex();

    private void RequirePlatformAdmin()
    {
        if (!user.IsAuthenticated || !user.IsPlatformAdmin) throw new ForbiddenException();
    }

    public static List<IntegrationChannelDto> Catalog() =>
        IntegrationCatalog.Channels.Select(ch => new IntegrationChannelDto(ch,
            IntegrationCatalog.Providers.Where(p => p.Channel == ch).Select(p => new IntegrationProviderDto(p.Code, p.Delivers, p.Fields)).ToList())).ToList();

    public async Task<IntegrationOverview> OverviewAsync(CancellationToken ct)
    {
        RequirePlatformAdmin();
        var tenants = await db.Tenants.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
        var rows = await db.IntegrationSettings.AsNoTracking().ToListAsync(ct);
        var scopes = new List<IntegrationScopeDto> { new(PlatformScope, PlatformName, null) };
        scopes.AddRange(tenants.Select(t => new IntegrationScopeDto(t.Id, t.Name, t.Status.ToString())));
        var items = new List<IntegrationOverviewItem>();
        foreach (var scope in scopes)
        foreach (var channel in IntegrationCatalog.Channels)
        {
            var row = rows.FirstOrDefault(r => r.Scope == StorageScope(scope.Scope) && r.Channel == channel);
            var (provider, source) = await EffectiveAsync(channel, scope.Scope, ct);
            items.Add(new IntegrationOverviewItem(scope.Scope, channel, provider, source, row is not null, row?.IsEnabled, row?.LastTestedAt, row?.LastTestSucceeded));
        }
        return new IntegrationOverview(Catalog(), scopes, items);
    }

    public async Task<IntegrationSettingDto> GetAsync(string channel, string scope, CancellationToken ct)
    {
        RequirePlatformAdmin();
        await CheckAsync(channel, scope, ct);
        var row = await db.IntegrationSettings.AsNoTracking().FirstOrDefaultAsync(r => r.Scope == StorageScope(scope) && r.Channel == channel, ct);
        return await MapAsync(channel, scope, row, ct);
    }

    public async Task<IntegrationSettingDto> SaveAsync(string channel, string scope, SaveIntegrationRequest request, CancellationToken ct)
    {
        RequirePlatformAdmin();
        await CheckAsync(channel, scope, ct);
        var provider = IntegrationCatalog.Find(channel, request.Provider?.Trim())
                       ?? throw new ValidationFailedException([new FieldError("provider", "invalidOption", "Select a provider from the list.")]);
        var row = await db.IntegrationSettings.FirstOrDefaultAsync(r => r.Scope == StorageScope(scope) && r.Channel == channel, ct);
        var sameProvider = row?.Provider == provider.Code;
        var previousSettings = sameProvider ? IntegrationResolver.ReadSettings(row!.SettingsJson) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var previousSecrets = sameProvider ? SafeSecrets(row!.ProtectedSecrets) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string? Incoming(Dictionary<string, string?>? values, string key) =>
            values?.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
        string? Effective(string key) => Incoming(request.Settings, key)?.Trim() is { Length: > 0 } v ? v : provider.Field(key)?.Default;
        bool Visible(IntegrationFieldDef f) => f.VisibleWhenField is null || (f.VisibleWhenValues ?? []).Contains(Effective(f.VisibleWhenField) ?? "");

        var errors = new List<FieldError>();
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var secrets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var changedSecrets = new List<string>();
        foreach (var field in provider.Fields.Where(Visible))
        {
            if (field.Secret)
            {
                var supplied = request.Secrets?.Any(kv => string.Equals(kv.Key, field.Key, StringComparison.OrdinalIgnoreCase) && kv.Value is not null) == true;
                var value = Incoming(request.Secrets, field.Key);
                if (supplied)
                {
                    changedSecrets.Add(field.Key);
                    if (value!.Length > 0) secrets[field.Key] = value;
                }
                else if (previousSecrets.TryGetValue(field.Key, out var kept)) secrets[field.Key] = kept;
                if (field.Required && !secrets.ContainsKey(field.Key)) errors.Add(new FieldError(field.Key, "required", "This field is required."));
                else if (secrets.TryGetValue(field.Key, out var secret) && secret.Length > 4000) errors.Add(new FieldError(field.Key, "maxLength", "The value is too long."));
                continue;
            }
            var text = Incoming(request.Settings, field.Key)?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                if (field.Required && field.Default is null) errors.Add(new FieldError(field.Key, "required", "This field is required."));
                continue;
            }
            if (ValidateValue(field, text) is { } error) errors.Add(error);
            else settings[field.Key] = text;
        }
        errors.AddRange(ValidateProvider(provider, Effective));
        if (errors.Count > 0) throw new ValidationFailedException(errors);

        var now = clock.UtcNow;
        if (row is null)
        {
            row = new IntegrationSetting { Scope = StorageScope(scope), Channel = channel };
            db.IntegrationSettings.Add(row);
        }
        var changedSettings = settings.Where(kv => !previousSettings.TryGetValue(kv.Key, out var old) || old != kv.Value).Select(kv => kv.Key)
            .Concat(previousSettings.Keys.Where(k => !settings.ContainsKey(k))).Distinct().ToList();
        row.Provider = provider.Code;
        row.IsEnabled = request.IsEnabled ?? true;
        row.SettingsJson = JsonSerializer.Serialize(settings);
        row.ProtectedSecrets = resolver.WriteSecrets(secrets);
        row.UpdatedAt = now;
        row.UpdatedBy = user.UserName;
        row.LastTestedAt = null;
        row.LastTestSucceeded = null;
        row.LastTestMessage = null;
        Audit("integration.saved", scope, new { channel, provider = provider.Code, row.IsEnabled, changedSettings, changedSecrets });
        await db.SaveChangesAsync(ct);
        IntegrationResolver.Invalidate(cache);
        return await MapAsync(channel, scope, row, ct);
    }

    public async Task DeleteAsync(string channel, string scope, CancellationToken ct)
    {
        RequirePlatformAdmin();
        await CheckAsync(channel, scope, ct);
        var row = await db.IntegrationSettings.FirstOrDefaultAsync(r => r.Scope == StorageScope(scope) && r.Channel == channel, ct)
                  ?? throw new NotFoundException();
        db.IntegrationSettings.Remove(row);
        Audit("integration.removed", scope, new { channel, row.Provider });
        await db.SaveChangesAsync(ct);
        IntegrationResolver.Invalidate(cache);
    }

    public async Task<IntegrationTestResult> TestAsync(string channel, string scope, TestIntegrationRequest request, CancellationToken ct)
    {
        RequirePlatformAdmin();
        await CheckAsync(channel, scope, ct);
        var row = await db.IntegrationSettings.FirstOrDefaultAsync(r => r.Scope == StorageScope(scope) && r.Channel == channel, ct)
                  ?? throw new BusinessRuleException("integration.notConfigured", "Save the settings before testing them.");
        var send = string.Equals(request.Mode, "send", StringComparison.OrdinalIgnoreCase);
        var recipient = request.Recipient?.Trim() ?? "";
        if (send)
        {
            var valid = channel == IntegrationCatalog.Email ? FieldValidator.IsEmail(recipient) : PhoneRegex().IsMatch(CompactPhone(recipient));
            if (!valid)
                throw new ValidationFailedException([new FieldError("recipient", channel == IntegrationCatalog.Email ? "invalidEmail" : "invalidPhone",
                    channel == IntegrationCatalog.Email ? "Enter a valid email address." : "Enter a valid phone number, for example +251911234567.")]);
        }

        var now = clock.UtcNow;
        bool succeeded;
        string message;
        try
        {
            var profile = resolver.FromSetting(row, scope == PlatformScope ? "platform" : "tenant");
            if (!send) message = await transport.VerifyAsync(profile, ct);
            else
            {
                var name = scope == PlatformScope ? PlatformName : (await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == scope, ct)).Name;
                var providerName = profile.Provider;
                DeliveryReceipt receipt;
                if (channel == IntegrationCatalog.Email)
                {
                    var subject = $"Test message from {name}";
                    var body = $"This is a test message sent by {user.FullName ?? user.UserName} from the platform integrations page on {now:yyyy-MM-dd HH:mm} UTC.\n\nIf you can read it, email delivery through {providerName} is working.";
                    var html = EmailLayout.Render(subject, body, new EmailBranding(name, "#1F4E79", "This message was sent to test the email settings.", null), "en");
                    receipt = await transport.SendEmailAsync(profile, new OutgoingEmail(recipient, subject, body, html, name), ct);
                }
                else
                    receipt = await transport.SendSmsAsync(profile, new OutgoingSms(recipient, $"Test message from {name}: SMS delivery through {providerName} is working.", null), ct);
                message = !profile.Delivers
                    ? "The log provider wrote the test message to the application log. Nothing was delivered."
                    : $"The test message to {receipt.Recipient ?? recipient} was accepted by {providerName}." +
                      (receipt.ProviderMessageId is { Length: > 0 } id ? $" Message id: {id}." : "");
            }
            succeeded = true;
        }
        catch (DeliveryException ex)
        {
            succeeded = false;
            message = ex.Message;
        }
        row.LastTestedAt = now;
        row.LastTestSucceeded = succeeded;
        row.LastTestMessage = message.Length > 1000 ? message[..1000] : message;
        Audit("integration.tested", scope, new { channel, mode = send ? "send" : "verify", succeeded });
        await db.SaveChangesAsync(ct);
        return new IntegrationTestResult(succeeded, message, now);
    }

    private static FieldError? ValidateValue(IntegrationFieldDef field, string text)
    {
        switch (field.Type)
        {
            case "number":
                if (!int.TryParse(text, out var n) || (field.Min is { } min && n < min) || (field.Max is { } max && n > max))
                    return new FieldError(field.Key, "range", $"Enter a whole number between {field.Min ?? 0} and {field.Max ?? int.MaxValue}.",
                        new Dictionary<string, object?> { ["min"] = field.Min, ["max"] = field.Max });
                return null;
            case "email":
                return FieldValidator.IsEmail(text) ? null : new FieldError(field.Key, "invalidEmail", "Enter a valid email address.");
            case "url":
                return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                    ? null : new FieldError(field.Key, "invalidUrl", "Enter a full web address starting with https://.");
            case "phone":
                return PhoneRegex().IsMatch(CompactPhone(text)) ? null : new FieldError(field.Key, "invalidPhone", "Enter a valid phone number, for example +251911234567.");
            case "select":
                return field.Options?.Contains(text) == true ? null : new FieldError(field.Key, "invalidOption", "Select a value from the list.");
            default:
                var limit = field.Type == "textarea" ? 4000 : 500;
                return text.Length <= limit ? null : new FieldError(field.Key, "maxLength", $"Use at most {limit} characters.",
                    new Dictionary<string, object?> { ["max"] = limit });
        }
    }

    /// <summary>Checks that need more than one field.</summary>
    private static IEnumerable<FieldError> ValidateProvider(IntegrationProviderDef provider, Func<string, string?> value)
    {
        if (provider.Field("defaultCountryCode") is not null && value("defaultCountryCode") is { } cc && !CountryCodeRegex().IsMatch(cc))
            yield return new FieldError("defaultCountryCode", "pattern", "Enter the country calling code without '+', for example 251.");
        if (provider.Code == "http")
        {
            var get = value("method") == "GET";
            var target = get ? "url" : "bodyTemplate";
            var template = get ? value("url") : value("bodyTemplate");
            if (template is not null && (!template.Contains("{to}") && !template.Contains("{toDigits}") || !template.Contains("{message}")))
                yield return new FieldError(target, "placeholder.mandatory",
                    get ? "The address must contain {to} (or {toDigits}) and {message}." : "The request body must contain {to} (or {toDigits}) and {message}.");
        }
    }

    private async Task<IntegrationSettingDto> MapAsync(string channel, string scope, IntegrationSetting? row, CancellationToken ct)
    {
        var provider = IntegrationCatalog.Find(channel, row?.Provider);
        var stored = row is null ? new Dictionary<string, string>() : IntegrationResolver.ReadSettings(row.SettingsJson);
        var secrets = row is null ? new Dictionary<string, string>() : SafeSecrets(row.ProtectedSecrets);
        var fields = provider?.Fields ?? [];
        var (effectiveProvider, effectiveSource) = await EffectiveAsync(channel, scope, ct);
        return new IntegrationSettingDto(scope, channel, row is not null, row?.Provider ?? IntegrationCatalog.Log, row?.IsEnabled ?? true,
            fields.Where(f => !f.Secret).ToDictionary(f => f.Key, f => stored.TryGetValue(f.Key, out var v) ? v : null),
            fields.Where(f => f.Secret).ToDictionary(f => f.Key, f => secrets.ContainsKey(f.Key)),
            row?.UpdatedAt, row?.UpdatedBy, row?.LastTestedAt, row?.LastTestSucceeded, row?.LastTestMessage, effectiveProvider, effectiveSource);
    }

    /// <summary>The provider that delivers messages for a scope now, and where its settings come from.</summary>
    private async Task<(string Provider, string Source)> EffectiveAsync(string channel, string scope, CancellationToken ct)
    {
        if (scope == PlatformScope)
        {
            var row = await db.IntegrationSettings.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Scope == IntegrationSetting.PlatformScope && r.Channel == channel && r.IsEnabled, ct);
            return row is null ? ("", "package") : (row.Provider, "platform");
        }
        TenantConfiguration? config = null;
        try { config = await configs.GetActiveAsync(scope, ct); }
        catch (AppException) { }
        catch (InvalidOperationException) { }
        var profile = await resolver.ResolveAsync(channel, scope, config, ct);
        return (profile.Provider, profile.Source);
    }

    private async Task CheckAsync(string channel, string scope, CancellationToken ct)
    {
        if (!IntegrationCatalog.Channels.Contains(channel)) throw new NotFoundException();
        if (scope != PlatformScope && !await db.Tenants.AnyAsync(t => t.Id == scope, ct)) throw new NotFoundException();
    }

    /// <summary>Secrets that can no longer be decrypted (lost data protection keys) are reported as not set, so they can be entered again.</summary>
    private Dictionary<string, string> SafeSecrets(string? protectedSecrets)
    {
        try { return resolver.ReadSecrets(protectedSecrets); }
        catch (DeliveryException) { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
    }

    private static string StorageScope(string scope) => scope == PlatformScope ? IntegrationSetting.PlatformScope : scope;

    private static string CompactPhone(string value) => Regex.Replace(value, @"[\s\-().]", "");

    private void Audit(string action, string scope, object details) =>
        db.PlatformAudit.Add(new PlatformAuditRecord
        {
            OccurredAt = clock.UtcNow, UserName = user.UserName, Action = action, TenantId = scope == PlatformScope ? null : scope,
            Details = JsonSerializer.Serialize(details), IpAddress = user.IpAddress
        });
}
