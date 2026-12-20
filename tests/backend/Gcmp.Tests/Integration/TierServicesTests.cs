using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Gcmp.Tests.Integration;

/// <summary>
/// The Harari Attorney General Bureau's four-tier grievance ladder (Woreda / Branch Office → Directorate / Work Process →
/// Deputy Bureau Head → Attorney General / Bureau Head): documents staged before submission and checked by the server,
/// routing to the office the applicant chooses, the automatic receipt and decision letter, escalation to the next tier,
/// drafts and the service rating.
/// </summary>
public class TierServicesTests(GcmpApiFactory factory) : IClassFixture<GcmpApiFactory>
{
    private const string Tenant = "harari-ag";

    private static async Task<string> StageAsync(HttpClient client, string name, int size = 2048, bool pdf = true)
    {
        var response = await PostFileAsync(client, "/api/v1/public/uploads", name, size, pdf);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.JsonAsync()).GetProperty("token").GetString()!;
    }

    private static Task<HttpResponseMessage> PostFileAsync(HttpClient client, string url, string name, int size = 2048, bool pdf = true,
        Dictionary<string, string>? form = null)
    {
        var bytes = new byte[size];
        if (pdf) Encoding.ASCII.GetBytes("%PDF-1.4\n").CopyTo(bytes, 0);
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Add(file, "file", name);
        foreach (var (key, value) in form ?? []) content.Add(new StringContent(value), key);
        return client.PostAsync(url, content);
    }

    private static Dictionary<string, object?> Tier1Fields(string petition, string? response, string branch = "BR-AMIR-NUR") => new()
    {
        ["age"] = 34, ["sex"] = "male", ["address"] = "Amir-Nur, Kebele 05", ["petitionDate"] = "2026-10-01",
        ["prosecutorFileNumber"] = "HR/AN/123/2026", ["policeStation"] = "Amir-Nur Police Station", ["crimeType"] = "Theft",
        ["branchOffice"] = branch, ["actionDate"] = "2026-10-15", ["grievanceSummary"] = "decision-not-to-prosecute",
        ["detailedPetition"] = new[] { petition }, ["branchResponse"] = response is null ? null : new[] { response }
    };

    private static object Tier1(Dictionary<string, object?> fields, string confidentiality = "public", string? phone = "+251911555666", object? draft = null) => new
    {
        complaintType = "tier-1", category = "TIER1-GRIEVANCE", confidentiality, fields,
        complainant = new { fullName = "Ahmed Abdullahi Yusuf", phone, email = "ahmed@example.org", preferredLanguage = "en" },
        draft
    };

    private async Task<(string Id, string Reference, string Code)> SubmitTier1Async(string branch = "BR-AMIR-NUR")
    {
        var client = factory.Client(Tenant);
        var fields = Tier1Fields(await StageAsync(client, "petition.pdf"), await StageAsync(client, "response.pdf"), branch);
        var response = await client.PostAsJsonAsync("/api/v1/public/complaints", Tier1(fields));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var json = await response.JsonAsync();
        return (json.GetProperty("id").GetString()!, json.GetProperty("referenceNumber").GetString()!, json.GetProperty("trackingCode").GetString()!);
    }

    private async Task<JsonElement> TrackAsync(string reference, string code)
    {
        var response = await factory.Client(Tenant).PostAsJsonAsync("/api/v1/public/complaints/track", new { referenceNumber = reference, trackingCode = code });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.JsonAsync();
    }

    private static IEnumerable<string?> ErrorFields(JsonElement problem) =>
        problem.TryGetProperty("errors", out var errors) ? errors.EnumerateArray().Select(e => e.GetProperty("field").GetString()) : [];

    [Fact]
    public async Task Tier1_grievance_is_routed_to_the_chosen_branch_decided_and_escalated_to_tier2()
    {
        var client = factory.Client(Tenant);
        var petition = await StageAsync(client, "petition.pdf");
        var branchResponse = await StageAsync(client, "branch-response.pdf");
        var submit = await client.PostAsJsonAsync("/api/v1/public/complaints", Tier1(Tier1Fields(petition, branchResponse)));
        Assert.True(submit.StatusCode == HttpStatusCode.Created, await submit.Content.ReadAsStringAsync());
        var created = await submit.JsonAsync();
        var id = created.GetProperty("id").GetString()!;
        var reference = created.GetProperty("referenceNumber").GetString()!;
        var code = created.GetProperty("trackingCode").GetString()!;
        Assert.Matches(@"^HRAG-\d{4}-T1-\d{5}$", reference);
        Assert.True(created.GetProperty("hasReceipt").GetBoolean());
        Assert.Equal(2, created.GetProperty("attachedFiles").GetInt32());

        // Routed to the head of the branch office the applicant chose; another branch cannot see it.
        var amirNur = await factory.LoginAsync(Tenant, "branch.amirnur");
        var detail = await (await amirNur.GetAsync($"/api/v1/complaints/{id}")).JsonAsync();
        Assert.Equal("BR-AMIR-NUR", detail.GetProperty("assignedUnit").GetProperty("code").GetString());
        Assert.Equal(1, detail.GetProperty("tier").GetInt32());
        Assert.Contains(detail.GetProperty("fields").EnumerateArray(), f => f.GetProperty("key").GetString() == "detailedPetition" && f.GetProperty("value").GetString() == "petition.pdf");
        var abadir = await factory.LoginAsync(Tenant, "branch.abadir");
        Assert.Equal(HttpStatusCode.NotFound, (await abadir.GetAsync($"/api/v1/complaints/{id}")).StatusCode);
        var evidence = await (await amirNur.GetAsync($"/api/v1/complaints/{id}/evidence")).JsonAsync();
        Assert.Equal(["branch-response", "detailed-petition"], evidence.EnumerateArray().Select(e => e.GetProperty("evidenceType").GetProperty("code").GetString()).Order());

        // The registration receipt was issued at submission and the applicant can download it.
        var tracked = await TrackAsync(reference, code);
        var receipt = Assert.Single(tracked.GetProperty("documents").EnumerateArray());
        var download = await client.PostAsJsonAsync($"/api/v1/public/complaints/documents/{receipt.GetProperty("id").GetString()}", new { referenceNumber = reference, trackingCode = code });
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
        Assert.False(tracked.GetProperty("escalation").GetProperty("available").GetBoolean());

        // The branch head accepts the grievance and issues the written decision; the decision letter is produced automatically.
        Assert.Equal(HttpStatusCode.OK, (await amirNur.ActAsync(id, "accept", "submitted", new { priority = "normal" })).StatusCode);
        var decided = await amirNur.ActAsync(id, "issue-decision", "examination",
            new { decisionType = "dismissed", decisionSummary = "The branch office acted within the law; the grievance is dismissed." });
        Assert.True(decided.IsSuccessStatusCode, await decided.Content.ReadAsStringAsync());
        Assert.Equal("closed", (await decided.JsonAsync()).GetProperty("status").GetProperty("code").GetString());

        tracked = await TrackAsync(reference, code);
        Assert.Equal(2, tracked.GetProperty("documents").GetArrayLength());
        var escalation = tracked.GetProperty("escalation");
        Assert.True(escalation.GetProperty("available").GetBoolean());
        Assert.Equal("tier-2", escalation.GetProperty("target").GetProperty("code").GetString());

        // The Tier 2 application is pre-filled from the decided case, and the Tier 1 decision letter is attached automatically.
        var prefillResponse = await client.PostAsJsonAsync("/api/v1/public/complaints/escalation", new { referenceNumber = reference, trackingCode = code });
        Assert.True(prefillResponse.IsSuccessStatusCode, await prefillResponse.Content.ReadAsStringAsync());
        var prefill = await prefillResponse.JsonAsync();
        var values = prefill.GetProperty("fields");
        Assert.Equal("BR-AMIR-NUR", values.GetProperty("tier1Office").GetString());
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", values.GetProperty("tier1DecisionDate").GetString()!);
        Assert.Equal("HR/AN/123/2026", values.GetProperty("prosecutorFileNumber").GetString());
        Assert.Contains("tier1Decision", prefill.GetProperty("autoAttachedFields").EnumerateArray().Select(x => x.GetString()));

        var tier2Fields = values.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
        tier2Fields["targetUnit"] = "CRIMINAL-DIR";
        tier2Fields["detailedPetition"] = new[] { await StageAsync(client, "appeal-petition.pdf") };
        var tier2 = new
        {
            complaintType = "tier-2", category = "TIER2-GRIEVANCE", confidentiality = "public", fields = tier2Fields,
            complainant = new { fullName = "Ahmed Abdullahi Yusuf", phone = "+251911555666", preferredLanguage = "en" },
            escalation = new { referenceNumber = reference, trackingCode = code }
        };
        var submit2 = await client.PostAsJsonAsync("/api/v1/public/complaints", tier2);
        Assert.True(submit2.StatusCode == HttpStatusCode.Created, await submit2.Content.ReadAsStringAsync());
        var created2 = await submit2.JsonAsync();
        var id2 = created2.GetProperty("id").GetString()!;
        var reference2 = created2.GetProperty("referenceNumber").GetString()!;
        Assert.Matches(@"^HRAG-\d{4}-T2-\d{5}$", reference2);
        Assert.Equal(reference, created2.GetProperty("escalatedFrom").GetString());

        // Routed to the head of the directorate the applicant chose, with the earlier decision letter in its slot.
        var criminal = await factory.LoginAsync(Tenant, "head.criminal");
        var detail2 = await (await criminal.GetAsync($"/api/v1/complaints/{id2}")).JsonAsync();
        Assert.Equal("CRIMINAL-DIR", detail2.GetProperty("assignedUnit").GetProperty("code").GetString());
        Assert.Equal(reference, detail2.GetProperty("escalatedFrom").GetProperty("referenceNumber").GetString());
        var evidence2 = await (await criminal.GetAsync($"/api/v1/complaints/{id2}/evidence")).JsonAsync();
        Assert.Contains(evidence2.EnumerateArray(), e => e.GetProperty("evidenceType").GetProperty("code").GetString() == "tier1-decision");

        // The earlier case now shows where it went, and cannot be escalated a second time.
        tracked = await TrackAsync(reference, code);
        Assert.Equal(reference2, tracked.GetProperty("escalatedTo").GetString());
        Assert.False(tracked.GetProperty("escalation").GetProperty("available").GetBoolean());
        tier2Fields["detailedPetition"] = new[] { await StageAsync(client, "again.pdf") };
        var again = await client.PostAsJsonAsync("/api/v1/public/complaints", tier2 with { });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("escalation", ErrorFields(await again.JsonAsync()));
    }

    [Fact]
    public async Task Required_documents_identity_rules_and_the_tenant_file_limit_are_enforced_by_the_server()
    {
        var client = factory.Client(Tenant);
        var petition = await StageAsync(client, "petition.pdf");

        // The branch response is a required document slot.
        var missing = await client.PostAsJsonAsync("/api/v1/public/complaints", Tier1(Tier1Fields(petition, null)));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("fields.branchResponse", ErrorFields(await missing.JsonAsync()));

        // A token that was never issued (or has expired) is rejected.
        var unknown = await client.PostAsJsonAsync("/api/v1/public/complaints", Tier1(Tier1Fields(petition, "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Contains("fields.branchResponse", ErrorFields(await unknown.JsonAsync()));

        // Identity is mandatory for the tiers (no anonymous filing) and a phone number is required.
        var response = await StageAsync(client, "response.pdf");
        var anonymous = await client.PostAsJsonAsync("/api/v1/public/complaints", Tier1(Tier1Fields(petition, response), confidentiality: "anonymous"));
        Assert.Contains("confidentiality", ErrorFields(await anonymous.JsonAsync()));
        var noPhone = await client.PostAsJsonAsync("/api/v1/public/complaints", Tier1(Tier1Fields(petition, response), phone: null));
        Assert.Contains("complainant.phone", ErrorFields(await noPhone.JsonAsync()));

        // Harari AG allows 10 MB per file (stricter than the platform's 20 MB), and the content must match the type.
        var tooLarge = await PostFileAsync(client, "/api/v1/public/uploads", "big.pdf", 11 * 1024 * 1024);
        Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);
        Assert.Contains("10", (await tooLarge.JsonAsync()).GetProperty("errors")[0].GetProperty("message").GetString());
        var fake = await PostFileAsync(client, "/api/v1/public/uploads", "fake.pdf", pdf: false);
        Assert.Equal(HttpStatusCode.BadRequest, fake.StatusCode);

        // The form tells the client about the stricter limit and the four services.
        var form = await (await client.GetAsync("/api/v1/public/complaint-form")).JsonAsync();
        Assert.Equal(10, form.GetProperty("upload").GetProperty("maxFileSizeMb").GetInt32());
        var tier1 = form.GetProperty("complaintTypes").EnumerateArray().First(t => t.GetProperty("value").GetString() == "tier-1");
        Assert.Equal(["public", "confidential"], tier1.GetProperty("identityModes").EnumerateArray().Select(m => m.GetString()));
        Assert.Contains("Step 1", tier1.GetProperty("instructions").GetString());
        Assert.DoesNotContain(form.GetProperty("complaintTypes").EnumerateArray(), t => t.GetProperty("value").GetString() == "legal-appeal");
        var branches = await (await client.GetAsync("/api/v1/public/lookups/organization-units?types=branch-office")).JsonAsync();
        Assert.Equal(9, branches.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task A_draft_is_saved_resumed_and_removed_when_the_application_is_submitted()
    {
        var client = factory.Client(Tenant);
        var petition = await StageAsync(client, "petition.pdf");
        var data = new { step = "details", values = new { branchOffice = "BR-SOFI", petition } };
        var saved = await (await client.PostAsJsonAsync("/api/v1/public/drafts", new { complaintType = "tier-1", data, uploads = new[] { petition } })).JsonAsync();
        var number = saved.GetProperty("draftNumber").GetString()!;
        var resumeCode = saved.GetProperty("resumeCode").GetString()!;
        Assert.StartsWith("DR-", number);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/v1/public/drafts/open", new { draftNumber = number, resumeCode = "WRNG-CODE" })).StatusCode);
        var opened = await (await client.PostAsJsonAsync("/api/v1/public/drafts/open", new { draftNumber = number, resumeCode })).JsonAsync();
        Assert.Equal("BR-SOFI", opened.GetProperty("data").GetProperty("values").GetProperty("branchOffice").GetString());
        Assert.Equal("tier-1", opened.GetProperty("complaintType").GetString());

        var update = await client.PostAsJsonAsync("/api/v1/public/drafts", new { draftNumber = number, resumeCode, complaintType = "tier-1", data = new { step = "attachments" } });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.False((await update.JsonAsync()).TryGetProperty("resumeCode", out var again) && again.ValueKind == JsonValueKind.String);

        // The file uploaded before saving is still usable, and submitting removes the draft.
        var fields = Tier1Fields(petition, await StageAsync(client, "response.pdf"), "BR-SOFI");
        var submit = await client.PostAsJsonAsync("/api/v1/public/complaints", Tier1(fields, draft: new { draftNumber = number, resumeCode }));
        Assert.True(submit.StatusCode == HttpStatusCode.Created, await submit.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/v1/public/drafts/open", new { draftNumber = number, resumeCode })).StatusCode);
    }

    [Fact]
    public async Task The_applicant_rates_the_service_and_adds_documents_from_the_tracking_page()
    {
        var (id, reference, code) = await SubmitTier1Async("BR-HAKIM");
        var client = factory.Client(Tenant);

        var rated = await client.PostAsJsonAsync("/api/v1/public/complaints/rating", new { referenceNumber = reference, trackingCode = code, stage = "intake", stars = 4, comment = "Clear form." });
        Assert.True(rated.IsSuccessStatusCode, await rated.Content.ReadAsStringAsync());
        Assert.Equal(4, (await rated.JsonAsync()).GetProperty("ratings")[0].GetProperty("stars").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/public/complaints/rating", new { referenceNumber = reference, trackingCode = code, stage = "intake", stars = 9 })).StatusCode);
        var tooEarly = await client.PostAsJsonAsync("/api/v1/public/complaints/rating", new { referenceNumber = reference, trackingCode = code, stage = "decision", stars = 5 });
        Assert.False(tooEarly.IsSuccessStatusCode);
        Assert.Equal("rating.notYet", (await tooEarly.JsonAsync()).GetProperty("code").GetString());

        // While the case is open the applicant can add documents with the tracking code (no time-limited upload link).
        var tracked = await TrackAsync(reference, code);
        Assert.True(tracked.GetProperty("canUpload").GetBoolean());
        var added = await PostFileAsync(client, "/api/v1/public/complaints/attachments", "more.pdf",
            form: new() { ["referenceNumber"] = reference, ["trackingCode"] = code, ["evidenceType"] = "supporting-document" });
        Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync());
        var wrongCode = await PostFileAsync(client, "/api/v1/public/complaints/attachments", "more.pdf",
            form: new() { ["referenceNumber"] = reference, ["trackingCode"] = "XXXX-YYYY", ["evidenceType"] = "supporting-document" });
        Assert.Equal(HttpStatusCode.NotFound, wrongCode.StatusCode);

        // Staff see the rating on the case, and the ratings report summarises it per service.
        var head = await factory.LoginAsync(Tenant, "branch.hakim");
        var detail = await (await head.GetAsync($"/api/v1/complaints/{id}")).JsonAsync();
        Assert.Equal("intake", detail.GetProperty("ratings")[0].GetProperty("stage").GetString());
        var ag = await factory.LoginAsync(Tenant, "ag");
        var report = await (await ag.GetAsync("/api/v1/reports/service-ratings")).JsonAsync();
        Assert.Contains(report.GetProperty("rows").EnumerateArray(), r => r.GetProperty("code").GetString() == "tier-1");
    }
}
