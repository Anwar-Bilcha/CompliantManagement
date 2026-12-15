using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Platform;
using Gcmp.Configuration;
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

    [HttpPost("{id:guid}/reset-mfa")]
    public Task<AdminUser> ResetMfa(Guid id, CancellationToken ct) => users.ResetMfaAsync(id, ct);

    [HttpPost("{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetPasswordRequest body, CancellationToken ct)
    {
        await users.ResetPasswordAsync(id, body, ct);
        return NoContent();
    }
}

[Route("api/v1/admin/roles")]
public sealed class AdminRolesController(RoleAdminService roles) : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<RoleSummary>> List([FromQuery] RoleListQuery query, CancellationToken ct) => roles.ListAsync(query, ct);

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] RoleListQuery query, [FromQuery] string format = "xlsx", [FromQuery] string scope = "all", CancellationToken ct = default)
    {
        var file = await roles.ExportAsync(query, format, scope, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>The seeded permissions a role can grant, grouped by module and named in the request language.</summary>
    [HttpGet("permissions")]
    public Task<IReadOnlyList<PermissionGroup>> Permissions(CancellationToken ct) => roles.PermissionGroupsAsync(ct);

    [HttpGet("{id:guid}")]
    public Task<RoleDetail> Get(Guid id, CancellationToken ct) => roles.GetAsync(id, ct);

    [HttpPost]
    public Task<RoleDetail> Create([FromBody] SaveRoleRequest body, CancellationToken ct) => roles.CreateAsync(body, ct);

    [HttpPut("{id:guid}")]
    public Task<RoleDetail> Update(Guid id, [FromBody] SaveRoleRequest body, CancellationToken ct) => roles.UpdateAsync(id, body, ct);

    [HttpPost("{id:guid}/activate")]
    public Task<RoleDetail> Activate(Guid id, [FromBody] RoleStateRequest? body, CancellationToken ct) => roles.SetActiveAsync(id, true, body?.ConcurrencyStamp, ct);

    [HttpPost("{id:guid}/deactivate")]
    public Task<RoleDetail> Deactivate(Guid id, [FromBody] RoleStateRequest? body, CancellationToken ct) => roles.SetActiveAsync(id, false, body?.ConcurrencyStamp, ct);
}

public sealed record RoleStateRequest(string? ConcurrencyStamp);

[Route("api/v1/admin/configuration")]
public sealed class AdminConfigurationController(ConfigurationAdminService configuration, PlatformConfiguration platform, IRequestLanguage language) : ApiControllerBase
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

    /// <summary>Tenant permissions of the platform catalog with names in the request language (for the configuration editor).</summary>
    [HttpGet("permission-catalog")]
    public IEnumerable<object> PermissionCatalog()
    {
        string[] chain = [.. new[] { language.Requested, "en" }.OfType<string>()];
        return platform.Permissions.Permissions.Where(p => p.Scope != "platform").Select(p => new
        {
            p.Code, p.Module,
            Label = LocalizedTextResolver.Resolve(p.Name, chain) is { Length: > 0 } n ? n : p.Code,
            ModuleLabel = platform.Features.Modules.FirstOrDefault(m => m.Code == p.Module) is { } m ? LocalizedTextResolver.Resolve(m.Name, chain) : p.Module,
            Description = LocalizedTextResolver.ResolveOrNull(p.Description, chain)
        });
    }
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
    [HttpGet("verify")]
    public Task<AuditChain.Verification> Verify(CancellationToken ct) => audit.VerifyAsync(ct);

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

    [HttpGet("audit/verify")]
    public Task<AuditChain.Verification> VerifyAudit(CancellationToken ct) => tenants.VerifyAuditAsync(ct);
}

/// <summary>Email server and SMS gateway settings (platform administrators only).</summary>
[Route("api/v1/platform/integrations")]
public sealed class PlatformIntegrationsController(IntegrationAdminService integrations) : ApiControllerBase
{
    [HttpGet]
    public Task<IntegrationOverview> Overview(CancellationToken ct) => integrations.OverviewAsync(ct);

    [HttpGet("{channel}")]
    public Task<IntegrationSettingDto> Get(string channel, [FromQuery] string scope = IntegrationAdminService.PlatformScope, CancellationToken ct = default) =>
        integrations.GetAsync(channel, scope, ct);

    [HttpPut("{channel}")]
    public Task<IntegrationSettingDto> Save(string channel, [FromBody] SaveIntegrationRequest body, [FromQuery] string scope = IntegrationAdminService.PlatformScope,
        CancellationToken ct = default) => integrations.SaveAsync(channel, scope, body, ct);

    [HttpDelete("{channel}")]
    public async Task<IActionResult> Delete(string channel, [FromQuery] string scope = IntegrationAdminService.PlatformScope, CancellationToken ct = default)
    {
        await integrations.DeleteAsync(channel, scope, ct);
        return NoContent();
    }

    [HttpPost("{channel}/test")]
    public Task<IntegrationTestResult> Test(string channel, [FromBody] TestIntegrationRequest body, [FromQuery] string scope = IntegrationAdminService.PlatformScope,
        CancellationToken ct = default) => integrations.TestAsync(channel, scope, body, ct);
}


/// <summary>Email and SMS delivery log with retry (tenant administrators).</summary>
[Route("api/v1/admin/notification-deliveries")]
public sealed class AdminDeliveryLogController(Gcmp.Application.Notifications.DeliveryLogService log) : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<Gcmp.Application.Notifications.DeliveryItem>> List([FromQuery] Gcmp.Application.Notifications.DeliveryListQuery query, CancellationToken ct) =>
        log.ListAsync(query, ct);

    [HttpGet("summary")]
    public Task<Gcmp.Application.Notifications.DeliverySummary> Summary(CancellationToken ct) => log.SummaryAsync(ct);

    [HttpPost("{id:guid}/retry")]
    public Task<Gcmp.Application.Notifications.RetryResult> Retry(Guid id, CancellationToken ct) => log.RetryAsync(id, ct);

    [HttpPost("retry-failed")]
    public Task<Gcmp.Application.Notifications.RetryResult> RetryFailed(CancellationToken ct) => log.RetryFailedAsync(ct);
}

/// <summary>Records retention: policy, disposal proposals and decisions.</summary>
[Route("api/v1/admin/retention")]
public sealed class AdminRetentionController(Gcmp.Application.Records.RecordsService records) : ApiControllerBase
{
    [HttpGet]
    public Task<Gcmp.Application.Records.DisposalSummary> Summary(CancellationToken ct) => records.SummaryAsync(ct);

    [HttpGet("disposals")]
    public Task<PagedResult<Gcmp.Application.Records.DisposalItem>> Disposals([FromQuery] Gcmp.Application.Records.DisposalListQuery query, CancellationToken ct) =>
        records.ListAsync(query, ct);

    [HttpPost("disposals/{id:guid}/approve")]
    public Task<Gcmp.Application.Records.DisposalItem> Approve(Guid id, [FromBody] Gcmp.Application.Records.DisposalDecisionRequest body, CancellationToken ct) =>
        records.ApproveAsync(id, body, ct);

    [HttpPost("disposals/{id:guid}/reject")]
    public Task<Gcmp.Application.Records.DisposalItem> Reject(Guid id, [FromBody] Gcmp.Application.Records.DisposalDecisionRequest body, CancellationToken ct) =>
        records.RejectAsync(id, body, ct);
}
