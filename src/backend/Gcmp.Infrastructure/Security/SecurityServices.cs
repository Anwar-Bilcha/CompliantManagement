using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Gcmp.Application.Abstractions;
using Microsoft.AspNetCore.DataProtection;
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
    /// <summary>Citizen accounts (public portal) — no staff access.</summary>
    public const string Citizen = "citizen";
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
        if (subject.IsCitizen) claims.Add(new Claim(GcmpClaims.Citizen, "true"));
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

    public string CreatePurposeToken(string purpose, string subject, DateTimeOffset expiresAt)
    {
        var payload = $"{Base64UrlEncoder.Encode(subject)}.{expiresAt.ToUnixTimeSeconds()}";
        return $"{payload}.{SignPurpose(purpose, payload)}";
    }

    public string? ReadPurposeToken(string purpose, string token, DateTimeOffset now)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var exp)) return null;
        var expected = SignPurpose(purpose, $"{parts[0]}.{parts[1]}");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[2]))) return null;
        if (DateTimeOffset.FromUnixTimeSeconds(exp) < now) return null;
        try { return Base64UrlEncoder.Decode(parts[0]); }
        catch (FormatException) { return null; }
    }

    private string SignPurpose(string purpose, string payload) =>
        Base64UrlEncoder.Encode(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes($"purpose|{purpose}|{payload}")));
}

/// <summary>Seals small secrets (authenticator keys) with ASP.NET Core Data Protection.</summary>
public sealed class DataProtectionSealer(Microsoft.AspNetCore.DataProtection.IDataProtectionProvider provider) : IDataSealer
{
    public string Seal(string purpose, string plaintext) => provider.CreateProtector(purpose).Protect(plaintext);

    public string? Unseal(string purpose, string sealedText)
    {
        try { return provider.CreateProtector(purpose).Unprotect(sealedText); }
        catch (CryptographicException) { return null; }
    }
}

/// <summary>QR codes as PNG images (QRCoder, no System.Drawing dependency).</summary>
public sealed class QrCodeRenderer : IQrCodeRenderer
{
    public byte[] Png(string text, int pixelsPerModule = 8)
    {
        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        return new QRCoder.PngByteQRCode(data).GetGraphic(pixelsPerModule);
    }
}

/// <summary>Resolves secret references from secure configuration (environment, user secrets, vault-backed providers).</summary>
public sealed class ConfigurationSecretStore(IConfiguration configuration) : ISecretStore
{
    public string? Get(string? secretRef) => string.IsNullOrWhiteSpace(secretRef) ? null : configuration[$"Secrets:{secretRef}"];
}
