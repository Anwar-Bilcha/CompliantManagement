using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Common;
using Gcmp.Application.Complaints;
using Gcmp.Application.ConfigurationEngine;
using Gcmp.Application.Localization;
using Gcmp.Configuration;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Identity;

public sealed record CitizenCodeRequest(string? Channel, string? Destination);
public sealed record CitizenCodeSent(string SentTo, DateTimeOffset ExpiresAt);
public sealed record CitizenVerifyRequest(string? Channel, string? Destination, string? Code, string? FullName);
public sealed record CitizenProfile(Guid Id, string FullName, string? Email, string? Phone, string? PreferredLanguage, DateTimeOffset? ContactVerifiedAt);
public sealed record CitizenProfileRequest(string? FullName, string? PreferredLanguage);
public sealed record CitizenComplaintItem(Guid Id, string ReferenceNumber, string Category, StatusRef Status, DateTimeOffset SubmittedAt,
    DateTimeOffset LastUpdatedAt, bool AwaitingResponse);
public sealed record CitizenRespondRequest(string? Message);

/// <summary>
/// Optional citizen accounts (feature switch <c>citizenRegistration</c>): a person signs in on the public portal with a
/// one-time code sent to their email address or phone, which also verifies that contact. They then see every complaint
/// linked to them (submitted while signed in, or recorded with the same verified contact) and can answer information
/// requests without the tracking code. Citizen sessions have no access to staff functions.
/// </summary>
public sealed class CitizenService(
    ITenantContext tenant, ITenantDbContext db, ITenantConfigurationProvider configs, LabelsFactory labelsFactory, ICurrentUser currentUser,
    OneTimeCodeSender sender, AuthService auth, PublicTrackingService tracking, AuditService audit, IClock clock)
{
    private const string Purpose = "citizen-sign-in";
    private const int CodeMinutes = 10;

    private async Task<(TenantConfiguration Config, Labels L)> EnabledAsync(CancellationToken ct)
    {
        var config = await configs.GetActiveAsync(tenant.TenantId!, ct);
        var labels = labelsFactory.For(config);
        if (!config.Feature("citizenRegistration") || !config.IsModuleEnabled("public-portal"))
            throw new BusinessRuleException("citizen.disabled", labels.Message("citizen.disabled"));
        return (config, labels);
    }

    private static (string Channel, string Destination)? Normalize(string? channel, string? destination)
    {
        var value = (destination ?? "").Trim();
        return channel switch
        {
            "email" when FieldValidator.IsEmail(value) => ("email", value.ToLowerInvariant()),
            "sms" when FieldValidator.IsPhone(value) => ("sms", new string(value.Where(c => char.IsDigit(c) || c == '+').ToArray())),
            _ => null
        };
    }

    public async Task<CitizenCodeSent> SendCodeAsync(CitizenCodeRequest request, CancellationToken ct)
    {
        var (config, l) = await EnabledAsync(ct);
        var target = Normalize(request.Channel, request.Destination)
                     ?? throw new ValidationFailedException([new FieldError("destination", "invalid", l.Message("citizen.contactRequired"))]);
        var now = clock.UtcNow;
        var recent = await db.OtpChallenges.AsNoTracking()
            .Where(o => o.Destination == target.Destination && o.Purpose == Purpose && o.CreatedAt > now.AddHours(-1)).Select(o => o.CreatedAt).ToListAsync(ct);
        if (recent.Count >= 5 || recent.Any(t => t > now.AddSeconds(-45)))
            throw new BusinessRuleException("mfa.sendTooSoon", l.Message("mfa.sendTooSoon"));
        var code = OneTimeCode.New();
        var challenge = new OtpChallenge { Purpose = Purpose, Channel = target.Channel, Destination = target.Destination, CreatedAt = now, ExpiresAt = now.AddMinutes(CodeMinutes) };
        challenge.CodeHash = OneTimeCode.Hash(challenge.Id.ToString(), code);
        db.OtpChallenges.Add(challenge);
        await db.SaveChangesAsync(ct);
        var institution = l.T(config.Tenant.Name);
        var args = new Dictionary<string, object?> { ["code"] = code, ["minutes"] = CodeMinutes, ["institution"] = institution };
        if (target.Channel == "email")
            await sender.SendAsync("email", target.Destination, l.Message("otp.codeEmailSubject", args), l.Message("otp.codeEmailBody", args), institution, l.Language, tenant.TenantId, config, ct);
        else
            await sender.SendAsync("sms", target.Destination, "", l.Message("otp.codeSms", args), institution, l.Language, tenant.TenantId, config, ct);
        return new CitizenCodeSent(OneTimeCode.Mask(target.Destination), challenge.ExpiresAt);
    }

    /// <summary>Checks the code, creates the citizen account on first use, and starts a citizen session.</summary>
    public async Task<LoginResult> VerifyAsync(CitizenVerifyRequest request, CancellationToken ct)
    {
        var (config, l) = await EnabledAsync(ct);
        var target = Normalize(request.Channel, request.Destination)
                     ?? throw new ValidationFailedException([new FieldError("destination", "invalid", l.Message("citizen.contactRequired"))]);
        var now = clock.UtcNow;
        var challenge = await db.OtpChallenges
            .Where(o => o.Destination == target.Destination && o.Purpose == Purpose && o.ConsumedAt == null && o.ExpiresAt > now)
            .OrderByDescending(o => o.CreatedAt).FirstOrDefaultAsync(ct);
        if (challenge is null || challenge.Attempts >= 5) throw new UnauthorizedException(l.Message("mfa.invalidCode"), "auth.otpInvalid");
        if (!OneTimeCode.Matches(challenge.CodeHash, challenge.Id.ToString(), request.Code ?? ""))
        {
            challenge.Attempts++;
            await db.SaveChangesAsync(ct);
            throw new UnauthorizedException(l.Message("mfa.invalidCode"), "auth.otpInvalid");
        }
        challenge.ConsumedAt = now;

        var userName = $"citizen:{target.Channel}:{target.Destination}";
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserName == userName, ct);
        var name = FieldValidator.Sanitize(request.FullName ?? "", multiline: false);
        if (user is null)
        {
            user = new User
            {
                UserName = userName, FullName = name.Length is >= 2 and <= 200 ? name : "", IsCitizen = true, PasswordHash = "",
                Email = target.Channel == "email" ? target.Destination : null, Phone = target.Channel == "sms" ? target.Destination : null,
                PreferredLanguage = l.Language, CreatedAt = now
            };
            db.Users.Add(user);
            audit.Record("citizen.registered", "User", user.Id.ToString(), new { target.Channel }, user.Id, userName);
        }
        else if (!user.IsCitizen || !user.IsActive) throw new UnauthorizedException(l.Message("mfa.invalidCode"), "auth.otpInvalid");
        else if (name.Length is >= 2 and <= 200) user.FullName = name;
        user.ContactVerifiedAt = now;
        user.LastLoginAt = now;
        audit.Record("citizen.signed-in", "User", user.Id.ToString(), new { target.Channel }, user.Id, userName);
        await db.SaveChangesAsync(ct);
        return await auth.IssueAsync(new TokenSubject(user.Id, user.UserName, user.FullName, tenant.TenantId, false, true), Dto(user), ct);
    }

    private CurrentUserDto Dto(User u) => new(u.Id, u.UserName, u.FullName, u.Email, u.Phone, tenant.TenantId, false, u.PreferredLanguage, null, [], [], null);

    private async Task<User> CitizenAsync(CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.IsCitizen || currentUser.UserId is not { } id) throw new UnauthorizedException();
        return await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsCitizen && u.IsActive, ct) ?? throw new UnauthorizedException();
    }

    public async Task<CitizenProfile> ProfileAsync(CancellationToken ct) => Profile(await CitizenAsync(ct));

    public async Task<CitizenProfile> UpdateProfileAsync(CitizenProfileRequest request, CancellationToken ct)
    {
        var (config, l) = await EnabledAsync(ct);
        var user = await CitizenAsync(ct);
        var name = FieldValidator.Sanitize(request.FullName ?? "", multiline: false);
        var errors = new List<FieldError>();
        if (name.Length < 2) errors.Add(l.Error("fullName", "required"));
        if (name.Length > 200) errors.Add(l.Error("fullName", "maxLength", new Dictionary<string, object?> { ["max"] = 200 }));
        if (request.PreferredLanguage is not null && !config.Tenant.SupportedLanguages.Contains(request.PreferredLanguage)) errors.Add(l.Error("preferredLanguage", "invalidOption"));
        if (errors.Count > 0) throw new ValidationFailedException(errors);
        user.FullName = name;
        user.PreferredLanguage = request.PreferredLanguage ?? user.PreferredLanguage;
        await db.SaveChangesAsync(ct);
        return Profile(user);
    }

    private static CitizenProfile Profile(User u) => new(u.Id, u.FullName, u.Email, u.Phone, u.PreferredLanguage, u.ContactVerifiedAt);

    private IQueryable<Complaint> Mine(User u)
    {
        var email = u.Email;
        var phone = u.Phone;
        return db.Complaints.Include(c => c.Complainant).Where(c => c.DisposedAt == null && c.Complainant != null &&
            (c.Complainant.UserId == u.Id || (email != null && c.Complainant.Email != null && c.Complainant.Email.ToLower() == email)
                                         || (phone != null && c.Complainant.Phone == phone)));
    }

    public async Task<List<CitizenComplaintItem>> ComplaintsAsync(CancellationToken ct)
    {
        var (config, l) = await EnabledAsync(ct);
        var user = await CitizenAsync(ct);
        var rows = await Mine(user).AsNoTracking().OrderByDescending(c => c.SubmittedAt).Take(200).ToListAsync(ct);
        return rows.Select(c => new CitizenComplaintItem(c.Id, c.ReferenceNumber, l.Category(c.CategoryCode).Label, l.Status(c.StatusCode), c.SubmittedAt,
            c.LastUpdatedAt, c.RequestedInformation is not null)).ToList();
    }

    public async Task<PublicTrackingResult> ComplaintAsync(Guid id, CancellationToken ct)
    {
        await EnabledAsync(ct);
        var user = await CitizenAsync(ct);
        var complaint = await Mine(user).AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException();
        return await tracking.ViewAsync(complaint, ct);
    }

    public async Task<PublicTrackingResult> RespondAsync(Guid id, CitizenRespondRequest request, CancellationToken ct)
    {
        await EnabledAsync(ct);
        var user = await CitizenAsync(ct);
        var complaint = await Mine(user).FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException();
        var config = await configs.GetVersionAsync(complaint.ConfigurationVersionId, ct);
        return await tracking.RespondToAsync(complaint, config, request.Message, ct);
    }
}
