using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.Complaints;
using Gcmp.Application.Identity;
using Gcmp.Application.Lookups;
using Gcmp.Application.Reporting;
using Gcmp.Application.Workflow;
using Gcmp.SharedKernel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Gcmp.Api.Controllers;

[Route("api/v1/config")]
public sealed class ConfigController(ClientConfigurationService client) : ApiControllerBase
{
    [HttpGet("client")]
    public Task<ClientConfiguration> Client(CancellationToken ct) => client.ClientAsync(ct);
}

[Route("api/v1/lookups")]
public sealed class LookupsController(LookupService lookups) : ApiControllerBase
{
    [HttpGet("{list}")]
    public Task<PagedResult<OptionDto>> Get(string list, [FromQuery] LookupQuery query, CancellationToken ct) => lookups.GetAsync(list, query, publicOnly: false, ct);
}

[Route("api/v1/complaints")]
public sealed class ComplaintsController(
    ComplaintQueryService queries, ComplaintFormService forms, ComplaintSubmissionService submissions, CaseService cases, EvidenceService evidence) : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<ComplaintListItem>> List([FromQuery] ComplaintListQuery query, CancellationToken ct) => queries.ListAsync(query, ct);

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] ComplaintListQuery query, [FromQuery] string format = "xlsx", [FromQuery] string scope = "all", CancellationToken ct = default)
    {
        var file = await queries.ExportAsync(query, format, scope, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpGet("form")]
    public Task<ComplaintFormDefinition> Form(CancellationToken ct) => forms.GetAsync(staff: true, ct);

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ComplaintSubmission body, CancellationToken ct) =>
        StatusCode(201, await submissions.SubmitAsync(body, staff: true, IdempotencyKey, ct));

    /// <summary>Uploads a file for an application being registered (assisted intake); the submission claims it.</summary>
    [HttpPost("uploads")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<StagedUploadDto> Stage(IFormFile file, [FromServices] StagedUploadService uploads, [FromServices] IUserContextAccessor users, CancellationToken ct)
    {
        var u = await users.GetAsync(ct);
        u.Require("complaints.create");
        return await uploads.StageAsync(new UploadedFile(file.FileName, file.Length, file.OpenReadStream), u.UserId, ct);
    }

    [HttpGet("{id:guid}")]
    public Task<ComplaintDetail> Get(Guid id, CancellationToken ct) => queries.GetAsync(id, ct);

    [HttpGet("{id:guid}/history")]
    public Task<List<TimelineEntry>> History(Guid id, CancellationToken ct) => queries.HistoryAsync(id, ct);

    [HttpPost("{id:guid}/actions/{actionCode}")]
    public async Task<ComplaintDetail> Act(Guid id, string actionCode, [FromBody] WorkflowActionRequest body, CancellationToken ct)
    {
        await cases.ExecuteActionAsync(id, actionCode, body, IdempotencyKey, ct);
        return await queries.GetAsync(id, ct);
    }

    [HttpGet("{id:guid}/notes")]
    public Task<List<CaseNoteDto>> Notes(Guid id, CancellationToken ct) => cases.NotesAsync(id, ct);

    [HttpPost("{id:guid}/notes")]
    public Task<CaseNoteDto> AddNote(Guid id, [FromBody] NoteRequest body, CancellationToken ct) => cases.AddNoteAsync(id, body, ct);

    [HttpGet("{id:guid}/evidence")]
    public Task<List<EvidenceItemDto>> Evidence(Guid id, CancellationToken ct) => evidence.ListAsync(id, ct);

    [HttpPost("{id:guid}/evidence")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public Task<EvidenceItemDto> Upload(Guid id, IFormFile file, [FromForm] string? evidenceType, [FromForm] string? description, CancellationToken ct) =>
        evidence.UploadAsStaffAsync(id, new UploadedFile(file.FileName, file.Length, file.OpenReadStream), evidenceType, description, ct);
}

[Route("api/v1/evidence")]
public sealed class EvidenceController(EvidenceService evidence) : ApiControllerBase
{
    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Content(Guid id, [FromQuery] string disposition = "attachment", CancellationToken ct = default)
    {
        var (content, contentType, fileName) = await evidence.OpenAsync(id, ct);
        Response.Headers.CacheControl = "no-store";
        return disposition == "inline" && contentType is "application/pdf" or "image/png" or "image/jpeg"
            ? File(content, contentType)
            : File(content, contentType, fileName);
    }

    /// <summary>A watermarked working copy (PDF) of a PDF or image; the original is never modified.</summary>
    [HttpGet("{id:guid}/copy")]
    public async Task<IActionResult> Copy(Guid id, CancellationToken ct)
    {
        var (content, fileName) = await evidence.CopyAsync(id, ct);
        Response.Headers.CacheControl = "no-store";
        return File(content, "application/pdf", fileName);
    }
}

[Route("api/v1/panels")]
public sealed class PanelsController(PanelService panels, ComplaintQueryService queries) : ApiControllerBase
{
    [HttpPost("{id:guid}/conflict")]
    public async Task<ComplaintDetail> Conflict(Guid id, [FromBody] ConflictRequest body, CancellationToken ct) =>
        await queries.GetAsync(await panels.DeclareConflictAsync(id, body, ct), ct);

    [HttpPost("{id:guid}/vote")]
    public async Task<ComplaintDetail> Vote(Guid id, [FromBody] VoteRequest body, CancellationToken ct) =>
        await queries.GetAsync(await panels.VoteAsync(id, body, ct), ct);
}

[Route("api/v1/tasks")]
public sealed class TasksController(TaskService tasks) : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<TaskItem>> List([FromQuery] TaskListQuery query, CancellationToken ct) => tasks.ListAsync(query, ct);

    [HttpGet("summary")]
    public Task<TaskSummary> Summary(CancellationToken ct) => tasks.SummaryAsync(ct);

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] TaskListQuery query, [FromQuery] string format = "xlsx", [FromQuery] string scope = "all", CancellationToken ct = default)
    {
        var file = await tasks.ExportAsync(query, format, scope, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpPost("{id:guid}/claim")]
    public Task<TaskItem> Claim(Guid id, CancellationToken ct) => tasks.ClaimAsync(id, ct);
}

