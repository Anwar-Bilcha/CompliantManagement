using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Localization;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;

namespace Gcmp.Application.Identity;

/// <summary>Time-based one-time passwords (RFC 6238: HMAC-SHA1, 30-second steps, 6 digits) for authenticator apps.</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    public static long Step(DateTimeOffset at) => at.ToUnixTimeSeconds() / 30;

    public static string Code(string base32Secret, long step)
    {
        var counter = BitConverter.GetBytes(step);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        var hash = HMACSHA1.HashData(FromBase32(base32Secret), counter);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    /// <summary>Accepts the current step and one step either side; a step is never accepted twice (replay protection).</summary>
    public static long? Verify(string base32Secret, string code, DateTimeOffset now, long? lastUsedStep)
    {
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return null;
        var current = Step(now);
        for (var step = current - 1; step <= current + 1; step++)
            if (step > (lastUsedStep ?? long.MinValue) &&
                CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(base32Secret, step)), Encoding.ASCII.GetBytes(code)))
                return step;
        return null;
    }

    public static string Uri(string issuer, string account, string secret) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}?secret={secret}&issuer={System.Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits=6&period=30";

    private static string Base32(byte[] data)
    {
        var sb = new StringBuilder();
        for (var bit = 0; bit < data.Length * 8; bit += 5)
        {
            var value = 0;
            for (var i = 0; i < 5; i++)
            {
                var b = bit + i;
                value = (value << 1) | (b < data.Length * 8 ? (data[b / 8] >> (7 - b % 8)) & 1 : 0);
            }
            sb.Append(Alphabet[value]);
        }
        return sb.ToString();
    }

    private static byte[] FromBase32(string text)
    {
        var clean = text.Trim().TrimEnd('=').ToUpperInvariant();
        var bytes = new byte[clean.Length * 5 / 8];
        var buffer = 0;
        var bits = 0;
        var index = 0;
        foreach (var c in clean)
        {
            buffer = (buffer << 5) | Alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                bytes[index++] = (byte)(buffer >> (bits - 8));
                bits -= 8;
            }
        }
        return bytes;
    }
}

/// <summary>Six-digit codes sent by email or SMS, stored only as salted hashes.</summary>
public static class OneTimeCode
{
    public static string New() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    public static string Hash(string salt, string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}|{code.Trim()}")));

    public static bool Matches(string? storedHash, string salt, string code) =>
        storedHash is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(storedHash), Encoding.ASCII.GetBytes(Hash(salt, code)));

    public static string Mask(string? address) => address switch
    {
        null or "" => "",
        _ when address.Contains('@') => address[..1] + "•••" + address[address.IndexOf('@')..],
        { Length: > 4 } => new string('•', address.Length - 4) + address[^4..],
        _ => "••••"
    };
}

public sealed record MfaChallenge(string ChallengeToken, bool SetupRequired, IReadOnlyList<string> Methods, string? Method,
    string? EmailHint, string? PhoneHint, DateTimeOffset ExpiresAt);
public sealed record LoginOutcome(LoginResult? Session, MfaChallenge? Mfa);
public sealed record MfaChallengeRequest(string? ChallengeToken, string? Method);
public sealed record MfaVerifyRequest(string? ChallengeToken, string? Method, string? Code);
public sealed record MfaSetupRequest(string? Method);
public sealed record MfaCodeRequest(string? Method, string? Code);
public sealed record MfaSetupResult(string Method, string? Secret, string? OtpAuthUri, string? QrCodeDataUrl, string? SentTo);
public sealed record MfaStatus(bool Enabled, string? Method, bool Required, DateTimeOffset? EnrolledAt, int RecoveryCodesRemaining,
    IReadOnlyList<string> AvailableMethods, string? EmailHint, string? PhoneHint);
public sealed record MfaEnabledResult(MfaStatus Status, IReadOnlyList<string> RecoveryCodes);

/// <summary>Sends one-time codes by email or SMS through the delivery integration that applies to the tenant (or the platform).</summary>
public sealed class OneTimeCodeSender(IntegrationResolver integrations, IMessageTransport transport)
{
    public async Task SendAsync(string channel, string destination, string subject, string body, string institution, string language,
        string? tenantId, TenantConfiguration? config, CancellationToken ct)
    {
        try
        {
            var profile = await integrations.ResolveAsync(channel, tenantId, config, ct);
            if (channel == IntegrationCatalog.Email)
            {
                var html = EmailLayout.Render(subject, body, new EmailBranding(institution, config?.Branding.Colors.Primary ?? "#1F4E79", null, null), language);
                await transport.SendEmailAsync(profile, new OutgoingEmail(destination, subject, body, html, institution), ct);
            }
            else await transport.SendSmsAsync(profile, new OutgoingSms(destination, body, config?.Integrations.Sms.SenderId), ct);
        }
        catch (DeliveryException)
        {
            throw new BusinessRuleException("mfa.sendFailed", ServerMessages.Get("mfa.sendFailed", [language, "en"]));
        }
    }
}

