using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Gcmp.Application.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Gcmp.Infrastructure.Security;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "gcmp";
    public string Audience { get; set; } = "gcmp";
    /// <summary>At least 32 bytes. Must come from secure configuration in production.</summary>
    public string SigningKey { get; set; } = "";
}

public static class GcmpClaims
{
    public const string Tenant = "tenant";
    public const string PlatformAdmin = "platform_admin";
    public const string FullName = "full_name";
}

public sealed class PasswordHasherAdapter : Application.Abstractions.IPasswordHasher
{
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object Subject = new();
    public string Hash(string password) => Hasher.HashPassword(Subject, password);
    public bool Verify(string hash, string password) =>
        !string.IsNullOrEmpty(hash) && Hasher.VerifyHashedPassword(Subject, hash, password) != PasswordVerificationResult.Failed;
}

public sealed class TokenService(IOptions<JwtOptions> options) : ITokenService
{
    private readonly JwtOptions _options = options.Value;
    private byte[] Key => Encoding.UTF8.GetBytes(_options.SigningKey);

    public (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(TokenSubject subject, int minutes)
    {
        var expires = DateTimeOffset.UtcNow.AddMinutes(minutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, subject.UserId.ToString()),
            new(JwtRegisteredClaimNames.Name, subject.UserName),
            new(GcmpClaims.FullName, subject.FullName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        if (subject.TenantId is not null) claims.Add(new Claim(GcmpClaims.Tenant, subject.TenantId));
        if (subject.IsPlatformAdmin) claims.Add(new Claim(GcmpClaims.PlatformAdmin, "true"));
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Key), SecurityAlgorithms.HmacSha256)
        });
        return (token, expires);
    }

    public string CreateOpaqueToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(48));

    public string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public string CreateUploadToken(string tenantId, Guid complaintId, DateTimeOffset expiresAt)
    {
        var payload = $"{complaintId:N}.{expiresAt.ToUnixTimeSeconds()}";
        return $"{payload}.{Sign(tenantId, payload)}";
    }

    public Guid? ValidateUploadToken(string tenantId, string token, DateTimeOffset now)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || !Guid.TryParseExact(parts[0], "N", out var id) || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var exp)) return null;
        var expected = Sign(tenantId, $"{parts[0]}.{parts[1]}");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[2]))) return null;
        return DateTimeOffset.FromUnixTimeSeconds(exp) < now ? null : id;
    }

    private string Sign(string tenantId, string payload) =>
        Base64UrlEncoder.Encode(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes($"upload|{tenantId}|{payload}")));
}

/// <summary>Resolves secret references from secure configuration (environment, user secrets, vault-backed providers).</summary>
public sealed class ConfigurationSecretStore(IConfiguration configuration) : ISecretStore
{
    public string? Get(string? secretRef) => string.IsNullOrWhiteSpace(secretRef) ? null : configuration[$"Secrets:{secretRef}"];
}
