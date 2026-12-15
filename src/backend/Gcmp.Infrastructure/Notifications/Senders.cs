using Gcmp.Application.Localization;
using Gcmp.Application.Administration;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Microsoft.AspNetCore.DataProtection;

namespace Gcmp.Infrastructure.Notifications;

/// <summary>Delivers a queued notification through the provider that applies to the tenant (see <see cref="IntegrationResolver"/>).</summary>
public sealed class ChannelDispatcher(IntegrationResolver integrations, IMessageTransport transport, PlatformConfiguration platform)
{
    public async Task<DeliveryReceipt> SendAsync(NotificationMessage message, TenantConfiguration config, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message.RecipientAddress)) throw new DeliveryException("The message has no recipient address.", permanent: true);
        var profile = await integrations.ResolveAsync(message.Channel, config.TenantId, config, ct);
        var labels = new Labels(config, message.Language);
        switch (message.Channel)
        {
            case IntegrationCatalog.Email:
                var html = EmailLayout.Render(message.Subject ?? "", message.Body, NotificationTemplateAdminService.Branding(config, labels), message.Language,
                    platform.FindLanguage(message.Language)?.Direction ?? "ltr");
                var fromName = config.Integrations.Email.FromName is { Length: > 0 } name ? name : labels.T(config.Tenant.Name);
                return await transport.SendEmailAsync(profile, new OutgoingEmail(message.RecipientAddress, message.Subject ?? "", message.Body, html, fromName), ct);
            case IntegrationCatalog.Sms:
                return await transport.SendSmsAsync(profile, new OutgoingSms(message.RecipientAddress, message.Body, config.Integrations.Sms.SenderId), ct);
            default:
                throw new DeliveryException($"Channel '{message.Channel}' is not deliverable.", permanent: true);
        }
    }
}

/// <summary>Encrypts integration secrets with ASP.NET Core Data Protection (keys under DataProtection:KeysPath).</summary>
public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("Gcmp.Integrations.Secrets.v1");

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string protectedText)
    {
        try
        {
            return _protector.Unprotect(protectedText);
        }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            throw new DeliveryException(
                "The stored integration secrets cannot be decrypted (the data protection keys changed). Enter the secrets again on the Integrations page.", inner: ex);
        }
    }
}

/// <summary>Personal data is never written to logs in clear text.</summary>
public static class Masking
{
    public static string Mask(string? address) => address switch
    {
        null => "",
        { Length: <= 4 } => "****",
        _ when address.Contains('@') => address[0] + "***" + address[address.IndexOf('@')..],
        _ => new string('*', address.Length - 3) + address[^3..]
    };
}
