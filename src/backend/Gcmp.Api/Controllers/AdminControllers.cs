using Gcmp.Application.Administration;
using Gcmp.Application.Platform;
using Gcmp.Configuration.Model;
using Gcmp.Configuration.Validation;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace Gcmp.Api.Controllers;

[Route("api/v1/admin/users")]
public sealed class AdminUsersController(UserAdminService users) : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<AdminUser>> List([FromQuery] UserListQuery query, CancellationToken ct) => users.ListAsync(query, ct);

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] UserListQuery query, [FromQuery] string format = "xlsx", [FromQuery] string scope = "all", CancellationToken ct = default)
    {
        var file = await users.ExportAsync(query, format, scope, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpPost]
    public Task<AdminUser> Create([FromBody] CreateUserRequest body, CancellationToken ct) => users.CreateAsync(body, ct);

    [HttpPut("{id:guid}")]
    public Task<AdminUser> Update(Guid id, [FromBody] UpdateUserRequest body, CancellationToken ct) => users.UpdateAsync(id, body, ct);

    [HttpPost("{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetPasswordRequest body, CancellationToken ct)
    {
        await users.ResetPasswordAsync(id, body, ct);
        return NoContent();
    }
}

[Route("api/v1/admin/configuration")]
public sealed class AdminConfigurationController(ConfigurationAdminService configuration, PlatformConfiguration platform) : ApiControllerBase
{
    [HttpGet("versions")]
    public Task<PagedResult<ConfigVersionSummary>> List([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        configuration.ListAsync(status, page, pageSize, ct);

    [HttpGet("versions/{id:guid}")]
    public Task<ConfigVersionDetail> Get(Guid id, CancellationToken ct) => configuration.GetAsync(id, ct);

    [HttpGet("versions/{id:guid}/sections/{section}")]
    public Task<ConfigSection> Section(Guid id, string section, CancellationToken ct) => configuration.GetSectionAsync(id, section, ct);

    [HttpPut("versions/{id:guid}/sections/{section}")]
    public Task<ConfigVersionDetail> UpdateSection(Guid id, string section, [FromBody] UpdateSectionRequest body, CancellationToken ct) =>
        configuration.UpdateSectionAsync(id, section, body, ct);

    [HttpPost("drafts")]
    public Task<ConfigVersionDetail> CreateDraft([FromBody] CreateDraftRequest body, CancellationToken ct) => configuration.CreateDraftAsync(body, ct);

    [HttpPost("versions/{id:guid}/validate")]
    public Task<ValidationReport> Validate(Guid id, CancellationToken ct) => configuration.ValidateAsync(id, ct);

    [HttpGet("versions/{id:guid}/diff")]
    public Task<List<ConfigDiffEntry>> Diff(Guid id, [FromQuery] string? against, CancellationToken ct) => configuration.DiffAsync(id, against, ct);

    [HttpPost("versions/{id:guid}/submit")]
    public Task<ConfigVersionDetail> Submit(Guid id, CancellationToken ct) => configuration.SubmitAsync(id, ct);

    [HttpPost("versions/{id:guid}/approve")]
    public Task<ConfigVersionDetail> Approve(Guid id, CancellationToken ct) => configuration.ApproveAsync(id, ct);

    [HttpPost("versions/{id:guid}/activate")]
    public Task<ConfigVersionDetail> Activate(Guid id, CancellationToken ct) => configuration.ActivateAsync(id, ct);

    [HttpDelete("versions/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await configuration.DeleteDraftAsync(id, ct);
        return NoContent();
    }

    [HttpGet("permission-catalog")]
    public IEnumerable<object> PermissionCatalog() =>
        platform.Permissions.Permissions.Where(p => p.Scope != "platform").Select(p => new { p.Code, p.Module, p.Description });
}

[Route("api/v1/admin")]
public sealed class AdminNotificationTemplatesController(NotificationTemplateAdminService templates) : ApiControllerBase
{
    [HttpGet("notification-catalog")]
    public Task<NotificationCatalogDto> Catalog(CancellationToken ct) => templates.CatalogAsync(ct);

    [HttpGet("notification-templates")]
    public Task<PagedResult<TemplateSummary>> List([FromQuery] TemplateListQuery query, CancellationToken ct) => templates.ListAsync(query, ct);

    [HttpGet("notification-templates/{id:guid}")]
    public Task<TemplateDetail> Get(Guid id, CancellationToken ct) => templates.GetAsync(id, ct);

    [HttpPost("notification-templates")]
    public Task<TemplateDetail> Create([FromBody] CreateTemplateRequest body, CancellationToken ct) => templates.CreateAsync(body, ct);

    [HttpPut("notification-templates/{id:guid}")]
    public Task<TemplateDetail> Update(Guid id, [FromBody] UpdateTemplateRequest body, CancellationToken ct) => templates.UpdateAsync(id, body, ct);

    [HttpPost("notification-templates/{id:guid}/activate")]
    public Task<TemplateDetail> Activate(Guid id, CancellationToken ct) => templates.SetActiveAsync(id, true, ct);

    [HttpPost("notification-templates/{id:guid}/deactivate")]
    public Task<TemplateDetail> Deactivate(Guid id, CancellationToken ct) => templates.SetActiveAsync(id, false, ct);

    [HttpPost("notification-templates/{id:guid}/duplicate")]
    public Task<TemplateDetail> Duplicate(Guid id, CancellationToken ct) => templates.DuplicateAsync(id, ct);

    [HttpPost("notification-templates/{id:guid}/restore/{version:int}")]
    public Task<TemplateDetail> Restore(Guid id, int version, CancellationToken ct) => templates.RestoreAsync(id, version, ct);

    [HttpPost("notification-templates/preview")]
    public Task<TemplatePreview> Preview([FromBody] PreviewRequest body, CancellationToken ct) => templates.PreviewAsync(body, ct);

    [HttpPost("notification-templates/{id:guid}/test")]
    public Task<TestSendResult> Test(Guid id, CancellationToken ct) => templates.TestAsync(id, ct);
}

[Route("api/v1/admin/audit")]
public sealed class AdminAuditController(AuditQueryService audit) : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<AuditEntry>> List([FromQuery] AuditListQuery query, CancellationToken ct) => audit.ListAsync(query, ct);

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] AuditListQuery query, [FromQuery] string format = "xlsx", [FromQuery] string scope = "all", CancellationToken ct = default)
    {
        var file = await audit.ExportAsync(query, format, scope, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }
}

[Route("api/v1/platform")]
public sealed class PlatformController(PlatformTenantService tenants) : ApiControllerBase
{
    [HttpGet("tenants")]
    public Task<PagedResult<TenantSummary>> List([FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        tenants.ListAsync(search, page, pageSize, ct);

    [HttpGet("templates")]
    public List<TemplateInfo> Templates() => tenants.Templates();

    [HttpPost("tenants")]
    public Task<TenantSummary> Create([FromBody] CreateTenantRequest body, CancellationToken ct) => tenants.CreateAsync(body, ct);

    [HttpPost("tenants/{id}/activate")]
    public Task<TenantSummary> Activate(string id, CancellationToken ct) => tenants.SetStatusAsync(id, TenantStatus.Active, ct);

    [HttpPost("tenants/{id}/suspend")]
    public Task<TenantSummary> Suspend(string id, CancellationToken ct) => tenants.SetStatusAsync(id, TenantStatus.Suspended, ct);

    [HttpPost("tenants/{id}/configuration/validate")]
    public Task<ValidationReport> Validate(string id, CancellationToken ct) => tenants.ValidateActiveAsync(id, ct);
}
