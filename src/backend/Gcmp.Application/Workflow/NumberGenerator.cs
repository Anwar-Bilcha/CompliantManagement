using System.Globalization;
using System.Text.RegularExpressions;
using Gcmp.Application.Abstractions;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;
using Gcmp.Domain;
using Gcmp.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Application.Workflow;

/// <summary>
/// Generates configurable reference numbers, e.g. {TENANT_PREFIX}-{YEAR}-{CATEGORY}-{SEQUENCE:5}.
/// Sequences are stored per tenant with optimistic concurrency; callers retry on conflict.
/// </summary>
public sealed partial class NumberGenerator(ITenantDbContext db, IClock clock)
{
    [GeneratedRegex(@"\{SEQUENCE(?::(\d))?\}")]
    private static partial Regex SequenceToken();

    public async Task<string> NextAsync(TenantConfiguration c, NumberFormatDef format, string sequenceName, string? categoryCode, CancellationToken ct)
    {
        var tz = TimeZoneInfo.TryFindSystemTimeZoneById(c.Tenant.Timezone, out var found) ? found : TimeZoneInfo.Utc;
        var local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, tz).DateTime);
        var year = format.YearCalendar == "ethiopic" ? EthiopianCalendar.YearOf(local) : local.Year;
        var month = format.YearCalendar == "ethiopic" ? EthiopianCalendar.FromGregorian(local).Month : local.Month;
        var usesCategory = format.Format.Contains("{CATEGORY}");
        var key = $"{sequenceName}:{(format.SequenceScope == "year" ? year.ToString(CultureInfo.InvariantCulture) : "all")}:{(usesCategory ? categoryCode : "")}";

        var sequence = db.NumberSequences.Local.FirstOrDefault(s => s.Key == key)
                       ?? await db.NumberSequences.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (sequence is null)
        {
            sequence = new NumberSequence { Key = key, Value = 0 };
            db.NumberSequences.Add(sequence);
        }
        sequence.Value++;
        sequence.ConcurrencyStamp = Guid.NewGuid();

        var result = format.Format
            .Replace("{TENANT_PREFIX}", format.TenantPrefix)
            .Replace("{YEAR}", year.ToString(CultureInfo.InvariantCulture))
            .Replace("{MONTH}", month.ToString("00", CultureInfo.InvariantCulture))
            .Replace("{CATEGORY}", categoryCode ?? "");
        return SequenceToken().Replace(result, m =>
        {
            var width = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
            return sequence.Value.ToString(new string('0', width), CultureInfo.InvariantCulture);
        });
    }
}