/// <summary>
/// Two-step verification for one account (tenant user or platform administrator). It is optional by default: each user
/// can switch it on for themselves, and an administrator can require it for an individual user.
/// Methods: authenticator app (TOTP), a code by email, or a code by SMS; recovery codes are issued at enrolment.
/// </summary>
public sealed class MfaService(IDataSealer sealer, IQrCodeRenderer qr, OneTimeCodeSender sender, PlatformConfiguration platform, IClock clock)
{
    private const string SecretPurpose = "Gcmp.Mfa.Secret.v1";
    public const int CodeMinutes = 10;
    private const int MaxFailures = 5;
    public static readonly string[] AllMethods = ["totp", "email", "sms"];

    public static IReadOnlyList<string> AvailableMethods(IMfaAccount a)
    {
        var list = new List<string> { "totp" };
        if (!string.IsNullOrWhiteSpace(a.Email)) list.Add("email");
        if (!string.IsNullOrWhiteSpace(a.Phone)) list.Add("sms");
        return list;
    }

    public static MfaStatus Status(IMfaAccount a) => new(a.MfaEnabled, a.MfaEnabled ? a.MfaMethod : null, a.MfaRequired, a.MfaEnrolledAt,
        RecoveryHashes(a).Count, AvailableMethods(a), OneTimeCode.Mask(a.Email), OneTimeCode.Mask(a.Phone));

    /// <summary>Starts enrolment: an authenticator secret to scan, or a code sent to the user's email or phone.</summary>
    public async Task<MfaSetupResult> BeginSetupAsync(IMfaAccount a, string? method, string issuer, string language, string? tenantId,
        TenantConfiguration? config, CancellationToken ct)
    {
        if (method is null || !AvailableMethods(a).Contains(method))
            throw new BusinessRuleException("mfa.methodUnavailable", ServerMessages.Get("mfa.methodUnavailable", [language, "en"]));
        a.MfaPendingMethod = method;
        if (method == "totp")
        {
            var secret = Totp.NewSecret();
            a.MfaPendingSecret = sealer.Seal(SecretPurpose, secret);
            var uri = Totp.Uri(issuer, a.UserName, secret);
            return new MfaSetupResult(method, secret, uri, "data:image/png;base64," + Convert.ToBase64String(qr.Png(uri, 6)), null);
        }
        a.MfaPendingSecret = null;
        await SendCodeAsync(a, method, issuer, language, tenantId, config, ct);
        return new MfaSetupResult(method, null, null, null, OneTimeCode.Mask(method == "email" ? a.Email : a.Phone));
    }

    /// <summary>Sends a code for the account's email/SMS method (sign-in, or before switching verification off).</summary>
    public async Task SendCodeAsync(IMfaAccount a, string method, string institution, string language, string? tenantId, TenantConfiguration? config, CancellationToken ct)
    {
        var chain = new[] { language, "en" };
        var now = clock.UtcNow;
        if (a.MfaCodeSentAt > now.AddSeconds(-45))
            throw new BusinessRuleException("mfa.sendTooSoon", ServerMessages.Get("mfa.sendTooSoon", chain));
        var destination = method == "email" ? a.Email : method == "sms" ? a.Phone : null;
        if (string.IsNullOrWhiteSpace(destination))
            throw new BusinessRuleException("mfa.methodUnavailable", ServerMessages.Get("mfa.methodUnavailable", chain));
        var code = OneTimeCode.New();
        a.MfaCodeHash = OneTimeCode.Hash(a.Id.ToString(), code);
        a.MfaCodeExpiresAt = now.AddMinutes(CodeMinutes);
        a.MfaCodeSentAt = now;
        var args = new Dictionary<string, object?> { ["code"] = code, ["minutes"] = CodeMinutes, ["institution"] = institution };
        if (method == "email")
            await sender.SendAsync("email", destination, ServerMessages.Get("mfa.codeEmailSubject", chain, args), ServerMessages.Get("mfa.codeEmailBody", chain, args),
                institution, language, tenantId, config, ct);
        else
            await sender.SendAsync("sms", destination, "", ServerMessages.Get("mfa.codeSms", chain, args), institution, language, tenantId, config, ct);
    }

