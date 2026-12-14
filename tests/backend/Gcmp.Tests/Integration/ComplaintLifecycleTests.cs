using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gcmp.Tests.Integration;

public class ComplaintLifecycleTests(GcmpApiFactory factory) : IClassFixture<GcmpApiFactory>
{
    private static object ValidSubmission(string confidentiality = "public") => new
    {
        complaintType = "administrative", category = "ADM-SERVICE", subcategory = "DELAY", confidentiality,
        subject = "Delay in issuing a document",
        description = "I applied for a certified copy of a decision three months ago and received no answer.",
        fields = new { region = "HR", woreda = "ABADIR", incidentDate = "2026-11-02", serviceRequested = "Certified copy" },
        complainant = new { fullName = "Kedir Mohammed", phone = "+251911223344", preferredLanguage = "am" }
    };

    [Fact]
    public async Task Complaint_moves_through_the_configured_workflow_to_a_decision()
    {
        var submit = await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/public/complaints", ValidSubmission());
        Assert.Equal(HttpStatusCode.Created, submit.StatusCode);
        var created = await submit.JsonAsync();
        var id = created.GetProperty("id").GetString()!;
        var reference = created.GetProperty("referenceNumber").GetString()!;
        Assert.Matches(@"^HRAG-\d{4}-AD-\d{5}$", reference);

        var registry = await factory.LoginAsync("harari-ag", "registry");
        Assert.Equal(HttpStatusCode.OK, (await registry.ActAsync(id, "register", "submitted", new { priority = "normal" })).StatusCode);

        var head = await factory.LoginAsync("harari-ag", "office.head");
        var investigators = await (await head.GetAsync("/api/v1/lookups/users?role=investigator")).JsonAsync();
        var lensa = investigators.GetProperty("items").EnumerateArray().First(u => u.GetProperty("label").GetString()!.StartsWith("Lensa")).GetProperty("value").GetString();
        Assert.Equal(HttpStatusCode.OK, (await head.ActAsync(id, "assign", "registered", new { assignee = lensa })).StatusCode);

        // A different investigator cannot act on a case assigned to someone else.
        var other = await factory.LoginAsync("harari-ag", "investigator2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/complaints/{id}")).StatusCode);

        var investigator = await factory.LoginAsync("harari-ag", "investigator");
        var tasks = await (await investigator.GetAsync("/api/v1/tasks?scope=mine")).JsonAsync();
        Assert.Contains(tasks.GetProperty("items").EnumerateArray(), t => t.GetProperty("complaintId").GetString() == id);
        var findings = await investigator.ActAsync(id, "submit-findings", "investigation",
            new { findings = "The request was received but never processed because of a missing internal approval step.", recommendation = "uphold" },
            new Dictionary<string, object>
            {
                ["parties-heard"] = new { answer = "yes" }, ["evidence-reviewed"] = new { answer = "yes" },
                ["legal-basis"] = new { answer = "yes", comment = "Service charter." }
            });
        Assert.Equal(HttpStatusCode.OK, findings.StatusCode);

        var reviewer = await factory.LoginAsync("harari-ag", "reviewer");
        Assert.Equal(HttpStatusCode.OK, (await reviewer.ActAsync(id, "recommend-decision", "review", new { recommendationNote = "Uphold and order issuance within five days." })).StatusCode);

        var deputy = await factory.LoginAsync("harari-ag", "deputy");
        var decided = await (await deputy.ActAsync(id, "approve-decision", "decision", new { decisionType = "upheld", decisionSummary = "Upheld; the copy must be issued within five working days." })).JsonAsync();
        Assert.Equal("closed", decided.GetProperty("status").GetProperty("code").GetString());
        Assert.Single(decided.GetProperty("decisions").EnumerateArray());

        var history = await (await deputy.GetAsync($"/api/v1/complaints/{id}/history")).JsonAsync();
        Assert.Equal(["submission", "register", "assign", "submit-findings", "recommend-decision", "approve-decision"],
            history.EnumerateArray().Select(h => h.GetProperty("actionCode").GetString()));

        var tracking = await (await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/public/complaints/track",
            new { referenceNumber = reference, trackingCode = created.GetProperty("trackingCode").GetString() })).JsonAsync();
        Assert.Equal("closed", tracking.GetProperty("status").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Free_text_and_invalid_categorical_values_are_rejected()
    {
        var response = await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/public/complaints", new
        {
            complaintType = "administrative", category = "ADM-SERVICE", subcategory = "made-up", confidentiality = "public",
            subject = "Delay", description = "Long enough description of the problem for validation.",
            fields = new { region = "Somewhere I typed", serviceRequested = "x" }, complainant = new { fullName = "Test Person", phone = "+251911000000" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var fields = (await response.JsonAsync()).GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ToList();
        Assert.Contains("subcategory", fields);
        Assert.Contains("fields.region", fields);
        Assert.Contains("fields.serviceRequested", fields);
    }

    [Fact]
    public async Task Stale_workflow_actions_are_refused()
    {
        var created = await (await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/public/complaints", ValidSubmission())).JsonAsync();
        var id = created.GetProperty("id").GetString()!;
        var registry = await factory.LoginAsync("harari-ag", "registry");
        Assert.Equal(HttpStatusCode.OK, (await registry.ActAsync(id, "register", "submitted", new { priority = "low" })).StatusCode);
        var again = await registry.ActAsync(id, "register", "submitted", new { priority = "low" });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Tenants_are_isolated()
    {
        var created = await (await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/public/complaints", ValidSubmission())).JsonAsync();
        var id = created.GetProperty("id").GetString()!;

        var harariUser = await factory.LoginAsync("harari-ag", "registry");
        harariUser.DefaultRequestHeaders.Remove("X-Tenant-Id");
        harariUser.DefaultRequestHeaders.Add("X-Tenant-Id", "demo-municipality");
        Assert.Equal(HttpStatusCode.Forbidden, (await harariUser.GetAsync("/api/v1/complaints")).StatusCode);

        var municipalUser = await factory.LoginAsync("demo-municipality", "supervisor");
        Assert.Equal(HttpStatusCode.NotFound, (await municipalUser.GetAsync($"/api/v1/complaints/{id}")).StatusCode);
        var list = await (await municipalUser.GetAsync("/api/v1/complaints")).JsonAsync();
        Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(), c => c.GetProperty("id").GetString() == id);
    }

    [Fact]
    public async Task Each_tenant_uses_its_own_configuration()
    {
        var harari = await (await factory.Client("harari-ag", language: "am").GetAsync("/api/v1/public/tenant")).JsonAsync();
        var municipal = await (await factory.Client("demo-municipality").GetAsync("/api/v1/public/tenant")).JsonAsync();
        Assert.Equal("ethiopic", harari.GetProperty("calendar").GetString());
        Assert.Equal("gregory", municipal.GetProperty("calendar").GetString());
        Assert.Contains("ጠቅላይ ዐቃቤ ሕግ", harari.GetProperty("name").GetString());
        Assert.Equal("Service request", municipal.GetProperty("terminology").GetProperty("terms.complaint").GetString());

        var created = await (await factory.Client("demo-municipality").PostAsJsonAsync("/api/v1/public/complaints", new
        {
            complaintType = "service-request", category = "POTHOLE", confidentiality = "anonymous", subject = "Pothole",
            description = "Deep pothole near the school gate.", fields = new { district = "NORTH", location = "School Rd", blockingTraffic = true }
        })).JsonAsync();
        Assert.Matches(@"^RMS-\d{6}-\d{4}$", created.GetProperty("referenceNumber").GetString());
    }

    [Fact]
    public async Task Exports_produce_genuine_files()
    {
        var head = await factory.LoginAsync("harari-ag", "office.head");
        var xlsx = await head.GetAsync("/api/v1/complaints/export?format=xlsx");
        var pdf = await head.GetAsync("/api/v1/complaints/export?format=pdf&scope=page&page=1&pageSize=10");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType?.MediaType);
        Assert.Equal((byte)'P', (await xlsx.Content.ReadAsByteArrayAsync())[0]); // ZIP container "PK"
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
    }

    [Fact]
    public async Task Platform_administrators_cannot_read_tenant_records()
    {
        var login = await factory.CreateClient().PostAsJsonAsync("/api/v1/platform/auth/login", new { userName = "platform.admin", password = GcmpApiFactory.Password });
        var token = (await login.JsonAsync()).GetProperty("accessToken").GetString();
        var client = factory.Client("harari-ag", token);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/complaints")).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Tenant-Id");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/platform/tenants")).StatusCode);
    }
}
