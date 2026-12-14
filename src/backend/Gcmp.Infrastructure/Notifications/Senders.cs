using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using Gcmp.Application.Abstractions;
using Gcmp.Application.Administration;
using Gcmp.Application.Localization;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Microsoft.Extensions.Logging;

namespace Gcmp.Infrastructure.Notifications;

/// <summary>Chooses the provider configured for the tenant (integrations.json) and delivers the message.</summary>
public sealed class ChannelDispatcher(ISecretStore secrets, IHttpClientFactory http, PlatformConfiguration platform, ILogger<ChannelDispatcher> logger)
{
    public async Task SendAsync(NotificationMessage message, TenantConfiguration config, CancellationToken ct)
    {
        switch (message.Channel)
        {
            case "sms": await SendSmsAsync(message, config, ct); break;
            case "email": await SendEmailAsync(message, config, ct); break;
            default: throw new InvalidOperationException($"Channel '{message.Channel}' is not deliverable.");
        }
    }

    private async Task SendSmsAsync(NotificationMessage m, TenantConfiguration c, CancellationToken ct)
    {
        var provider = c.Integrations.Sms;
        switch (provider.Provider)
        {
            case "http":
                var url = secrets.Get($"{provider.SecretRef}:Url") ?? throw new InvalidOperationException("SMS gateway URL is not configured.");
                var key = secrets.Get($"{provider.SecretRef}:ApiKey");
                using (var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new { to = m.RecipientAddress, from = provider.SenderId, text = m.Body }) })
                {
                    if (key is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
                    var response = await http.CreateClient("sms").SendAsync(request, ct);
                    response.EnsureSuccessStatusCode();
                }
                break;
            default:
                logger.LogInformation("SMS {MessageId} ({Event}) to {Recipient}: delivered to log provider.", m.Id, m.EventCode, Mask(m.RecipientAddress));
                break;
        }
    }

    private async Task SendEmailAsync(NotificationMessage m, TenantConfiguration c, CancellationToken ct)
    {
        var provider = c.Integrations.Email;
        var labels = new Labels(c, m.Language);
        var html = EmailLayout.Render(m.Subject ?? "", m.Body, NotificationTemplateAdminService.Branding(c, labels), m.Language,
            platform.FindLanguage(m.Language)?.Direction ?? "ltr");
        switch (provider.Provider)
        {
            case "smtp":
                var host = secrets.Get($"{provider.SecretRef}:Host") ?? throw new InvalidOperationException("SMTP host is not configured.");
                using (var client = new SmtpClient(host, int.TryParse(secrets.Get($"{provider.SecretRef}:Port"), out var port) ? port : 587))
                {
                    client.EnableSsl = secrets.Get($"{provider.SecretRef}:EnableSsl") != "false";
                    if (secrets.Get($"{provider.SecretRef}:UserName") is { } user)
                        client.Credentials = new NetworkCredential(user, secrets.Get($"{provider.SecretRef}:Password"));
                    using var mail = new MailMessage
                    {
                        From = new MailAddress(provider.FromAddress ?? "no-reply@localhost", provider.FromName),
                        Subject = m.Subject, Body = m.Body, IsBodyHtml = false
                    };
                    mail.To.Add(m.RecipientAddress!);
                    mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, null, "text/html"));
                    await client.SendMailAsync(mail, ct);
                }
                break;
            default:
                logger.LogInformation("Email {MessageId} ({Event}) to {Recipient}: delivered to log provider ({Length} bytes HTML).",
                    m.Id, m.EventCode, Mask(m.RecipientAddress), html.Length);
                break;
        }
    }

    /// <summary>Personal data is never written to logs in clear text.</summary>
    public static string Mask(string? address) => address switch
    {
        null => "",
        { Length: <= 4 } => "****",
        _ when address.Contains('@') => address[0] + "***" + address[address.IndexOf('@')..],
        _ => new string('*', address.Length - 3) + address[^3..]
    };
}
