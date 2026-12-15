using System.Net.Sockets;
using Gcmp.Application.Notifications;
using Gcmp.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;
using MimeKit.Utils;

namespace Gcmp.Infrastructure.Notifications;

/// <summary>Routes email to SMTP (or the log) and SMS to the configured gateway. Every failure surfaces as a <see cref="DeliveryException"/>.</summary>
public sealed class MessageTransport(SmtpEmailSender smtp, IEnumerable<ISmsGateway> gateways, ILogger<MessageTransport> logger) : IMessageTransport
{
    public async Task<DeliveryReceipt> SendEmailAsync(IntegrationProfile profile, OutgoingEmail email, CancellationToken ct)
    {
        if (!profile.Delivers)
        {
            logger.LogInformation("Email to {Recipient} written to the log provider: {Subject} ({Length} characters of HTML).",
                Masking.Mask(email.To), email.Subject, email.HtmlBody?.Length ?? 0);
            return new DeliveryReceipt(IntegrationCatalog.Log, null, email.To);
        }
        return await Guard(() => smtp.SendAsync(profile, email, ct), ct);
    }

    public async Task<DeliveryReceipt> SendSmsAsync(IntegrationProfile profile, OutgoingSms sms, CancellationToken ct)
    {
        if (!profile.Delivers)
        {
            logger.LogInformation("SMS to {Recipient} written to the log provider ({Length} characters).", Masking.Mask(sms.To), sms.Text.Length);
            return new DeliveryReceipt(IntegrationCatalog.Log, null, sms.To);
        }
        var gateway = Gateway(profile);
        var to = PhoneNumbers.Normalize(profile.Get("redirectTo") ?? sms.To, profile.Get("defaultCountryCode"));
        var text = profile.Get("redirectTo") is null ? sms.Text : $"[Test for {sms.To}] {sms.Text}";
        var receipt = await Guard(() => gateway.SendAsync(profile, to, text, sms.SenderId, ct), ct);
        return receipt with { Recipient = to };
    }

    public Task<string> VerifyAsync(IntegrationProfile profile, CancellationToken ct)
    {
        if (!profile.Delivers)
            return Task.FromResult("The log provider is selected: messages are written to the application log and nothing is delivered.");
        return profile.Channel == IntegrationCatalog.Email
            ? Guard(() => smtp.VerifyAsync(profile, ct), ct)
            : Guard(() => Gateway(profile).VerifyAsync(profile, ct), ct);
    }

    private ISmsGateway Gateway(IntegrationProfile profile) =>
        gateways.FirstOrDefault(g => g.Provider == profile.Provider)
        ?? throw new DeliveryException($"SMS provider '{profile.Provider}' is not supported.", permanent: true);

    /// <summary>Turns provider, network and timeout errors into delivery errors with a readable message.</summary>
    private static async Task<T> Guard<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            return await action();
        }
        catch (DeliveryException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DeliveryException("The provider did not answer in time.");
        }
        catch (HttpRequestException ex)
        {
            throw new DeliveryException($"The gateway could not be reached: {ex.Message}", inner: ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DeliveryException(ex.Message, inner: ex);
        }
    }
}

/// <summary>SMTP delivery with MailKit: STARTTLS (port 587), implicit TLS (port 465) or plain connections.</summary>
public sealed class SmtpEmailSender
{
    public async Task<DeliveryReceipt> SendAsync(IntegrationProfile p, OutgoingEmail email, CancellationToken ct)
    {
        var fromAddress = p.Get("fromAddress") ?? throw new DeliveryException("The sender address is not configured.", permanent: true);
        var redirect = p.Get("redirectTo");
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(p.Get("fromName") ?? email.FromName ?? "", fromAddress));
        message.To.Add(Address(redirect ?? email.To));
        if (p.Get("replyTo") is { } replyTo) message.ReplyTo.Add(Address(replyTo));
        message.Subject = redirect is null ? email.Subject : $"[Test for {email.To}] {email.Subject}";
        message.MessageId = MimeUtils.GenerateMessageId(fromAddress[(fromAddress.IndexOf('@') + 1)..]);
        message.Headers.Add("Auto-Submitted", "auto-generated");
        message.Body = new BodyBuilder { TextBody = email.TextBody, HtmlBody = email.HtmlBody }.ToMessageBody();

