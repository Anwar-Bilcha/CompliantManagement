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

    [HttpPost("complaints/respond")]
    [EnableRateLimiting("tracking")]
    public Task<PublicTrackingResult> Respond([FromBody] RespondRequest body, CancellationToken ct) => tracking.RespondAsync(body, ct);
}

[Route("api/v1/auth")]
public sealed class AuthController(AuthService auth) : ApiControllerBase
{
    private const string RefreshCookie = "gcmp_rt";

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<object> Login([FromBody] LoginRequest body, CancellationToken ct) => Issue(await auth.LoginTenantUserAsync(body, ct));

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
            HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/v1/auth", Expires = result.RefreshExpiresAt
        });
        return new { result.AccessToken, result.ExpiresAt, result.User };
    }
}

[Route("api/v1/platform/auth")]
public sealed class PlatformAuthController(AuthService auth) : ApiControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<object> Login([FromBody] LoginRequest body, CancellationToken ct)
    {
        var result = await auth.LoginPlatformUserAsync(body, ct);
        Response.Cookies.Append("gcmp_rt", result.RefreshToken, new CookieOptions
        {
            HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/v1/auth", Expires = result.RefreshExpiresAt
        });
        return new { result.AccessToken, result.ExpiresAt, result.User };
    }
}

[Route("api/v1/me")]
public sealed class MeController(AuthService auth) : ApiControllerBase
{
    [HttpGet]
    public Task<CurrentUserDto> Get(CancellationToken ct) => auth.GetCurrentUserAsync(ct);

    [HttpPut("preferences")]
    public Task<CurrentUserDto> Preferences([FromBody] PreferencesRequest body, CancellationToken ct) => auth.UpdatePreferencesAsync(body, ct);
}