[Route("api/v1/dashboard")]
public sealed class DashboardController(DashboardService dashboard) : ApiControllerBase
{
    [HttpGet]
    public Task<List<DashboardWidget>> Get(CancellationToken ct) => dashboard.GetAsync(ct);
}

[Route("api/v1/reports")]
public sealed class ReportsController(ReportService reports) : ApiControllerBase
{
    [HttpGet]
    public Task<List<ReportDefinitionDto>> List(CancellationToken ct) => reports.ListAsync(ct);

    [HttpGet("{code}")]
    public Task<ReportResult> Run(string code, [FromQuery] ReportQuery query, CancellationToken ct) => reports.RunAsync(code, query, ct);

    [HttpGet("{code}/export")]
    public async Task<IActionResult> Export(string code, [FromQuery] ReportQuery query, [FromQuery] string format = "xlsx", CancellationToken ct = default)
    {
        var file = await reports.ExportAsync(code, query, format, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }
}

[Route("api/v1/notifications")]
public sealed class NotificationsController(InAppNotificationService notifications) : ApiControllerBase
{
    [HttpGet]
    public Task<NotificationPage> List([FromQuery] bool unreadOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        notifications.ListAsync(unreadOnly, page, pageSize, ct);

    [HttpGet("unread-count")]
    public async Task<object> UnreadCount(CancellationToken ct) => new { count = await notifications.UnreadCountAsync(ct) };

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct) { await notifications.MarkReadAsync(id, ct); return NoContent(); }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll(CancellationToken ct) { await notifications.MarkReadAsync(null, ct); return NoContent(); }
}

/// <summary>Records management on a case: archive state, legal hold.</summary>
[Route("api/v1/complaints/{id:guid}/records")]
public sealed class ComplaintRecordsController(Gcmp.Application.Records.RecordsService records) : ApiControllerBase
{
    [HttpGet]
    public Task<Gcmp.Application.Records.RecordsState> Get(Guid id, CancellationToken ct) => records.StateAsync(id, ct);

    [HttpPost("legal-hold")]
    public Task<Gcmp.Application.Records.RecordsState> Hold(Guid id, [FromBody] Gcmp.Application.Records.LegalHoldRequest body, CancellationToken ct) =>
        records.SetLegalHoldAsync(id, body, ct);

