using Gcmp.Application.Administration;
using Gcmp.Application.Complaints;
using Gcmp.Application.Identity;
using Gcmp.Application.Lookups;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Gcmp.Api.Controllers;

[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected string ApiBase => $"{Request.PathBase}/api/v1";
    protected string? IdempotencyKey => Request.Headers["X-Idempotency-Key"].FirstOrDefault();
}

[AllowAnonymous]
[Route("api/v1/public")]
public sealed class PublicController(
    ClientConfigurationService client, ComplaintFormService forms, ComplaintSubmissionService submissions,
    LookupService lookups, PublicTrackingService tracking) : ApiControllerBase
{
    [HttpGet("tenant")]
    public Task<PublicTenantProfile> Tenant(CancellationToken ct) => client.PublicProfileAsync(ApiBase, ct);

    [HttpGet("tenant/assets/{file}")]
    public async Task<IActionResult> Asset(string file, CancellationToken ct)
    {
        var asset = await client.AssetAsync(file, ct);
        if (asset is null) return NotFound();
        // URLs carry the configuration version (?v=), so a changed logo gets a new URL and can be cached.
        Response.Headers.CacheControl = "public, max-age=3600";
        return File(asset.Value.Content, asset.Value.ContentType);
    }

    [HttpGet("tenant/manifest.webmanifest")]
    public async Task<IActionResult> Manifest(CancellationToken ct)
    {
        var manifest = await client.ManifestAsync(ApiBase, ct);
        return new JsonResult(manifest) { ContentType = "application/manifest+json" };
    }

    [HttpGet("complaint-form")]
    public Task<ComplaintFormDefinition> Form(CancellationToken ct) => forms.GetAsync(staff: false, ct);

    [HttpGet("lookups/{list}")]
    public Task<Gcmp.SharedKernel.PagedResult<Gcmp.Application.Common.OptionDto>> Lookup(string list, [FromQuery] LookupQuery query, CancellationToken ct) =>
        lookups.GetAsync(list, query, publicOnly: true, ct);

    [HttpPost("complaints")]
    [EnableRateLimiting("public-submit")]
    public async Task<IActionResult> Submit([FromBody] ComplaintSubmission body, CancellationToken ct)
    {
        var result = await submissions.SubmitAsync(body with { IntakeChannel = null }, staff: false, IdempotencyKey, ct);
        return StatusCode(201, result);
    }

    [HttpPost("complaints/{referenceNumber}/attachments")]
    [EnableRateLimiting("public-submit")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public Task<EvidenceItemDto> Attach(string referenceNumber, IFormFile file, [FromForm] string? evidenceType, [FromForm] string? description, CancellationToken ct) =>
        tracking.UploadAsync(referenceNumber, Request.Headers["X-Upload-Token"].FirstOrDefault(),
            new UploadedFile(file.FileName, file.Length, file.OpenReadStream), evidenceType, description, ct);

    [HttpPost("complaints/track")]
    [EnableRateLimiting("tracking")]
    public Task<PublicTrackingResult> Track([FromBody] TrackingRequest body, CancellationToken ct) => tracking.TrackAsync(body, ct);

    /// <summary>Checks the verification code printed (as a QR code) on a letter or receipt.</summary>
    [HttpGet("documents/verify/{code}")]
    [EnableRateLimiting("tracking")]
    public Task<Gcmp.Application.Documents.DocumentVerification> VerifyDocument(string code, [FromServices] Gcmp.Application.Documents.DocumentService documents,
        CancellationToken ct) => documents.VerifyAsync(code, ct);

    [HttpPost("complaints/respond")]
    [EnableRateLimiting("tracking")]
    public Task<PublicTrackingResult> Respond([FromBody] RespondRequest body, CancellationToken ct) => tracking.RespondAsync(body, ct);

    /// <summary>Uploads a file while an application is being filled in. Returns a token the submission (or a draft) refers to.</summary>
    [HttpPost("uploads")]
    [EnableRateLimiting("tracking")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public Task<StagedUploadDto> Stage(IFormFile file, [FromServices] StagedUploadService uploads, CancellationToken ct) =>
        uploads.StageAsync(new UploadedFile(file.FileName, file.Length, file.OpenReadStream), null, ct);

    /// <summary>Saves an application as a draft (new, or an update with the draft number and resume code).</summary>
    [HttpPost("drafts")]
    [EnableRateLimiting("tracking")]
    public Task<DraftSaveResult> SaveDraft([FromBody] DraftSaveRequest body, [FromServices] SubmissionDraftService drafts, CancellationToken ct) => drafts.SaveAsync(body, ct);

    [HttpPost("drafts/open")]
    [EnableRateLimiting("tracking")]
    public Task<DraftContent> OpenDraft([FromBody] DraftReference body, [FromServices] SubmissionDraftService drafts, CancellationToken ct) => drafts.OpenAsync(body, ct);

    [HttpPost("drafts/delete")]
    [EnableRateLimiting("tracking")]
    public async Task<IActionResult> DeleteDraft([FromBody] DraftReference body, [FromServices] SubmissionDraftService drafts, CancellationToken ct)
    {
        await drafts.DeleteAsync(body, ct);
        return NoContent();
    }

    /// <summary>Downloads the receipt or decision letter of the caller's case (reference number + tracking code in the body).</summary>
    [HttpPost("complaints/documents/{documentId:guid}")]
    [EnableRateLimiting("tracking")]
    public async Task<IActionResult> Document(Guid documentId, [FromBody] TrackingRequest body, CancellationToken ct)
    {
        var (content, fileName) = await tracking.DocumentAsync(body, documentId, ct);
        return File(content, "application/pdf", fileName);
    }

    /// <summary>The next-tier application for a decided case, pre-filled from it.</summary>
    [HttpPost("complaints/escalation")]
    [EnableRateLimiting("tracking")]
    public Task<EscalationPrefill> Escalation([FromBody] TrackingRequest body, CancellationToken ct) => tracking.EscalationAsync(body, ct);

    [HttpPost("complaints/rating")]
    [EnableRateLimiting("tracking")]
    public Task<PublicTrackingResult> Rate([FromBody] RatingRequest body, CancellationToken ct) => tracking.RateAsync(body, ct);

    /// <summary>Adds a document to an open case from the tracking page.</summary>
    [HttpPost("complaints/attachments")]
    [EnableRateLimiting("public-submit")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public Task<EvidenceItemDto> AttachWithCode(IFormFile file, [FromForm] string? referenceNumber, [FromForm] string? trackingCode,
        [FromForm] string? evidenceType, [FromForm] string? description, CancellationToken ct) =>
        tracking.UploadWithCodeAsync(referenceNumber, trackingCode, new UploadedFile(file.FileName, file.Length, file.OpenReadStream), evidenceType, description, ct);
}

[Route("api/v1/auth")]
public sealed class AuthController(AuthService auth, Microsoft.AspNetCore.Hosting.IWebHostEnvironment environment) : ApiControllerBase
{
    private const string RefreshCookie = "gcmp_rt";

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<object> Login([FromBody] LoginRequest body, CancellationToken ct) => Respond(await auth.LoginTenantUserAsync(body, ct));

    /// <summary>Second sign-in step: the code from the authenticator app, email, SMS, or a recovery code.</summary>
    [AllowAnonymous]
    [HttpPost("mfa/verify")]
    [EnableRateLimiting("login")]
    public async Task<object> MfaVerify([FromBody] MfaVerifyRequest body, CancellationToken ct) => Issue(await auth.MfaVerifyAsync("tenant", body, ct));

    [AllowAnonymous]
    [HttpPost("mfa/send")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> MfaSend([FromBody] MfaChallengeRequest body, CancellationToken ct)
    {
        await auth.MfaSendAsync("tenant", body, ct);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("mfa/setup")]
    [EnableRateLimiting("login")]
    public Task<MfaSetupResult> MfaSetup([FromBody] MfaChallengeRequest body, CancellationToken ct) => auth.MfaSetupAsync("tenant", body, ct);

    internal object Respond(LoginOutcome outcome) => outcome.Mfa is { } m
        ? new { mfaRequired = true, m.ChallengeToken, m.SetupRequired, m.Methods, m.Method, m.EmailHint, m.PhoneHint, m.ExpiresAt }
        : Issue(outcome.Session!);

    [AllowAnonymous]
    [HttpPost("refresh")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var token = Request.Cookies[RefreshCookie];
        if (string.IsNullOrEmpty(token)) return Unauthorized(new { title = "The session has expired.", status = 401, code = "auth.expired" });
        return Ok(Issue(await auth.RefreshAsync(token, ct)));
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(Request.Cookies[RefreshCookie], ct);
        Response.Cookies.Delete(RefreshCookie, new CookieOptions { Path = "/api/v1/auth" });
        return NoContent();
    }

    internal object Issue(LoginResult result)
    {
        Response.Cookies.Append(RefreshCookie, result.RefreshToken, new CookieOptions
        {
            HttpOnly = true, Secure = !environment.IsDevelopment() || Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/v1/auth", Expires = result.RefreshExpiresAt
        });
        return new { result.AccessToken, result.ExpiresAt, result.User, result.RecoveryCodes };
    }
}

[Route("api/v1/platform/auth")]
public sealed class PlatformAuthController(AuthService auth, Microsoft.AspNetCore.Hosting.IWebHostEnvironment environment) : ApiControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<object> Login([FromBody] LoginRequest body, CancellationToken ct)
    {
        var outcome = await auth.LoginPlatformUserAsync(body, ct);
        return outcome.Mfa is { } m
            ? new { mfaRequired = true, m.ChallengeToken, m.SetupRequired, m.Methods, m.Method, m.EmailHint, m.PhoneHint, m.ExpiresAt }
            : Issue(outcome.Session!);
    }

    [AllowAnonymous]
    [HttpPost("mfa/verify")]
    [EnableRateLimiting("login")]
    public async Task<object> MfaVerify([FromBody] MfaVerifyRequest body, CancellationToken ct) => Issue(await auth.MfaVerifyAsync("platform", body, ct));

    [AllowAnonymous]
    [HttpPost("mfa/send")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> MfaSend([FromBody] MfaChallengeRequest body, CancellationToken ct)
    {
        await auth.MfaSendAsync("platform", body, ct);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("mfa/setup")]
    [EnableRateLimiting("login")]
    public Task<MfaSetupResult> MfaSetup([FromBody] MfaChallengeRequest body, CancellationToken ct) => auth.MfaSetupAsync("platform", body, ct);

    private object Issue(LoginResult result)
    {
        Response.Cookies.Append("gcmp_rt", result.RefreshToken, new CookieOptions
        {
            HttpOnly = true, Secure = !environment.IsDevelopment() || Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/v1/auth", Expires = result.RefreshExpiresAt
        });
        return new { result.AccessToken, result.ExpiresAt, result.User, result.RecoveryCodes };
    }
}

[Route("api/v1/me")]
public sealed class MeController(AuthService auth) : ApiControllerBase
{
    [HttpGet]
    public Task<CurrentUserDto> Get(CancellationToken ct) => auth.GetCurrentUserAsync(ct);

    [HttpPut("preferences")]
    public Task<CurrentUserDto> Preferences([FromBody] PreferencesRequest body, CancellationToken ct) => auth.UpdatePreferencesAsync(body, ct);

    // Two-step verification is optional by default; each user manages it here (administrators can require it per user).
    [HttpGet("mfa")]
    public Task<MfaStatus> Mfa(CancellationToken ct) => auth.GetMfaAsync(ct);

    [HttpPost("mfa/setup")]
    [EnableRateLimiting("login")]
    public Task<MfaSetupResult> MfaSetup([FromBody] MfaSetupRequest body, CancellationToken ct) => auth.BeginMfaSetupAsync(body, ct);

    [HttpPost("mfa/confirm")]
    [EnableRateLimiting("login")]
    public Task<MfaEnabledResult> MfaConfirm([FromBody] MfaCodeRequest body, CancellationToken ct) => auth.ConfirmMfaAsync(body, ct);

    [HttpPost("mfa/send")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> MfaSend(CancellationToken ct)
    {
        await auth.SendMfaCodeAsync(ct);
        return NoContent();
    }

    [HttpPost("mfa/disable")]
    [EnableRateLimiting("login")]
    public Task<MfaStatus> MfaDisable([FromBody] MfaCodeRequest body, CancellationToken ct) => auth.DisableMfaAsync(body, ct);

    [HttpPost("mfa/recovery-codes")]
    [EnableRateLimiting("login")]
    public Task<MfaEnabledResult> MfaRecoveryCodes([FromBody] MfaCodeRequest body, CancellationToken ct) => auth.RegenerateRecoveryCodesAsync(body, ct);
}
