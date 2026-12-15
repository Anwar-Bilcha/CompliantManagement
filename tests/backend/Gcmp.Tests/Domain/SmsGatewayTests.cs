using System.Net;
using System.Text;
using System.Text.Json;
using Gcmp.Application.Notifications;
using Gcmp.Infrastructure.Notifications;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gcmp.Tests.Domain;

/// <summary>Request shapes and response handling of the SMS provider adapters, against a recorded HTTP exchange.</summary>
public class SmsGatewayTests
{
    private sealed class Recorder(HttpStatusCode status, string response) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
    }

    private static IntegrationProfile Profile(string provider, Dictionary<string, string> settings, Dictionary<string, string> secrets) =>
        new("sms", provider, settings, secrets, "platform");

    private static MessageTransport Transport(Recorder http) => new(new SmtpEmailSender(),
        [new AfroMessageGateway(http), new TwilioGateway(http), new AfricasTalkingGateway(http), new GenericHttpGateway(http)],
        NullLogger<MessageTransport>.Instance);

    [Fact]
    public async Task AfroMessage_posts_json_with_a_bearer_token_and_returns_the_message_id()
    {
        var http = new Recorder(HttpStatusCode.OK, """{"acknowledge":"success","response":{"status":"Send","message_id":"am-123","to":"+251911223344"}}""");
        var profile = Profile("afromessage", new() { ["identifierId"] = "ID-1", ["senderName"] = "HRAG" }, new() { ["token"] = "tok" });

        var receipt = await Transport(http).SendSmsAsync(profile, new OutgoingSms("0911 22 33 44", "ሰላም", null), CancellationToken.None);

        Assert.Equal("am-123", receipt.ProviderMessageId);
        Assert.Equal("+251911223344", receipt.Recipient);
        Assert.Equal("https://api.afromessage.com/api/send", http.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer tok", http.Request.Headers.Authorization!.ToString());
        var body = JsonDocument.Parse(http.Body!).RootElement;
        Assert.Equal("+251911223344", body.GetProperty("to").GetString());
        Assert.Equal("ሰላም", body.GetProperty("message").GetString());
        Assert.Equal("ID-1", body.GetProperty("from").GetString());
        Assert.Equal("HRAG", body.GetProperty("sender").GetString());
    }

    [Fact]
    public async Task AfroMessage_errors_are_reported_even_with_http_200()
    {
        var http = new Recorder(HttpStatusCode.OK, """{"acknowledge":"error","response":{"errors":["Invalid phone number"]}}""");
        var profile = Profile("afromessage", [], new() { ["token"] = "tok" });

        var error = await Assert.ThrowsAsync<DeliveryException>(() =>
            Transport(http).SendSmsAsync(profile, new OutgoingSms("+251911223344", "x", null), CancellationToken.None));
        Assert.Contains("Invalid phone number", error.Message);
        Assert.False(error.Permanent);
    }

    [Fact]
    public async Task Twilio_uses_basic_authentication_and_a_messaging_service_when_configured()
    {
        var http = new Recorder(HttpStatusCode.Created, """{"sid":"SM123","status":"queued"}""");
        var service = "MG" + new string('a', 32);
        var profile = Profile("twilio", new() { ["accountSid"] = "AC1", ["from"] = service }, new() { ["authToken"] = "secret" });

        var receipt = await Transport(http).SendSmsAsync(profile, new OutgoingSms("+251911223344", "Hello", null), CancellationToken.None);

        Assert.Equal("SM123", receipt.ProviderMessageId);
        Assert.Equal("https://api.twilio.com/2010-04-01/Accounts/AC1/Messages.json", http.Request!.RequestUri!.ToString());
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("AC1:secret")), http.Request.Headers.Authorization!.ToString());
        Assert.Contains("To=%2B251911223344", http.Body);
        Assert.Contains($"MessagingServiceSid={service}", http.Body);
    }

    [Fact]
    public async Task Twilio_rejections_carry_the_provider_message_and_bad_numbers_are_not_retried()
    {
        var http = new Recorder(HttpStatusCode.BadRequest, """{"code":21211,"message":"The 'To' number is not valid.","status":400}""");
        var profile = Profile("twilio", new() { ["accountSid"] = "AC1", ["from"] = "+15005550006" }, new() { ["authToken"] = "secret" });

        var error = await Assert.ThrowsAsync<DeliveryException>(() =>
            Transport(http).SendSmsAsync(profile, new OutgoingSms("+251911223344", "Hello", null), CancellationToken.None));
        Assert.Contains("21211", error.Message);
        Assert.True(error.Permanent);
    }

    [Fact]
    public async Task Twilio_authentication_failures_are_retried()
    {
        var http = new Recorder(HttpStatusCode.Unauthorized, """{"code":20003,"message":"Authenticate","status":401}""");
        var profile = Profile("twilio", new() { ["accountSid"] = "AC1", ["from"] = "+15005550006" }, new() { ["authToken"] = "wrong" });

        var error = await Assert.ThrowsAsync<DeliveryException>(() =>
            Transport(http).SendSmsAsync(profile, new OutgoingSms("+251911223344", "Hello", null), CancellationToken.None));
        Assert.False(error.Permanent);
    }

    [Theory]
    [InlineData(101, true)]
    [InlineData(403, false)]
    public async Task Africas_talking_reads_the_per_recipient_status(int statusCode, bool accepted)
    {
        var recipient = JsonSerializer.Serialize(new { statusCode, number = "+251911223344", status = accepted ? "Success" : "InvalidPhoneNumber", messageId = "ATXid_1" });
        var http = new Recorder(HttpStatusCode.Created, "{\"SMSMessageData\":{\"Message\":\"Sent to 1/1\",\"Recipients\":[" + recipient + "]}}");
        var profile = Profile("africastalking", new() { ["userName"] = "sandbox", ["environment"] = "sandbox" }, new() { ["apiKey"] = "key" });
        var send = Transport(http).SendSmsAsync(profile, new OutgoingSms("+251911223344", "Hello", "HRAG"), CancellationToken.None);

        if (accepted) Assert.Equal("ATXid_1", (await send).ProviderMessageId);
        else Assert.Contains("InvalidPhoneNumber", (await Assert.ThrowsAsync<DeliveryException>(() => send)).Message);
        Assert.Equal("https://api.sandbox.africastalking.com/version1/messaging", http.Request!.RequestUri!.ToString());
        Assert.Equal("key", http.Request.Headers.GetValues("apiKey").Single());
        Assert.Contains("username=sandbox", http.Body);
        Assert.Contains("from=HRAG", http.Body);
    }

    [Fact]
    public async Task Custom_gateway_escapes_values_for_json_and_reads_the_message_id()
    {
        var http = new Recorder(HttpStatusCode.OK, """{"result":{"messages":[{"id":"gw-9"}]},"ok":true}""");
        var profile = Profile("http", new()
        {
            ["url"] = "https://sms.example/send", ["authType"] = "header", ["headerName"] = "X-Key",
            ["bodyTemplate"] = """{"msisdn":"{toDigits}","text":"{message}","from":"{sender}"}""",
            ["successContains"] = "\"ok\":true", ["messageIdPath"] = "result.messages.0.id"
        }, new() { ["token"] = "k1" });

        var receipt = await Transport(http).SendSmsAsync(profile, new OutgoingSms("+251911223344", "Line \"one\"\nሁለት", "GOV"), CancellationToken.None);

        Assert.Equal("gw-9", receipt.ProviderMessageId);
        Assert.Equal("k1", http.Request!.Headers.GetValues("X-Key").Single());
        var body = JsonDocument.Parse(http.Body!).RootElement;
        Assert.Equal("251911223344", body.GetProperty("msisdn").GetString());
        Assert.Equal("Line \"one\"\nሁለት", body.GetProperty("text").GetString());
        Assert.Equal("GOV", body.GetProperty("from").GetString());
    }

    [Fact]
    public async Task Custom_gateway_get_requests_url_encode_the_values()
    {
        var http = new Recorder(HttpStatusCode.OK, "OK");
        var profile = Profile("http", new() { ["url"] = "https://sms.example/send?to={to}&msg={message}", ["method"] = "GET", ["authType"] = "none" }, []);

        await Transport(http).SendSmsAsync(profile, new OutgoingSms("+251911223344", "a&b c", null), CancellationToken.None);

        Assert.Equal(HttpMethod.Get, http.Request!.Method);
        Assert.Equal("https://sms.example/send?to=%2B251911223344&msg=a%26b%20c", http.Request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task A_redirect_number_receives_every_message_with_the_original_recipient_noted()
    {
        var http = new Recorder(HttpStatusCode.OK, """{"acknowledge":"success","response":{"message_id":"1"}}""");
        var profile = Profile("afromessage", new() { ["redirectTo"] = "+251900000001" }, new() { ["token"] = "tok" });

        await Transport(http).SendSmsAsync(profile, new OutgoingSms("+251911223344", "Hello", null), CancellationToken.None);

        var body = JsonDocument.Parse(http.Body!).RootElement;
        Assert.Equal("+251900000001", body.GetProperty("to").GetString());
        Assert.StartsWith("[Test for +251911223344]", body.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("0911223344", "251", "+251911223344")]
    [InlineData("911223344", "251", "+251911223344")]
    [InlineData("251911223344", "251", "+251911223344")]
    [InlineData("+251 91 122 3344", "251", "+251911223344")]
    [InlineData("00251911223344", "251", "+251911223344")]
    [InlineData("+15005550006", "251", "+15005550006")]
    [InlineData("15005550006", "", "+15005550006")]
    public void Phone_numbers_are_converted_to_international_format(string input, string countryCode, string expected) =>
        Assert.Equal(expected, PhoneNumbers.Normalize(input, countryCode));

    [Fact]
    public void Impossible_phone_numbers_are_rejected_permanently()
    {
        Assert.True(Assert.Throws<DeliveryException>(() => PhoneNumbers.Normalize("12", "251")).Permanent);
        Assert.Contains("country code", Assert.Throws<DeliveryException>(() => PhoneNumbers.Normalize("0911223344", "")).Message);
    }

    [Fact]
    public async Task The_log_provider_delivers_nothing()
    {
        var http = new Recorder(HttpStatusCode.OK, "");
        var receipt = await Transport(http).SendSmsAsync(IntegrationProfile.LogOnly("sms"), new OutgoingSms("+251911223344", "Hello", null), CancellationToken.None);
        Assert.Equal("log", receipt.Provider);
        Assert.Null(http.Request);
    }
}
