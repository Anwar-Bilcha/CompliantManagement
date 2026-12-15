using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Domain;
using Gcmp.Infrastructure.Background;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gcmp.Tests.Integration;

/// <summary>
/// Email and SMS for workflow events, delivered through integrations that platform administrators configure. Email goes
/// through the real MailKit sender to an in-process SMTP server; SMS falls back to the tenant package's log provider.
/// </summary>
public class NotificationDeliveryTests(GcmpApiFactory factory) : IClassFixture<GcmpApiFactory>
{
    private async Task<HttpClient> PlatformAdminAsync()
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/platform/auth/login", new { userName = "platform.admin", password = GcmpApiFactory.Password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.JsonAsync()).GetProperty("accessToken").GetString());
        return client;
    }

    private static object Smtp(FakeSmtpServer smtp, string? password = null) => new
    {
        provider = "smtp",
        isEnabled = true,
        settings = new Dictionary<string, string?>
        {
            ["host"] = "127.0.0.1", ["port"] = smtp.Port.ToString(), ["encryption"] = "none", ["userName"] = smtp.UserName,
            ["fromAddress"] = "complaints@gcmp.test", ["timeoutSeconds"] = "10"
        },
        secrets = new Dictionary<string, string?> { ["password"] = password ?? smtp.Password }
    };

    private async Task UseSmtpAsync(FakeSmtpServer smtp)
    {
        var platform = await PlatformAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await platform.PutAsJsonAsync("/api/v1/platform/integrations/email?scope=platform", Smtp(smtp))).StatusCode);
    }

    private async Task DeliverAsync(string tenant)
    {
        await using var scope = factory.Services.GetRequiredService<ITenantScopeFactory>().CreateScope(tenant);
        await NotificationDeliveryWorker.DeliverPendingAsync(scope.Services, tenant, NullLogger.Instance, CancellationToken.None);
    }

    private async Task<List<NotificationMessage>> MessagesAsync(string tenant, string complaintId)
    {
        await using var scope = factory.Services.GetRequiredService<ITenantScopeFactory>().CreateScope(tenant);
        var id = Guid.Parse(complaintId);
        return await scope.Services.GetRequiredService<ITenantDbContext>().NotificationMessages.AsNoTracking().Where(m => m.ComplaintId == id).ToListAsync();
    }

    private async Task<(string Id, string Reference, string TrackingCode)> SubmitAsync(string email)
    {
        var response = await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/public/complaints", new
        {
            complaintType = "administrative", category = "ADM-SERVICE", subcategory = "DELAY", confidentiality = "public",
            subject = "Delay in issuing a document",
            description = "I applied for a certified copy of a decision three months ago and received no answer.",
            fields = new { region = "HR", woreda = "ABADIR", incidentDate = "2026-11-02", serviceRequested = "Certified copy" },
            complainant = new { fullName = "Kedir Mohammed", phone = "0911223344", email, preferredLanguage = "en" }
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.JsonAsync();
        return (json.GetProperty("id").GetString()!, json.GetProperty("referenceNumber").GetString()!, json.GetProperty("trackingCode").GetString()!);
    }

    [Fact]
    public async Task An_information_request_reaches_the_complainant_by_email_and_their_answer_reaches_staff()
    {
        await using var smtp = new FakeSmtpServer();
        await UseSmtpAsync(smtp);
        var (id, reference, trackingCode) = await SubmitAsync("kedir@example.org");

        var registry = await factory.LoginAsync("harari-ag", "registry");
        var request = await registry.ActAsync(id, "request-information", "submitted", new { requiredAction = "Please send a copy of your application letter." });
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        await DeliverAsync("harari-ag");

        var mail = Assert.Single(smtp.Received, m => m.Message.Subject == $"Additional information needed – {reference}");
        Assert.Equal(["kedir@example.org"], mail.To);
        Assert.Equal("complaints@gcmp.test", mail.From);
        Assert.Contains("Please send a copy of your application letter.", mail.Message.TextBody);
        Assert.Contains("Please send a copy of your application letter.", mail.Message.HtmlBody);
        Assert.Contains("Harari", mail.Message.From.Mailboxes.Single().Name);

        var messages = await MessagesAsync("harari-ag", id);
        var email = Assert.Single(messages, m => m is { EventCode: "information-requested", Channel: "email" });
        Assert.Equal(DeliveryStatus.Sent, email.Status);
        Assert.Equal("smtp", email.Provider);
        Assert.False(string.IsNullOrEmpty(email.ProviderMessageId));
        var sms = Assert.Single(messages, m => m is { EventCode: "information-requested", Channel: "sms" });
        Assert.Equal(("log", DeliveryStatus.Sent), (sms.Provider, sms.Status));

        // The complainant answers on the tracking page; staff responsible for the case are told by email and in-app.
        var respond = await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/public/complaints/respond",
            new { referenceNumber = reference, trackingCode, message = "The application letter is attached to this response." });
        Assert.Equal(HttpStatusCode.OK, respond.StatusCode);
        await DeliverAsync("harari-ag");

        Assert.Contains(smtp.Received, m => m.Message.Subject == $"Information received – {reference}" && m.To.SequenceEqual(["kedir@example.org"]));
        messages = await MessagesAsync("harari-ag", id);
        // Staff receive it in their own language (the registry officer works in Amharic).
        Assert.Contains(smtp.Received, m => m.Message.Subject == $"ቅሬታ አቅራቢው ምላሽ ሰጥቷል፦ {reference}" && m.To.SequenceEqual(["registry@harari-ag.example"]));
        Assert.Contains(messages, m => m is { EventCode: "information-received", Channel: "in-app" } && m.Body.Contains("The application letter is attached"));
        Assert.DoesNotContain(messages, m => m.Channel == "email" && m.Status != DeliveryStatus.Sent);
    }

    [Fact]
    public async Task A_forwarded_case_notifies_the_staff_now_responsible_and_not_the_previous_handler()
    {
        await using var smtp = new FakeSmtpServer();
        await UseSmtpAsync(smtp);
        var (id, reference, _) = await SubmitAsync("forwarded@example.org");

        var registry = await factory.LoginAsync("harari-ag", "registry");
        Assert.Equal(HttpStatusCode.OK, (await registry.ActAsync(id, "register", "submitted", new { priority = "normal" })).StatusCode);
        var head = await factory.LoginAsync("harari-ag", "office.head");
        var investigators = await (await head.GetAsync("/api/v1/lookups/users?role=investigator")).JsonAsync();
        var lensa = investigators.GetProperty("items").EnumerateArray().First(u => u.GetProperty("label").GetString()!.StartsWith("Lensa")).GetProperty("value").GetString();
        Assert.Equal(HttpStatusCode.OK, (await head.ActAsync(id, "assign", "registered", new { assignee = lensa })).StatusCode);
        var investigator = await factory.LoginAsync("harari-ag", "investigator");
        Assert.Equal(HttpStatusCode.OK, (await investigator.ActAsync(id, "submit-findings", "investigation",
            new { findings = "The request was received but never processed because of a missing internal approval step.", recommendation = "uphold" },
            new Dictionary<string, object>
            {
                ["parties-heard"] = new { answer = "yes" }, ["evidence-reviewed"] = new { answer = "yes" },
                ["legal-basis"] = new { answer = "yes", comment = "Service charter." }
            })).StatusCode);
        await DeliverAsync("harari-ag");

        var messages = await MessagesAsync("harari-ag", id);
        Assert.Contains(messages, m => m is { EventCode: "complaint-assigned", Channel: "email", RecipientAddress: "investigator@harari-ag.example" });
        Assert.Contains(messages, m => m is { EventCode: "investigation-started", Channel: "email", RecipientAddress: "forwarded@example.org" });
        var forwarded = messages.Where(m => m is { EventCode: "case-forwarded", Channel: "email" }).Select(m => m.RecipientAddress).ToList();
        Assert.Contains("reviewer@harari-ag.example", forwarded);
        Assert.DoesNotContain("investigator@harari-ag.example", forwarded);
        Assert.Contains(smtp.Received, m => m.Message.Subject == $"Case {reference} is waiting for your action" && m.To.SequenceEqual(["reviewer@harari-ag.example"]));
    }

    [Fact]
    public async Task Integration_secrets_are_write_only_and_settings_are_validated()
    {
        await using var smtp = new FakeSmtpServer();
        var platform = await PlatformAdminAsync();

        var invalid = await platform.PutAsJsonAsync("/api/v1/platform/integrations/sms?scope=platform", new { provider = "twilio", settings = new { from = "+15005550006" } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var fields = (await invalid.JsonAsync()).GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ToList();
        Assert.Contains("accountSid", fields);
        Assert.Contains("authToken", fields);

        var saved = await platform.PutAsJsonAsync("/api/v1/platform/integrations/email?scope=platform", Smtp(smtp));
        var text = await saved.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.DoesNotContain(smtp.Password, text);
        Assert.True(JsonDocument.Parse(text).RootElement.GetProperty("secrets").GetProperty("password").GetBoolean());

        // Saving without the secret keeps it.
        var resaved = await (await platform.PutAsJsonAsync("/api/v1/platform/integrations/email?scope=platform", new
        {
            provider = "smtp", settings = new { host = "127.0.0.1", port = smtp.Port.ToString(), encryption = "none", userName = smtp.UserName, fromAddress = "complaints@gcmp.test" }
        })).JsonAsync();
        Assert.True(resaved.GetProperty("secrets").GetProperty("password").GetBoolean());

        var verified = await (await platform.PostAsJsonAsync("/api/v1/platform/integrations/email/test?scope=platform", new { mode = "verify" })).JsonAsync();
        Assert.True(verified.GetProperty("succeeded").GetBoolean(), verified.GetProperty("message").GetString());
        Assert.Contains("signed in as mailer", verified.GetProperty("message").GetString());

        var sent = await (await platform.PostAsJsonAsync("/api/v1/platform/integrations/email/test?scope=platform", new { mode = "send", recipient = "ops@gcmp.test" })).JsonAsync();
        Assert.True(sent.GetProperty("succeeded").GetBoolean(), sent.GetProperty("message").GetString());
        Assert.Contains(smtp.Received, m => m.To.SequenceEqual(["ops@gcmp.test"]) && m.Message.Subject.StartsWith("Test message from"));

        Assert.Equal(HttpStatusCode.OK, (await platform.PutAsJsonAsync("/api/v1/platform/integrations/email?scope=platform", Smtp(smtp, "wrong"))).StatusCode);
        var rejected = await (await platform.PostAsJsonAsync("/api/v1/platform/integrations/email/test?scope=platform", new { mode = "verify" })).JsonAsync();
        Assert.False(rejected.GetProperty("succeeded").GetBoolean());
        Assert.Contains("user name or password", rejected.GetProperty("message").GetString());
        var state = await (await platform.GetAsync("/api/v1/platform/integrations/email?scope=platform")).JsonAsync();
        Assert.False(state.GetProperty("lastTestSucceeded").GetBoolean());

        var badRecipient = await platform.PostAsJsonAsync("/api/v1/platform/integrations/email/test?scope=platform", new { mode = "send", recipient = "not-an-address" });
        Assert.Equal(HttpStatusCode.BadRequest, badRecipient.StatusCode);
    }

    [Fact]
    public async Task A_tenant_override_takes_precedence_over_the_platform_default()
    {
        await using var smtp = new FakeSmtpServer();
        await UseSmtpAsync(smtp);
        var platform = await PlatformAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await platform.PutAsJsonAsync("/api/v1/platform/integrations/email?scope=demo-municipality", new { provider = "log" })).StatusCode);

        string Effective(JsonElement overview, string scope) =>
            overview.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("scope").GetString() == scope && i.GetProperty("channel").GetString() == "email")
                .Select(i => $"{i.GetProperty("provider").GetString()}/{i.GetProperty("source").GetString()}").Single();

        var overview = await (await platform.GetAsync("/api/v1/platform/integrations")).JsonAsync();
        Assert.Equal("smtp/platform", Effective(overview, "harari-ag"));
        Assert.Equal("log/tenant", Effective(overview, "demo-municipality"));

        Assert.Equal(HttpStatusCode.NoContent, (await platform.DeleteAsync("/api/v1/platform/integrations/email?scope=demo-municipality")).StatusCode);
        overview = await (await platform.GetAsync("/api/v1/platform/integrations")).JsonAsync();
        Assert.Equal("smtp/platform", Effective(overview, "demo-municipality"));
        Assert.Contains(overview.GetProperty("catalog").EnumerateArray(), c => c.GetProperty("channel").GetString() == "sms"
            && c.GetProperty("providers").EnumerateArray().Any(p => p.GetProperty("code").GetString() == "afromessage"));
    }

    [Fact]
    public async Task Only_platform_administrators_manage_integrations()
    {
        var tenantAdmin = await factory.LoginAsync("harari-ag", "admin");
        Assert.Equal(HttpStatusCode.Forbidden, (await tenantAdmin.GetAsync("/api/v1/platform/integrations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tenantAdmin.PutAsJsonAsync("/api/v1/platform/integrations/email?scope=harari-ag", new { provider = "log" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/v1/platform/integrations")).StatusCode);
        var platform = await PlatformAdminAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await platform.GetAsync("/api/v1/platform/integrations/fax?scope=platform")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await platform.GetAsync("/api/v1/platform/integrations/email?scope=no-such-tenant")).StatusCode);
    }

    [Fact]
    public async Task Several_delivery_workers_never_send_the_same_message_twice()
    {
        await using var smtp = new FakeSmtpServer();
        await UseSmtpAsync(smtp);
        var (id, reference, _) = await SubmitAsync("parallel@example.org");
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => DeliverAsync("harari-ag")));
        Assert.Single(smtp.Received, m => m.To.SequenceEqual(["parallel@example.org"]) && m.Message.Subject.Contains(reference));
        var messages = await MessagesAsync("harari-ag", id);
        Assert.All(messages.Where(m => m.Channel == "email"), m => Assert.Equal((DeliveryStatus.Sent, 1, (string?)null), (m.Status, m.Attempts, m.LeaseOwner)));
    }

    [Fact]
    public async Task Citizens_sign_in_with_a_one_time_code_and_see_their_own_complaints()
    {
        await using var smtp = new FakeSmtpServer();
        await UseSmtpAsync(smtp);
        var portal = factory.Client("demo-municipality");
        var sent = await (await portal.PostAsJsonAsync("/api/v1/citizen/auth/code", new { channel = "email", destination = "Resident@Example.org" })).JsonAsync();
        Assert.Equal("r•••@example.org", sent.GetProperty("sentTo").GetString());
        var mail = Assert.Single(smtp.Received, m => m.To.SequenceEqual(["resident@example.org"]));
        var code = System.Text.RegularExpressions.Regex.Match(mail.Message.TextBody, @"\b\d{6}\b").Value;

        Assert.Equal(HttpStatusCode.Unauthorized, (await portal.PostAsJsonAsync("/api/v1/citizen/auth/verify",
            new { channel = "email", destination = "resident@example.org", code = code == "000000" ? "111111" : "000000" })).StatusCode);
        var session = await (await portal.PostAsJsonAsync("/api/v1/citizen/auth/verify",
            new { channel = "email", destination = "resident@example.org", code, fullName = "Ayan Hussein" })).JsonAsync();
        var citizen = factory.Client("demo-municipality", session.GetProperty("accessToken").GetString());

        var created = await (await citizen.PostAsJsonAsync("/api/v1/public/complaints", new
        {
            complaintType = "service-request", category = "POTHOLE", confidentiality = "public", subject = "Pothole on my street",
            description = "Deep pothole in front of house 12.", fields = new { district = "NORTH", location = "Main St 12", blockingTraffic = false },
            complainant = new { fullName = "Ayan Hussein", email = "resident@example.org" }
        })).JsonAsync();
        var mine = await (await citizen.GetAsync("/api/v1/citizen/complaints")).JsonAsync();
        var item = Assert.Single(mine.EnumerateArray());
        Assert.Equal(created.GetProperty("referenceNumber").GetString(), item.GetProperty("referenceNumber").GetString());
        var detail = await (await citizen.GetAsync($"/api/v1/citizen/complaints/{item.GetProperty("id").GetString()}")).JsonAsync();
        Assert.Equal(created.GetProperty("referenceNumber").GetString(), detail.GetProperty("referenceNumber").GetString());

        // Citizen sessions have no staff access, and the feature is off where the institution has not enabled it.
        Assert.Equal(HttpStatusCode.Forbidden, (await citizen.GetAsync("/api/v1/complaints")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/citizen/auth/code",
            new { channel = "email", destination = "resident@example.org" })).StatusCode);
    }
}
