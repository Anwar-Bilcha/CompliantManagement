namespace Gcmp.Configuration;

/// <summary>
/// One setting of a delivery provider. The integrations screen renders its form from these definitions,
/// so adding a provider does not need user-interface code. Labels are translated by the client from the key.
/// </summary>
/// <param name="Type">text | password | number | email | url | phone | select | textarea</param>
public sealed record IntegrationFieldDef(
    string Key,
    string Type,
    bool Required = false,
    bool Secret = false,
    string? Default = null,
    IReadOnlyList<string>? Options = null,
    string? VisibleWhenField = null,
    IReadOnlyList<string>? VisibleWhenValues = null,
    int? Min = null,
    int? Max = null);

/// <param name="Delivers">False for the development log provider, which only writes messages to the application log.</param>
public sealed record IntegrationProviderDef(string Code, string Channel, bool Delivers, IReadOnlyList<IntegrationFieldDef> Fields)
{
    public IntegrationFieldDef? Field(string key) => Fields.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Email and SMS providers implemented by the platform.</summary>
public static class IntegrationCatalog
{
    public const string Email = "email";
    public const string Sms = "sms";
    public const string Log = "log";
    public static readonly string[] Channels = [Email, Sms];

    /// <summary>Settings shared by every SMS gateway.</summary>
    private static readonly IntegrationFieldDef[] SmsCommon =
    [
        new("defaultCountryCode", "text", Default: "251", Max: 4),
        new("redirectTo", "phone")
    ];

    public static readonly IReadOnlyList<IntegrationProviderDef> Providers =
    [
        new(Log, Email, false, []),
        new("smtp", Email, true,
        [
            new("host", "text", Required: true),
            new("port", "number", Required: true, Default: "587", Min: 1, Max: 65535),
            new("encryption", "select", Required: true, Default: "starttls", Options: ["starttls", "ssl", "none"]),
            new("userName", "text"),
            new("password", "password", Secret: true),
            new("fromAddress", "email", Required: true),
            new("fromName", "text"),
            new("replyTo", "email"),
            new("timeoutSeconds", "number", Default: "30", Min: 5, Max: 300),
            new("redirectTo", "email")
        ]),
        new(Log, Sms, false, []),
        new("afromessage", Sms, true,
        [
            new("token", "password", Required: true, Secret: true),
            new("identifierId", "text"),
            new("senderName", "text"),
            new("baseUrl", "url", Default: "https://api.afromessage.com"),
            .. SmsCommon
        ]),
        new("twilio", Sms, true,
        [
            new("accountSid", "text", Required: true),
            new("authToken", "password", Required: true, Secret: true),
            new("from", "text", Required: true),
            new("baseUrl", "url", Default: "https://api.twilio.com"),
            .. SmsCommon
        ]),
        new("africastalking", Sms, true,
        [
            new("userName", "text", Required: true),
            new("apiKey", "password", Required: true, Secret: true),
            new("senderId", "text"),
            new("environment", "select", Required: true, Default: "live", Options: ["live", "sandbox"]),
            .. SmsCommon
        ]),
        new("http", Sms, true,
        [
            new("url", "url", Required: true),
            new("method", "select", Required: true, Default: "POST", Options: ["POST", "GET"]),
            new("contentType", "select", Required: true, Default: "json", Options: ["json", "form"], VisibleWhenField: "method", VisibleWhenValues: ["POST"]),
            new("bodyTemplate", "textarea", Default: "{\"to\":\"{to}\",\"from\":\"{sender}\",\"text\":\"{message}\"}", VisibleWhenField: "method", VisibleWhenValues: ["POST"]),
            new("authType", "select", Required: true, Default: "bearer", Options: ["none", "bearer", "header", "basic"]),
            new("headerName", "text", Default: "X-API-Key", VisibleWhenField: "authType", VisibleWhenValues: ["header"]),
            new("token", "password", Secret: true, VisibleWhenField: "authType", VisibleWhenValues: ["bearer", "header"]),
            new("userName", "text", VisibleWhenField: "authType", VisibleWhenValues: ["basic"]),
            new("password", "password", Secret: true, VisibleWhenField: "authType", VisibleWhenValues: ["basic"]),
            new("senderId", "text"),
            new("successContains", "text"),
            new("messageIdPath", "text"),
            .. SmsCommon
        ])
    ];

    public static IntegrationProviderDef? Find(string channel, string? provider) =>
        Providers.FirstOrDefault(p => p.Channel == channel && string.Equals(p.Code, provider, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<string> ProviderCodes(string channel) => Providers.Where(p => p.Channel == channel).Select(p => p.Code);
}
