using System.Security.Claims;
using Gcmp.Application.Abstractions;
using Gcmp.Infrastructure.Security;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Gcmp.Api.Infrastructure;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;
    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;
    public Guid? UserId => Guid.TryParse(Claim(JwtRegisteredClaimNames.Sub) ?? Claim(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public string? UserName => Claim(JwtRegisteredClaimNames.Name) ?? Claim(ClaimTypes.Name);
    public string? FullName => Claim(GcmpClaims.FullName);
    public string? TenantId => Claim(GcmpClaims.Tenant);
    public bool IsPlatformAdmin => Claim(GcmpClaims.PlatformAdmin) == "true";
    public bool IsCitizen => Claim(GcmpClaims.Citizen) == "true";
    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    private string? Claim(string type) => Principal?.FindFirst(type)?.Value;
}

public sealed class HttpRequestLanguage(IHttpContextAccessor accessor) : IRequestLanguage
{
    public string? Requested
    {
        get
        {
            var header = accessor.HttpContext?.Request.Headers.AcceptLanguage.ToString();
            if (string.IsNullOrWhiteSpace(header)) return null;
            var first = header.Split(',')[0].Split(';')[0].Trim();
            return first.Split('-')[0].ToLowerInvariant() is { Length: >= 2 and <= 3 } code ? code : null;
        }
    }
}
