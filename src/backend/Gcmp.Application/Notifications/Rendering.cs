using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Gcmp.Configuration.Model;
using Gcmp.SharedKernel;

namespace Gcmp.Application.Notifications;

/// <summary>Replaces {Placeholder} tokens with values. Unknown tokens render as empty text.</summary>
public static partial class TemplateRenderer
{
    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9]*)\}")]
    private static partial Regex PlaceholderRegex();

    public static string Render(string? text, IReadOnlyDictionary<string, string?> values) =>
        text is null ? "" : PlaceholderRegex().Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v ?? "" : "");

    public static IReadOnlyList<string> Placeholders(string? text) =>
        text is null ? [] : PlaceholderRegex().Matches(text).Select(m => m.Groups[1].Value).Distinct().ToList();
}

public sealed record SmsMeasurement(int Characters, int Segments, string Encoding);

/// <summary>Computes SMS length and segments (GSM-7 vs UCS-2; Ethiopic script always needs UCS-2).</summary>
public static class SmsCalculator
{
    private const string Gsm7Basic =
        "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";
    private const string Gsm7Extended = "^{}\\[~]|€";

    public static SmsMeasurement Measure(string text, SmsLimits limits)
    {
        var gsm = text.All(ch => Gsm7Basic.Contains(ch) || Gsm7Extended.Contains(ch));
        if (gsm)
        {
            var units = text.Sum(ch => Gsm7Extended.Contains(ch) ? 2 : 1);
            var segments = units <= limits.Gsm7SingleSegment ? 1 : (int)Math.Ceiling(units / (double)limits.Gsm7MultiSegment);
            return new SmsMeasurement(units, Math.Max(segments, 1), "GSM-7");
        }
        var length = text.Length;
        var ucsSegments = length <= limits.Ucs2SingleSegment ? 1 : (int)Math.Ceiling(length / (double)limits.Ucs2MultiSegment);
        return new SmsMeasurement(length, Math.Max(ucsSegments, 1), "UCS-2");
    }
}

public sealed record EmailBranding(string InstitutionName, string PrimaryColor, string? Footer, string? Contact);

/// <summary>
/// The platform-owned responsive email layout. Users only write plain text; the body is HTML-encoded
/// and wrapped here, so tenant administrators never write or see HTML.
/// </summary>
public static class EmailLayout
{
    public static string Render(string subject, string body, EmailBranding branding, string language, string direction = "ltr")
    {
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var paragraphs = new StringBuilder();
        foreach (var block in body.Replace("\r\n", "\n").Split("\n\n"))
            paragraphs.Append("<p style=\"margin:0 0 16px 0;line-height:1.6;\">")
                .Append(string.Join("<br>", block.Split('\n').Select(E)))
                .Append("</p>");
        var color = Regex.IsMatch(branding.PrimaryColor, "^#[0-9A-Fa-f]{6}$") ? branding.PrimaryColor : "#1F4E79";
        return $"""
<!DOCTYPE html>
<html lang="{E(language)}" dir="{(direction == "rtl" ? "rtl" : "ltr")}">
<head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{E(subject)}</title></head>
<body style="margin:0;padding:0;background:#f3f5f8;font-family:'Noto Sans Ethiopic','Segoe UI',Arial,sans-serif;color:#1d2433;">
<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f3f5f8;padding:24px 12px;">
<tr><td align="center">
<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border-radius:8px;overflow:hidden;">
<tr><td style="background:{color};color:#ffffff;padding:20px 24px;font-size:18px;font-weight:600;">{E(branding.InstitutionName)}</td></tr>
<tr><td style="padding:24px;font-size:15px;">{paragraphs}</td></tr>
<tr><td style="padding:16px 24px;background:#f8f9fb;color:#5b6475;font-size:12px;line-height:1.5;">{E(branding.Footer)}{(branding.Contact is null ? "" : "<br>" + E(branding.Contact))}</td></tr>
</table>
</td></tr>
</table>
</body>
</html>
""";
    }
}

public static class DateText
{
    public static string Format(DateTimeOffset? value, string timezone, string calendar, string language, bool includeTime = false)
    {
        if (value is null) return "";
        var tz = TimeZoneInfo.TryFindSystemTimeZoneById(timezone, out var found) ? found : TimeZoneInfo.Utc;
        var local = TimeZoneInfo.ConvertTime(value.Value, tz);
        var date = DateOnly.FromDateTime(local.DateTime);
        var text = calendar == "ethiopic"
            ? EthiopianCalendar.Format(date) + (language is "am" or "har" or "ti" ? " ዓ.ም." : " E.C.")
            : date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return includeTime ? $"{text} {local:HH:mm}" : text;
    }
}
