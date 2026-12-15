using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Identity;
using Gcmp.Application.Records;
using Gcmp.Domain;
using Gcmp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gcmp.Tests.Integration;

/// <summary>Two-step verification, tamper-evident audit, records retention, documents, delivery log and platform hardening.</summary>
public class HardeningTests(GcmpApiFactory factory) : IClassFixture<GcmpApiFactory>
{
    private static async Task<JsonElement> PostJson(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{url} → {(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }

    private Task<HttpResponseMessage> Login(string tenant, string user) =>
        factory.Client(tenant).PostAsJsonAsync("/api/v1/auth/login", new { userName = user, password = GcmpApiFactory.Password });

    private HttpClient WithToken(string tenant, JsonElement session) =>
        factory.Client(tenant, session.GetProperty("accessToken").GetString());

    private async Task<T> InTenantAsync<T>(string tenant, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.GetRequiredService<ITenantScopeFactory>().CreateScope(tenant);
        return await action(scope.Services);
    }

    [Fact]
    public async Task Two_step_verification_is_optional_and_set_up_per_user()
    {
        var meron = await factory.LoginAsync("harari-ag", "investigator2");
        var status = await (await meron.GetAsync("/api/v1/me/mfa")).JsonAsync();
        Assert.False(status.GetProperty("enabled").GetBoolean());
        Assert.False(status.GetProperty("required").GetBoolean());

        var setup = await PostJson(meron, "/api/v1/me/mfa/setup", new { method = "totp" });
        var secret = setup.GetProperty("secret").GetString()!;
        Assert.StartsWith("data:image/png;base64,", setup.GetProperty("qrCodeDataUrl").GetString());
        var enabled = await PostJson(meron, "/api/v1/me/mfa/confirm", new { code = Totp.Code(secret, Totp.Step(DateTimeOffset.UtcNow)) });
        var recovery = enabled.GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToList();
        Assert.Equal(10, recovery.Count);

        // Signing in now needs a second step; other users are not affected.
        var challenge = await (await Login("harari-ag", "investigator2")).JsonAsync();
        Assert.True(challenge.GetProperty("mfaRequired").GetBoolean());
        Assert.False(challenge.TryGetProperty("accessToken", out _));
        var token = challenge.GetProperty("challengeToken").GetString();
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/auth/mfa/verify",
            new { challengeToken = token, method = "totp", code = "000000" })).StatusCode);
        var session = await PostJson(factory.Client("harari-ag"), "/api/v1/auth/mfa/verify", new { challengeToken = token, method = "recovery", code = recovery[0] });
        Assert.False(string.IsNullOrEmpty(session.GetProperty("accessToken").GetString()));
        Assert.True((await Login("harari-ag", "investigator")).IsSuccessStatusCode);
        Assert.True((await (await Login("harari-ag", "investigator")).JsonAsync()).TryGetProperty("accessToken", out _));

