using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Configuration;
using Gcmp.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Gcmp.Application.Notifications;

/// <summary>
/// The provider and settings used to deliver one channel. <see cref="Source"/> tells where they came from:
/// tenant (platform administrator's override for the tenant), platform (platform default), package (the tenant's
/// integrations.json with secrets from secure configuration) or default (nothing configured: log only).
/// </summary>
public sealed class IntegrationProfile(
    string channel, string provider, IReadOnlyDictionary<string, string> settings, IReadOnlyDictionary<string, string> secrets, string source)
{
    public string Channel { get; } = channel;
    public string Provider { get; } = provider;
    public string Source { get; } = source;
    public IReadOnlyDictionary<string, string> Settings { get; } = settings;
    public IReadOnlyDictionary<string, string> Secrets { get; } = secrets;
    public IntegrationProviderDef? Definition => IntegrationCatalog.Find(Channel, Provider);
    public bool Delivers => Definition?.Delivers == true;

    /// <summary>A non-secret setting, or the catalog default when it is not set.</summary>
    public string? Get(string key) =>
        Settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : Definition?.Field(key)?.Default;

    public int GetInt(string key, int fallback) => int.TryParse(Get(key), out var value) ? value : fallback;

    public string? Secret(string key) => Secrets.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value) ? value : null;

    public static IntegrationProfile LogOnly(string channel, string source = "default") =>
        new(channel, IntegrationCatalog.Log, new Dictionary<string, string>(), new Dictionary<string, string>(), source);
}

public sealed record OutgoingEmail(string To, string Subject, string TextBody, string? HtmlBody, string? FromName);
public sealed record OutgoingSms(string To, string Text, string? SenderId);
public sealed record DeliveryReceipt(string Provider, string? ProviderMessageId, string? Recipient = null);

/// <summary>A delivery failure. Permanent failures (an invalid address, a rejected number) are not retried.</summary>
public sealed class DeliveryException(string message, bool permanent = false, Exception? inner = null) : Exception(message, inner)
{
    public bool Permanent { get; } = permanent;
}

/// <summary>Sends email and SMS through the provider described by an <see cref="IntegrationProfile"/>.</summary>
public interface IMessageTransport
{
    Task<DeliveryReceipt> SendEmailAsync(IntegrationProfile profile, OutgoingEmail email, CancellationToken ct);
    Task<DeliveryReceipt> SendSmsAsync(IntegrationProfile profile, OutgoingSms sms, CancellationToken ct);

    /// <summary>Checks the settings without sending a message (connects and signs in where the provider allows it).</summary>
    Task<string> VerifyAsync(IntegrationProfile profile, CancellationToken ct);
}

/// <summary>Encrypts integration secrets at rest.</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedText);
}

/// <summary>Works out which provider delivers a channel for a tenant.</summary>
public sealed class IntegrationResolver(IPlatformDbContext platformDb, ISecretProtector protector, ISecretStore secretStore, IMemoryCache cache)
{
    private const string CacheKey = "integration-settings";

    public static void Invalidate(IMemoryCache cache) => cache.Remove(CacheKey);

    /// <summary>Order: the tenant's override, the platform default, the tenant package, then the log provider.</summary>
    public async Task<IntegrationProfile> ResolveAsync(string channel, string? tenantId, TenantConfiguration? config, CancellationToken ct)
    {
        var rows = await RowsAsync(ct);
        var row = (tenantId is null ? null : rows.FirstOrDefault(r => r.Scope == tenantId && r.Channel == channel && r.IsEnabled))
                  ?? rows.FirstOrDefault(r => r.Scope == IntegrationSetting.PlatformScope && r.Channel == channel && r.IsEnabled);
        if (row is not null) return FromSetting(row, row.Scope == IntegrationSetting.PlatformScope ? "platform" : "tenant");
        return config is null ? IntegrationProfile.LogOnly(channel) : FromPackage(channel, config);
    }

    public IntegrationProfile FromSetting(IntegrationSetting row, string source) =>
        new(row.Channel, row.Provider, ReadSettings(row.SettingsJson), ReadSecrets(row.ProtectedSecrets), source);

    public static Dictionary<string, string> ReadSettings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new(StringComparer.OrdinalIgnoreCase);
        var values = JsonSerializer.Deserialize<Dictionary<string, string?>>(json) ?? [];
        return values.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!, StringComparer.OrdinalIgnoreCase);
    }

    public Dictionary<string, string> ReadSecrets(string? protectedJson)
    {
        if (string.IsNullOrWhiteSpace(protectedJson)) return new(StringComparer.OrdinalIgnoreCase);
        return ReadSettings(protector.Unprotect(protectedJson));
    }

    public string? WriteSecrets(IReadOnlyDictionary<string, string> secrets) =>
        secrets.Count == 0 ? null : protector.Protect(JsonSerializer.Serialize(secrets));

    /// <summary>
    /// Integrations declared in the tenant package. Secrets come from secure configuration under
    /// Secrets:&lt;secretRef&gt;:&lt;setting&gt; (for example Secrets:harari-smtp:Password).
    /// </summary>
    private IntegrationProfile FromPackage(string channel, TenantConfiguration config)
    {
        var def = channel == IntegrationCatalog.Email ? config.Integrations.Email : config.Integrations.Sms;
        var provider = IntegrationCatalog.Find(channel, def.Provider);
        if (provider is null || !provider.Delivers) return IntegrationProfile.LogOnly(channel, "package");
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var secrets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? Lookup(string key) => def.SecretRef is null ? null : secretStore.Get($"{def.SecretRef}:{key}");
        foreach (var field in provider.Fields)
            if (Lookup(field.Key) is { Length: > 0 } value) (field.Secret ? secrets : settings)[field.Key] = value;
        if (channel == IntegrationCatalog.Email && config.Integrations.Email is { } email)
        {
            if (email.FromAddress is { Length: > 0 } from) settings["fromAddress"] = from;
            if (email.FromName is { Length: > 0 } name) settings["fromName"] = name;
            // Earlier packages used EnableSsl=false for plain connections.
            if (!settings.ContainsKey("encryption") && Lookup("EnableSsl") == "false") settings["encryption"] = "none";
        }
        if (channel == IntegrationCatalog.Sms && def.Provider == "http" && !secrets.ContainsKey("token") && Lookup("ApiKey") is { Length: > 0 } key)
            secrets["token"] = key;
        return new IntegrationProfile(channel, provider.Code, settings, secrets, "package");
    }

    private async Task<List<IntegrationSetting>> RowsAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync(CacheKey, async entry =>
        {
            // A few rows at most: re-reading every 5 seconds keeps every API instance within seconds of a change made on another.
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5);
            return await platformDb.IntegrationSettings.AsNoTracking().ToListAsync(ct);
        }))!;
}
