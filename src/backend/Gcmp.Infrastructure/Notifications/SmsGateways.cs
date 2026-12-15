using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gcmp.Application.Notifications;

namespace Gcmp.Infrastructure.Notifications;

/// <summary>An SMS provider API. Implementations throw <see cref="DeliveryException"/> when the provider rejects a message.</summary>
public interface ISmsGateway
{
    string Provider { get; }

    /// <param name="to">Recipient in international format (+251911223344).</param>
    Task<DeliveryReceipt> SendAsync(IntegrationProfile profile, string to, string text, string? senderId, CancellationToken ct);

    /// <summary>Checks the credentials without sending, where the provider offers a way to do so.</summary>
    Task<string> VerifyAsync(IntegrationProfile profile, CancellationToken ct);
}

/// <summary>Shared HTTP handling: one named client, readable error messages, provider responses capped in length.</summary>
public abstract class HttpSmsGateway(IHttpClientFactory http) : ISmsGateway
{
    public const string ClientName = "sms";
    public abstract string Provider { get; }
    public abstract Task<DeliveryReceipt> SendAsync(IntegrationProfile profile, string to, string text, string? senderId, CancellationToken ct);
    public abstract Task<string> VerifyAsync(IntegrationProfile profile, CancellationToken ct);

    protected async Task<(HttpStatusCode Status, string Body)> SendRequestAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.CreateClient(ClientName).SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        return (response.StatusCode, body);
    }

    protected DeliveryException Rejected(HttpStatusCode status, string detail)
    {
        var code = (int)status;
        // Bad numbers and malformed requests will fail again; authentication, rate limits and server errors may recover.
        var permanent = code is >= 400 and < 500 and not 401 and not 403 and not 408 and not 429;
        return new DeliveryException($"{Name} rejected the message (HTTP {code}): {Shorten(detail)}", permanent);
    }

    protected string Name => Provider switch { "afromessage" => "AfroMessage", "twilio" => "Twilio", "africastalking" => "Africa's Talking", _ => "The SMS gateway" };

    protected static string Shorten(string text) => text.Length > 300 ? text[..300] + "…" : text;

    protected static JsonNode? Parse(string body)
    {
        try { return JsonNode.Parse(body); }
        catch (JsonException) { return null; }
    }

    protected static string Require(IntegrationProfile p, string key, bool secret = false) =>
        (secret ? p.Secret(key) : p.Get(key)) ?? throw new DeliveryException($"The SMS setting '{key}' is not configured.");

    protected static string BaseUrl(IntegrationProfile p, string fallback) => (p.Get("baseUrl") ?? fallback).TrimEnd('/');
}

/// <summary>
/// AfroMessage (afromessage.com): POST {baseUrl}/api/send with a bearer token. The response is
/// {"acknowledge":"success","response":{"message_id":"…"}} or {"acknowledge":"error","response":{"errors":[…]}}.
/// </summary>
public sealed class AfroMessageGateway(IHttpClientFactory http) : HttpSmsGateway(http)
{
    public override string Provider => "afromessage";

    public override async Task<DeliveryReceipt> SendAsync(IntegrationProfile p, string to, string text, string? senderId, CancellationToken ct)
    {
        var payload = new JsonObject { ["to"] = to, ["message"] = text };
        if (p.Get("identifierId") is { } from) payload["from"] = from;
        if ((p.Get("senderName") ?? senderId) is { Length: > 0 } sender) payload["sender"] = sender;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl(p, "https://api.afromessage.com")}/api/send")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Require(p, "token", secret: true));
        var (status, body) = await SendRequestAsync(request, ct);
        var json = Parse(body);
        var acknowledged = json?["acknowledge"]?.GetValue<string>();
        if ((int)status is < 200 or >= 300 || acknowledged != "success")
        {
            var errors = json?["response"]?["errors"] is JsonArray list ? string.Join("; ", list.Select(e => e?.ToString())) : body;
            // AfroMessage reports problems such as a low balance with HTTP 200, so those are retried like other temporary failures.
            if ((int)status is >= 200 and < 300) throw new DeliveryException($"AfroMessage rejected the message: {Shorten(errors)}");
            throw Rejected(status, errors);
        }
        return new DeliveryReceipt(Provider, json?["response"]?["message_id"]?.ToString());
    }

    public override Task<string> VerifyAsync(IntegrationProfile p, CancellationToken ct)
    {
        Require(p, "token", secret: true);
        return Task.FromResult("The AfroMessage settings are complete. AfroMessage has no way to check a token without sending, so send a test message to confirm delivery.");
    }
}