        // A recovery code works once.
        var again = await (await Login("harari-ag", "investigator2")).JsonAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/auth/mfa/verify",
            new { challengeToken = again.GetProperty("challengeToken").GetString(), method = "recovery", code = recovery[0] })).StatusCode);
        var next = await PostJson(factory.Client("harari-ag"), "/api/v1/auth/mfa/verify",
            new { challengeToken = again.GetProperty("challengeToken").GetString(), method = "totp", code = Totp.Code(secret, Totp.Step(DateTimeOffset.UtcNow) + 1) });

        // The user switches it off again with a code.
        var off = await PostJson(WithToken("harari-ag", next), "/api/v1/me/mfa/disable", new { method = "recovery", code = recovery[1] });
        Assert.False(off.GetProperty("enabled").GetBoolean());
        Assert.True((await (await Login("harari-ag", "investigator2")).JsonAsync()).TryGetProperty("accessToken", out _));
    }

    [Fact]
    public async Task An_administrator_can_require_two_step_verification_for_one_user()
    {
        var admin = await factory.LoginAsync("harari-ag", "admin");
        var users = await (await admin.GetAsync("/api/v1/admin/users?search=auditor")).JsonAsync();
        var auditor = users.GetProperty("items").EnumerateArray().First(u => u.GetProperty("userName").GetString() == "auditor");
        var id = auditor.GetProperty("id").GetString();
        var update = new
        {
            fullName = auditor.GetProperty("fullName").GetString(), email = auditor.GetProperty("email").GetString(), phone = (string?)null,
            unit = auditor.GetProperty("unit").GetProperty("code").GetString(),
            roles = auditor.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("code").GetString()).ToList(),
            preferredLanguage = "en", isActive = true, mfaRequired = true
        };
        var updated = await (await admin.PutAsJsonAsync($"/api/v1/admin/users/{id}", update)).JsonAsync();
        Assert.True(updated.GetProperty("mfaRequired").GetBoolean());

        var challenge = await (await Login("harari-ag", "auditor")).JsonAsync();
        Assert.True(challenge.GetProperty("setupRequired").GetBoolean());
        Assert.Contains("email", challenge.GetProperty("methods").EnumerateArray().Select(m => m.GetString()));
        var token = challenge.GetProperty("challengeToken").GetString();
        var setup = await PostJson(factory.Client("harari-ag"), "/api/v1/auth/mfa/setup", new { challengeToken = token, method = "totp" });
        var session = await PostJson(factory.Client("harari-ag"), "/api/v1/auth/mfa/verify",
            new { challengeToken = token, method = "totp", code = Totp.Code(setup.GetProperty("secret").GetString()!, Totp.Step(DateTimeOffset.UtcNow)) });
        Assert.Equal(10, session.GetProperty("recoveryCodes").GetArrayLength());

        // Required by the administrator, so the user cannot switch it off; the administrator can reset it.
        var refused = await WithToken("harari-ag", session).PostAsJsonAsync("/api/v1/me/mfa/disable",
            new { method = "recovery", code = session.GetProperty("recoveryCodes")[0].GetString() });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("mfa.required", (await refused.JsonAsync()).GetProperty("code").GetString());
        var reset = await PostJson(admin, $"/api/v1/admin/users/{id}/reset-mfa", new { });
        Assert.False(reset.GetProperty("mfaEnabled").GetBoolean());
        Assert.True((await (await Login("harari-ag", "auditor")).JsonAsync()).GetProperty("setupRequired").GetBoolean());
    }

    [Fact]
    public async Task Wrong_codes_lock_the_account()
    {
        var registry = await factory.LoginAsync("demo-municipality", "desk");
        var setup = await PostJson(registry, "/api/v1/me/mfa/setup", new { method = "totp" });
        await PostJson(registry, "/api/v1/me/mfa/confirm", new { code = Totp.Code(setup.GetProperty("secret").GetString()!, Totp.Step(DateTimeOffset.UtcNow)) });
        var token = (await (await Login("demo-municipality", "desk")).JsonAsync()).GetProperty("challengeToken").GetString();
        HttpResponseMessage last = null!;
        for (var i = 0; i < 5; i++)
            last = await factory.Client("demo-municipality").PostAsJsonAsync("/api/v1/auth/mfa/verify", new { challengeToken = token, method = "totp", code = "999999" });
        Assert.Equal("auth.locked", (await last.JsonAsync()).GetProperty("code").GetString());
        Assert.Equal("auth.locked", (await (await Login("demo-municipality", "desk")).JsonAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_audit_trail_is_hash_chained_append_only_and_tampering_is_detected()
    {
        var admin = await factory.LoginAsync("harari-ag", "admin");
        await admin.GetAsync("/api/v1/admin/users");
        var verified = await (await admin.GetAsync("/api/v1/admin/audit/verify")).JsonAsync();
        Assert.True(verified.GetProperty("intact").GetBoolean(), verified.ToString());
        Assert.True(verified.GetProperty("checked").GetInt64() > 0);

        await InTenantAsync<int>("harari-ag", async services =>
        {
            var db = services.GetRequiredService<TenantDbContext>();
            var record = await db.AuditRecords.OrderBy(a => a.Sequence).FirstAsync(a => a.Sequence > 0);
            record.Details = "changed";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            return await db.AuditRecords.Where(a => a.Id == record.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Details, "changed behind the application's back"));
        });

        var broken = await (await admin.GetAsync("/api/v1/admin/audit/verify")).JsonAsync();
        Assert.False(broken.GetProperty("intact").GetBoolean());
        Assert.Contains("changed", broken.GetProperty("problem").GetString());

        var platform = factory.CreateClient();
        var login = await (await platform.PostAsJsonAsync("/api/v1/platform/auth/login", new { userName = "platform.admin", password = GcmpApiFactory.Password })).JsonAsync();
        platform.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        Assert.True((await (await platform.GetAsync("/api/v1/platform/audit/verify")).JsonAsync()).GetProperty("intact").GetBoolean());
    }

    private async Task<(string Id, string Reference)> SubmitHarariAsync(string subject)
    {
        var response = await factory.Client("harari-ag").PostAsJsonAsync("/api/v1/public/complaints", new
        {
            complaintType = "administrative", category = "ADM-SERVICE", subcategory = "DELAY", confidentiality = "public", subject,
            description = "I applied for a certified copy of a decision three months ago and received no answer.",
            fields = new { region = "HR", woreda = "ABADIR", incidentDate = "2026-11-02", serviceRequested = "Certified copy" },
            complainant = new { fullName = "Kedir Mohammed", phone = "+251911223344", email = "kedir@example.org", preferredLanguage = "en" }
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.JsonAsync();
        return (json.GetProperty("id").GetString()!, json.GetProperty("referenceNumber").GetString()!);
    }

    [Fact]
    public async Task Retention_proposes_disposal_respects_legal_hold_and_removes_personal_data_once_approved()
    {
        var (held, heldRef) = await SubmitHarariAsync("Retention test: on hold");
        var (expired, expiredRef) = await SubmitHarariAsync("Retention test: expired");
        await InTenantAsync("harari-ag", services => services.GetRequiredService<ITenantDbContext>().Complaints
            .Where(c => c.ReferenceNumber == heldRef || c.ReferenceNumber == expiredRef)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ClosedAt, DateTimeOffset.UtcNow.AddYears(-11))));

        var ag = await factory.LoginAsync("harari-ag", "ag");
        var hold = await PostJson(ag, $"/api/v1/complaints/{held}/records/legal-hold", new { reason = "Evidence in a pending court case." });
        Assert.True(hold.GetProperty("legalHold").GetBoolean());

        var result = await InTenantAsync("harari-ag", async services =>
        {
            var config = await services.GetRequiredService<ITenantConfigurationProvider>().GetActiveAsync("harari-ag");
            return await services.GetRequiredService<RecordsService>().RunAsync(config, CancellationToken.None);
        });
        Assert.True(result.Archived >= 2);
        Assert.True(result.DisposalRequested >= 1);

        var pending = await (await ag.GetAsync("/api/v1/admin/retention/disposals?status=Pending")).JsonAsync();
        var items = pending.GetProperty("items").EnumerateArray().ToList();
        Assert.DoesNotContain(items, i => i.GetProperty("referenceNumber").GetString() == heldRef);
        var request = items.Single(i => i.GetProperty("referenceNumber").GetString() == expiredRef);
        var approved = await PostJson(ag, $"/api/v1/admin/retention/disposals/{request.GetProperty("id").GetString()}/approve", new { note = "Retention period over." });
        Assert.Equal("Completed", approved.GetProperty("status").GetString()); // approved, then disposed straight away

        var (disposedComplaint, heldComplaint) = await InTenantAsync("harari-ag", async services =>
        {
            var db = services.GetRequiredService<ITenantDbContext>();
            var all = await db.Complaints.AsNoTracking().Include(c => c.Complainant).Where(c => c.ReferenceNumber == heldRef || c.ReferenceNumber == expiredRef).ToListAsync();
            return (all.Single(c => c.ReferenceNumber == expiredRef), all.Single(c => c.ReferenceNumber == heldRef));
        });
        Assert.NotNull(disposedComplaint.DisposedAt);
        Assert.Equal("[removed]", disposedComplaint.Subject);
        Assert.Null(disposedComplaint.Complainant!.FullName);
        Assert.Null(disposedComplaint.Complainant.Email);
        Assert.Null(heldComplaint.DisposedAt);
        Assert.Equal("Kedir Mohammed", heldComplaint.Complainant!.FullName);
        Assert.NotNull(heldComplaint.ArchivedAt);
    }

    [Fact]
    public async Task Letters_carry_a_verification_code_that_the_public_can_check_until_revoked()
    {
        var (id, reference) = await SubmitHarariAsync("Document test");
        var registry = await factory.LoginAsync("harari-ag", "registry");
        var list = await (await registry.GetAsync($"/api/v1/complaints/{id}/documents")).JsonAsync();
        Assert.True(list.GetProperty("canIssue").GetBoolean());
        Assert.Contains(list.GetProperty("templates").EnumerateArray(), t => t.GetProperty("code").GetString() == "registration-receipt" && t.GetProperty("available").GetBoolean());
        Assert.Contains(list.GetProperty("templates").EnumerateArray(), t => t.GetProperty("code").GetString() == "decision-letter" && !t.GetProperty("available").GetBoolean());

        var doc = await PostJson(registry, $"/api/v1/complaints/{id}/documents", new { templateCode = "registration-receipt", language = "am" });
        var code = doc.GetProperty("verificationCode").GetString()!;
        Assert.Matches("^[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}$", code);
        var file = await registry.GetAsync($"/api/v1/complaints/{id}/documents/{doc.GetProperty("id").GetString()}/file");
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await file.Content.ReadAsByteArrayAsync())[..4]));

        var check = await (await factory.Client("harari-ag").GetAsync($"/api/v1/public/documents/verify/{code}")).JsonAsync();
        Assert.True(check.GetProperty("valid").GetBoolean());
        Assert.Equal(reference, check.GetProperty("referenceNumber").GetString());
        Assert.False((await (await factory.Client("harari-ag").GetAsync("/api/v1/public/documents/verify/AAAA-BBBB-CCCC")).JsonAsync()).GetProperty("found").GetBoolean());

        await PostJson(registry, $"/api/v1/complaints/{id}/documents/{doc.GetProperty("id").GetString()}/revoke", new { reason = "Issued with a wrong date." });
        var revoked = await (await factory.Client("harari-ag").GetAsync($"/api/v1/public/documents/verify/{code}")).JsonAsync();
        Assert.True(revoked.GetProperty("found").GetBoolean());
        Assert.False(revoked.GetProperty("valid").GetBoolean());
        Assert.Equal("Issued with a wrong date.", revoked.GetProperty("revokedReason").GetString());
    }

    [Fact]
    public async Task Failed_deliveries_are_listed_and_can_be_sent_again()
    {
        var messageId = await InTenantAsync("harari-ag", async services =>
        {
            var db = services.GetRequiredService<ITenantDbContext>();
            var message = new NotificationMessage
            {
                EventCode = "complaint-registered", Channel = "email", RecipientAddress = "someone@example.org", Language = "en", Subject = "Test",
                Body = "Body", Status = DeliveryStatus.Failed, Attempts = 3, LastError = "The mail server refused the message.", CreatedAt = DateTimeOffset.UtcNow
            };
            db.NotificationMessages.Add(message);
            await db.SaveChangesAsync();
            return message.Id;
        });
        var admin = await factory.LoginAsync("harari-ag", "admin");
        var failed = await (await admin.GetAsync("/api/v1/admin/notification-deliveries?status=Failed")).JsonAsync();
        var row = failed.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetString() == messageId.ToString());
        Assert.Equal("s•••@example.org", row.GetProperty("recipient").GetString());
        Assert.True((await (await admin.GetAsync("/api/v1/admin/notification-deliveries/summary")).JsonAsync()).GetProperty("failed").GetInt32() >= 1);

        await PostJson(admin, $"/api/v1/admin/notification-deliveries/{messageId}/retry", new { });
        var status = await InTenantAsync("harari-ag", services =>
            services.GetRequiredService<ITenantDbContext>().NotificationMessages.AsNoTracking().Where(m => m.Id == messageId).Select(m => m.Status).SingleAsync());
        Assert.Equal(DeliveryStatus.Pending, status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/v1/admin/notification-deliveries/{messageId}/retry", new { })).StatusCode);
    }

    [Fact]
    public async Task Readiness_reports_the_database_and_platform_messages_follow_the_language()
    {
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/api/health/ready")).StatusCode);

        var platform = factory.CreateClient();
        var login = await (await platform.PostAsJsonAsync("/api/v1/platform/auth/login", new { userName = "platform.admin", password = GcmpApiFactory.Password })).JsonAsync();
        platform.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        platform.DefaultRequestHeaders.AcceptLanguage.ParseAdd("am");
        var invalid = await platform.PostAsJsonAsync("/api/v1/platform/tenants", new { tenantId = "X!", name = "", templateCode = "none" });
        var errors = (await invalid.JsonAsync()).GetProperty("errors").EnumerateArray().ToList();
        Assert.Contains(errors, e => e.GetProperty("field").GetString() == "tenantId" && e.GetProperty("message").GetString()!.Contains("በፊደል"));
    }
}
