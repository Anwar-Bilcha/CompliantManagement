using Gcmp.Application.Abstractions;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Domain;
using Gcmp.Infrastructure.Persistence;
using Gcmp.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Gcmp.Api.Infrastructure;

public sealed class TenancyOptions
{
    /// <summary>Tenant used for anonymous requests on hosts without a mapping (development only).</summary>
    public string? DevelopmentDefaultTenant { get; set; }
}

/// <summary>
/// Resolves the tenant of every API request. Authenticated requests always use the tenant claim of the token;
/// a different X-Tenant-Id is rejected, so users cannot switch tenants by editing request parameters.
/// Anonymous requests use the X-Tenant-Id header, the host name mapping from tenant configuration, or the
/// development default. Platform endpoints run without a tenant; platform administrators cannot reach tenant data.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next, IMemoryCache cache, Microsoft.Extensions.Options.IOptions<TenancyOptions> options)
{
    public const string Header = "X-Tenant-Id";

    public async Task InvokeAsync(HttpContext http, ITenantContext tenantContext, PlatformDbContext platform, ITenantConfigurationProvider configs)
    {
        var path = http.Request.Path;
        if (!path.StartsWithSegments("/api") || path.StartsWithSegments("/api/v1/platform") || path.StartsWithSegments("/api/health"))
        {
            await next(http);
            return;
        }

        var optional = path.StartsWithSegments("/api/v1/auth") || path.StartsWithSegments("/api/v1/me");
        var user = http.User;
        var header = http.Request.Headers[Header].ToString().Trim().ToLowerInvariant();
        string? tenantId;

        if (user.Identity?.IsAuthenticated == true)
        {
            if (user.FindFirst(GcmpClaims.PlatformAdmin)?.Value == "true")
            {
                if (optional) { await next(http); return; }
                await Problem(http, 403, "platform.noTenantAccess", "Platform administrators do not have access to tenant records.");
                return;
            }
            tenantId = user.FindFirst(GcmpClaims.Tenant)?.Value;
            // Citizen accounts may use only the public portal and their own citizen endpoints.
            if (user.FindFirst(GcmpClaims.Citizen)?.Value == "true" && !path.StartsWithSegments("/api/v1/citizen") && !path.StartsWithSegments("/api/v1/public"))
            {
                await Problem(http, 403, "citizen.noStaffAccess", "Citizen accounts do not have access to this function.");
                return;
            }
            if (header.Length > 0 && header != tenantId)
            {
                await Problem(http, 403, "tenant.mismatch", "The requested tenant does not match the authenticated account.");
                return;
            }
        }
        else
        {
            tenantId = header.Length > 0 ? header : null;
            if (tenantId is null && HttpMethods.IsGet(http.Request.Method) && path.StartsWithSegments("/api/v1/public"))
                tenantId = http.Request.Query["tenant"].ToString().Trim().ToLowerInvariant() is { Length: > 0 } q ? q : null;
            tenantId ??= await ResolveHostAsync(http.Request.Host.Host, platform, configs, http.RequestAborted);
            tenantId ??= options.Value.DevelopmentDefaultTenant;
        }

        if (string.IsNullOrEmpty(tenantId))
        {
            if (optional) { await next(http); return; }
            await Problem(http, 400, "tenant.required", "The institution could not be determined for this request.");
            return;
        }

        var status = await cache.GetOrCreateAsync($"tenant-status:{tenantId}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
            return await platform.Tenants.AsNoTracking().Where(t => t.Id == tenantId).Select(t => (TenantStatus?)t.Status).FirstOrDefaultAsync();
        });
        if (status is null) { await Problem(http, 404, "tenant.unknown", "Unknown institution."); return; }
        if (status != TenantStatus.Active) { await Problem(http, 403, "tenant.inactive", "This institution is not active."); return; }

        tenantContext.Set(tenantId);
        await next(http);
    }

    private async Task<string?> ResolveHostAsync(string host, PlatformDbContext platform, ITenantConfigurationProvider configs, CancellationToken ct)
    {
        var map = await cache.GetOrCreateAsync("tenant-hosts", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in await platform.Tenants.AsNoTracking().Where(t => t.Status == TenantStatus.Active).Select(t => t.Id).ToListAsync(ct))
                foreach (var h in (await configs.GetActiveAsync(id, ct)).Tenant.Hosts)
                    result[h] = id;
            return result;
        });
        return map!.GetValueOrDefault(host);
    }

    private static Task Problem(HttpContext http, int status, string code, string title)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(new { type = "about:blank", title, status, code, traceId = http.TraceIdentifier },
            options: null, contentType: "application/problem+json");
    }
}