    [HttpPost("legal-hold/release")]
    public Task<Gcmp.Application.Records.RecordsState> Release(Guid id, [FromBody] Gcmp.Application.Records.LegalHoldRequest body, CancellationToken ct) =>
        records.ReleaseLegalHoldAsync(id, body, ct);
}

/// <summary>Letters and receipts issued for a case (PDF with QR verification).</summary>
[Route("api/v1/complaints/{id:guid}/documents")]
public sealed class ComplaintDocumentsController(Gcmp.Application.Documents.DocumentService documents) : ApiControllerBase
{
    [HttpGet]
    public Task<Gcmp.Application.Documents.ComplaintDocuments> List(Guid id, CancellationToken ct) => documents.ListAsync(id, ct);

    [HttpPost]
    public Task<Gcmp.Application.Documents.IssuedDocumentDto> Issue(Guid id, [FromBody] Gcmp.Application.Documents.IssueDocumentRequest body, CancellationToken ct) =>
        documents.IssueAsync(id, body, ct);

    [HttpGet("{documentId:guid}/file")]
    public async Task<IActionResult> Download(Guid id, Guid documentId, CancellationToken ct)
    {
        var (content, fileName) = await documents.OpenAsync(id, documentId, ct);
        return File(content, "application/pdf", fileName);
    }

    [HttpPost("{documentId:guid}/revoke")]
    public Task<Gcmp.Application.Documents.IssuedDocumentDto> Revoke(Guid id, Guid documentId, [FromBody] Gcmp.Application.Documents.RevokeDocumentRequest body, CancellationToken ct) =>
        documents.RevokeAsync(id, documentId, body, ct);
}

/// <summary>Signed-in citizens (public portal accounts, feature switch citizenRegistration).</summary>
[Route("api/v1/citizen")]
public sealed class CitizenController(CitizenService citizens, AuthService auth, Microsoft.AspNetCore.Hosting.IWebHostEnvironment environment) : ApiControllerBase
{
    private const string RefreshCookie = "gcmp_crt";
    private const string CookiePath = "/api/v1/citizen/auth";

    [AllowAnonymous]
    [HttpPost("auth/code")]
    [EnableRateLimiting("login")]
    public Task<CitizenCodeSent> SendCode([FromBody] CitizenCodeRequest body, CancellationToken ct) => citizens.SendCodeAsync(body, ct);

    [AllowAnonymous]
    [HttpPost("auth/verify")]
    [EnableRateLimiting("login")]
    public async Task<object> Verify([FromBody] CitizenVerifyRequest body, CancellationToken ct) => Issue(await citizens.VerifyAsync(body, ct));

    [AllowAnonymous]
    [HttpPost("auth/refresh")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var token = Request.Cookies[RefreshCookie];
        if (string.IsNullOrEmpty(token)) return Unauthorized(new { title = "The session has expired.", status = 401, code = "auth.expired" });
        var result = await auth.RefreshAsync(token, ct);
        if (result.User.Roles.Count > 0 || result.User.Permissions.Count > 0) return Unauthorized(new { title = "The session has expired.", status = 401, code = "auth.expired" });
        return Ok(Issue(result));
    }

    [AllowAnonymous]
    [HttpPost("auth/logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(Request.Cookies[RefreshCookie], ct);
        Response.Cookies.Delete(RefreshCookie, new CookieOptions { Path = CookiePath });
        return NoContent();
    }

    [HttpGet("me")]
    public Task<CitizenProfile> Me(CancellationToken ct) => citizens.ProfileAsync(ct);

    [HttpPut("me")]
    public Task<CitizenProfile> UpdateMe([FromBody] CitizenProfileRequest body, CancellationToken ct) => citizens.UpdateProfileAsync(body, ct);

    [HttpGet("complaints")]
    public Task<List<CitizenComplaintItem>> Complaints(CancellationToken ct) => citizens.ComplaintsAsync(ct);

    [HttpGet("complaints/{id:guid}")]
    public Task<PublicTrackingResult> Complaint(Guid id, CancellationToken ct) => citizens.ComplaintAsync(id, ct);

    [HttpPost("complaints/{id:guid}/respond")]
    public Task<PublicTrackingResult> Respond(Guid id, [FromBody] CitizenRespondRequest body, CancellationToken ct) => citizens.RespondAsync(id, body, ct);

    private object Issue(LoginResult result)
    {
        Response.Cookies.Append(RefreshCookie, result.RefreshToken, new CookieOptions
        {
            HttpOnly = true, Secure = !environment.IsDevelopment() || Request.IsHttps, SameSite = SameSiteMode.Strict, Path = CookiePath, Expires = result.RefreshExpiresAt
        });
        return new { result.AccessToken, result.ExpiresAt, result.User };
    }
}