/// <summary>Twilio Programmable Messaging: POST /2010-04-01/Accounts/{sid}/Messages.json with basic authentication.</summary>
public sealed class TwilioGateway(IHttpClientFactory http) : HttpSmsGateway(http)
{
    public override string Provider => "twilio";

    public override async Task<DeliveryReceipt> SendAsync(IntegrationProfile p, string to, string text, string? senderId, CancellationToken ct)
    {
        var sid = Require(p, "accountSid");
        var from = Require(p, "from");
        var form = new List<KeyValuePair<string, string>> { new("To", to), new("Body", text) };
        // A messaging service SID (MG…) lets Twilio choose the sender; otherwise "from" is a number or alphanumeric sender id.
        form.Add(from.StartsWith("MG", StringComparison.Ordinal) && from.Length == 34 ? new("MessagingServiceSid", from) : new("From", from));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl(p, "https://api.twilio.com")}/2010-04-01/Accounts/{Uri.EscapeDataString(sid)}/Messages.json")
        {
            Content = new FormUrlEncodedContent(form)
        };
        Authorize(request, p, sid);
        var (status, body) = await SendRequestAsync(request, ct);
        var json = Parse(body);
        if ((int)status is < 200 or >= 300)
            throw Rejected(status, json?["message"]?.ToString() is { } message ? $"{message} (error {json["code"]})" : body);
        return new DeliveryReceipt(Provider, json?["sid"]?.ToString());
    }

    public override async Task<string> VerifyAsync(IntegrationProfile p, CancellationToken ct)
    {
        var sid = Require(p, "accountSid");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl(p, "https://api.twilio.com")}/2010-04-01/Accounts/{Uri.EscapeDataString(sid)}.json");
        Authorize(request, p, sid);
        var (status, body) = await SendRequestAsync(request, ct);
        var json = Parse(body);
        if ((int)status is < 200 or >= 300) throw Rejected(status, json?["message"]?.ToString() ?? body);
        return $"Signed in to Twilio account \"{json?["friendly_name"]}\" (status: {json?["status"]}).";
    }

    private static void Authorize(HttpRequestMessage request, IntegrationProfile p, string sid) =>
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{sid}:{Require(p, "authToken", secret: true)}")));
}

/// <summary>
/// Africa's Talking: POST /version1/messaging (form encoded) with the apiKey header. Each recipient gets a status code:
/// 100 processed, 101 sent, 102 queued; anything else is a failure.
/// </summary>
public sealed class AfricasTalkingGateway(IHttpClientFactory http) : HttpSmsGateway(http)
{
    public override string Provider => "africastalking";

    private static string Host(IntegrationProfile p) =>
        p.Get("environment") == "sandbox" ? "https://api.sandbox.africastalking.com" : "https://api.africastalking.com";