        using var client = await ConnectAsync(p, ct);
        try
        {
            await client.SendAsync(message, ct);
        }
        catch (SmtpCommandException ex)
        {
            var permanent = ex.ErrorCode == SmtpErrorCode.RecipientNotAccepted;
            throw new DeliveryException($"The mail server refused the message: {ex.Message} (SMTP {(int)ex.StatusCode}).", permanent, ex);
        }
        await client.DisconnectAsync(true, ct);
        return new DeliveryReceipt("smtp", message.MessageId, redirect ?? email.To);
    }

    public async Task<string> VerifyAsync(IntegrationProfile p, CancellationToken ct)
    {
        using var client = await ConnectAsync(p, ct);
        await client.NoOpAsync(ct);
        await client.DisconnectAsync(true, ct);
        var account = p.Get("userName");
        return $"Connected to {p.Get("host")}:{p.Get("port")} ({Encryption(p)})" +
               (account is null ? " without signing in." : $" and signed in as {account}.");
    }

    private static async Task<SmtpClient> ConnectAsync(IntegrationProfile p, CancellationToken ct)
    {
        var host = p.Get("host") ?? throw new DeliveryException("The mail server host is not configured.");
        var port = p.GetInt("port", 587);
        var client = new SmtpClient { Timeout = p.GetInt("timeoutSeconds", 30) * 1000 };
        try
        {
            var options = p.Get("encryption") switch
            {
                "ssl" => SecureSocketOptions.SslOnConnect,
                "none" => SecureSocketOptions.None,
                _ => SecureSocketOptions.StartTls
            };
            await client.ConnectAsync(host, port, options, ct);
            if (p.Get("userName") is { } userName)
                await client.AuthenticateAsync(userName, p.Secret("password") ?? "", ct);
            return client;
        }
        catch (AuthenticationException ex)
        {
            client.Dispose();
            throw new DeliveryException($"The mail server rejected the user name or password: {ex.Message}", inner: ex);
        }
        catch (SslHandshakeException ex)
        {
            client.Dispose();
            throw new DeliveryException($"The secure connection to {host}:{port} failed. Check the encryption setting (STARTTLS for port 587, SSL for port 465).", inner: ex);
        }
        catch (SocketException ex)
        {
            client.Dispose();
            throw new DeliveryException($"Could not connect to {host}:{port}: {ex.Message}", inner: ex);
        }
        catch (Exception ex) when (ex is ServiceNotConnectedException or ProtocolException or SmtpCommandException or IOException)
        {
            client.Dispose();
            throw new DeliveryException($"The mail server at {host}:{port} returned an error: {ex.Message}", inner: ex);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static string Encryption(IntegrationProfile p) => p.Get("encryption") switch { "ssl" => "SSL/TLS", "none" => "no encryption", _ => "STARTTLS" };

    private static MailboxAddress Address(string value) =>
        MailboxAddress.TryParse(value, out var address) ? address : throw new DeliveryException($"'{value}' is not a valid email address.", permanent: true);
}

/// <summary>Converts the phone numbers people type into international (E.164) format.</summary>
public static class PhoneNumbers
{
    /// <param name="defaultCountryCode">Calling code added to national numbers, e.g. 251 turns 0911223344 into +251911223344.</param>
    public static string Normalize(string raw, string? defaultCountryCode)
    {
        var trimmed = raw.Trim();
        var digits = new string(trimmed.Where(char.IsDigit).ToArray());
        var international = trimmed.StartsWith('+');
        if (!international && digits.StartsWith("00")) { digits = digits[2..]; international = true; }
        var cc = new string((defaultCountryCode ?? "").Where(char.IsDigit).ToArray());
        if (!international && cc.Length == 0 && digits.StartsWith('0'))
            throw new DeliveryException($"'{raw}' is a national number. Set the default country code in the SMS settings.", permanent: true);
        if (!international && cc.Length > 0)
        {
            if (digits.StartsWith('0')) digits = cc + digits.TrimStart('0');
            else if (!(digits.StartsWith(cc) && digits.Length >= cc.Length + 8)) digits = cc + digits;
        }
        if (digits.Length is < 8 or > 15) throw new DeliveryException($"'{raw}' is not a valid phone number.", permanent: true);
        return "+" + digits;
    }
}