    /// <summary>Checks a code for the active method (or a recovery code); during enrolment, for the pending method.</summary>
    public bool Verify(IMfaAccount a, string? method, string? code, bool enrolling)
    {
        code = (code ?? "").Trim().Replace(" ", "");
        if (code.Length == 0) return false;
        var now = clock.UtcNow;
        var active = enrolling ? a.MfaPendingMethod : a.MfaMethod;
        if (!enrolling && method == "recovery") return ConsumeRecoveryCode(a, code);
        if (active is null || (method is not null && method != active)) return false;
        if (active == "totp")
        {
            var sealedSecret = enrolling ? a.MfaPendingSecret : a.MfaSecret;
            var secret = sealedSecret is null ? null : sealer.Unseal(SecretPurpose, sealedSecret);
            if (secret is null) return false;
            var step = Totp.Verify(secret, code, now, a.MfaLastTotpStep);
            if (step is null) return false;
            a.MfaLastTotpStep = step;
            return true;
        }
        if (a.MfaCodeExpiresAt is null || a.MfaCodeExpiresAt < now || !OneTimeCode.Matches(a.MfaCodeHash, a.Id.ToString(), code)) return false;
        a.MfaCodeHash = null;
        a.MfaCodeExpiresAt = null;
        return true;
    }

    /// <summary>Counts a wrong code; after five in a row the account is locked like after wrong passwords.</summary>
    public bool RegisterFailure(IMfaAccount a)
    {
        a.MfaFailedAttempts++;
        if (a.MfaFailedAttempts < MaxFailures) return false;
        a.MfaFailedAttempts = 0;
        a.LockoutEnd = clock.UtcNow.AddMinutes(platform.Security.Lockout.LockoutMinutes);
        return true;
    }

    public static void RegisterSuccess(IMfaAccount a) => a.MfaFailedAttempts = 0;

    /// <summary>Completes enrolment and returns the recovery codes (shown once).</summary>
    public IReadOnlyList<string> CompleteEnrolment(IMfaAccount a)
    {
        a.MfaEnabled = true;
        a.MfaMethod = a.MfaPendingMethod;
        a.MfaSecret = a.MfaPendingMethod == "totp" ? a.MfaPendingSecret : null;
        a.MfaPendingMethod = null;
        a.MfaPendingSecret = null;
        a.MfaEnrolledAt = clock.UtcNow;
        return NewRecoveryCodes(a);
    }

    public static void Disable(IMfaAccount a)
    {
        a.MfaEnabled = false;
        a.MfaMethod = null;
        a.MfaSecret = null;
        a.MfaPendingMethod = null;
        a.MfaPendingSecret = null;
        a.MfaRecoveryCodes = null;
        a.MfaLastTotpStep = null;
        a.MfaCodeHash = null;
        a.MfaCodeExpiresAt = null;
        a.MfaEnrolledAt = null;
        a.MfaFailedAttempts = 0;
    }

    public IReadOnlyList<string> NewRecoveryCodes(IMfaAccount a)
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
        var codes = Enumerable.Range(0, 10).Select(_ =>
        {
            var chars = Enumerable.Range(0, 8).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray();
            return $"{new string(chars, 0, 4)}-{new string(chars, 4, 4)}";
        }).ToList();
        a.MfaRecoveryCodes = JsonSerializer.Serialize(codes.Select(c => OneTimeCode.Hash(a.Id.ToString(), Normalize(c))).ToList());
        return codes;
    }

    private static string Normalize(string code) => code.Replace("-", "").Trim().ToLowerInvariant();

    private static List<string> RecoveryHashes(IMfaAccount a) =>
        a.MfaRecoveryCodes is null ? [] : JsonSerializer.Deserialize<List<string>>(a.MfaRecoveryCodes) ?? [];

    private static bool ConsumeRecoveryCode(IMfaAccount a, string code)
    {
        var hashes = RecoveryHashes(a);
        var hash = OneTimeCode.Hash(a.Id.ToString(), Normalize(code));
        var match = hashes.FindIndex(h => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(h), Encoding.ASCII.GetBytes(hash)));
        if (match < 0) return false;
        hashes.RemoveAt(match);
        a.MfaRecoveryCodes = JsonSerializer.Serialize(hashes);
        return true;
    }
}