    public override async Task<DeliveryReceipt> SendAsync(IntegrationProfile p, string to, string text, string? senderId, CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>> { new("username", Require(p, "userName")), new("to", to), new("message", text) };
        if ((p.Get("senderId") ?? senderId) is { Length: > 0 } sender) form.Add(new("from", sender));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Host(p)}/version1/messaging") { Content = new FormUrlEncodedContent(form) };
        Authorize(request, p);
        var (status, body) = await SendRequestAsync(request, ct);
        if ((int)status is < 200 or >= 300) throw Rejected(status, body);
        var recipient = Parse(body)?["SMSMessageData"]?["Recipients"]?[0];
        var code = recipient?["statusCode"]?.GetValue<int>();
        if (code is not (100 or 101 or 102))
        {
            var reason = recipient?["status"]?.ToString() ?? Parse(body)?["SMSMessageData"]?["Message"]?.ToString() ?? body;
            throw new DeliveryException($"Africa's Talking did not accept the message: {Shorten(reason)}", permanent: code is 403 or 404 or 406);
        }
        return new DeliveryReceipt(Provider, recipient?["messageId"]?.ToString());
    }

    public override async Task<string> VerifyAsync(IntegrationProfile p, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Host(p)}/version1/user?username={Uri.EscapeDataString(Require(p, "userName"))}");
        Authorize(request, p);
        var (status, body) = await SendRequestAsync(request, ct);
        if ((int)status is < 200 or >= 300) throw Rejected(status, body);
        return $"Signed in to Africa's Talking. Balance: {Parse(body)?["UserData"]?["balance"]}.";
    }

    private static void Authorize(HttpRequestMessage request, IntegrationProfile p)
    {
        request.Headers.Add("apiKey", Require(p, "apiKey", secret: true));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }
}

/// <summary>
/// Any HTTP SMS API. The URL (GET) or body template (POST) uses the placeholders {to}, {toDigits}, {message} and {sender};
/// values are URL-encoded or JSON-escaped to match where they appear.
/// </summary>
public sealed class GenericHttpGateway(IHttpClientFactory http) : HttpSmsGateway(http)
{
    public override string Provider => "http";

    public override async Task<DeliveryReceipt> SendAsync(IntegrationProfile p, string to, string text, string? senderId, CancellationToken ct)
    {
        var values = new Dictionary<string, string>
        {
            ["to"] = to, ["toDigits"] = to.TrimStart('+'), ["message"] = text, ["sender"] = p.Get("senderId") ?? senderId ?? ""
        };
        var get = p.Get("method") == "GET";
        var url = Fill(Require(p, "url"), values, Uri.EscapeDataString);
        using var request = new HttpRequestMessage(get ? HttpMethod.Get : HttpMethod.Post, url);
        if (!get)
        {
            var template = p.Get("bodyTemplate") ?? "";
            request.Content = p.Get("contentType") == "form"
                ? new StringContent(Fill(template, values, Uri.EscapeDataString), Encoding.UTF8, "application/x-www-form-urlencoded")
                : new StringContent(Fill(template, values, JsonEscape), Encoding.UTF8, "application/json");
        }
        switch (p.Get("authType"))
        {
            case "bearer":
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Require(p, "token", secret: true));
                break;
            case "header":
                request.Headers.TryAddWithoutValidation(p.Get("headerName") ?? "X-API-Key", Require(p, "token", secret: true));
                break;
            case "basic":
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Require(p, "userName")}:{p.Secret("password")}")));
                break;
        }
        var (status, body) = await SendRequestAsync(request, ct);
        if ((int)status is < 200 or >= 300) throw Rejected(status, body);
        if (p.Get("successContains") is { } expected && !body.Contains(expected, StringComparison.Ordinal))
            throw new DeliveryException($"The SMS gateway answered without \"{expected}\": {Shorten(body)}");
        return new DeliveryReceipt(Provider, p.Get("messageIdPath") is { } path ? Select(Parse(body), path) : null);
    }

    public override Task<string> VerifyAsync(IntegrationProfile p, CancellationToken ct)
    {
        Require(p, "url");
        return Task.FromResult("The gateway settings are complete. Send a test message to confirm that the gateway accepts them.");
    }

    public static string Fill(string template, IReadOnlyDictionary<string, string> values, Func<string, string> encode)
    {
        var result = template;
        foreach (var (key, value) in values) result = result.Replace($"{{{key}}}", encode(value));
        return result;
    }

    private static string JsonEscape(string value) => JsonSerializer.Serialize(value)[1..^1];

    /// <summary>Follows a dotted path such as response.message_id or messages.0.id.</summary>
    public static string? Select(JsonNode? node, string path)
    {
        foreach (var part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
            node = node switch
            {
                JsonArray array when int.TryParse(part, out var index) && index < array.Count => array[index],
                JsonObject obj => obj[part],
                _ => null
            };
        return node?.ToString();
    }
}
