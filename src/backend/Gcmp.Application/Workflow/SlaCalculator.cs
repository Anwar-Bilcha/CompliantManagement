using System.Globalization;
using Gcmp.Configuration;
using Gcmp.Configuration.Model;

namespace Gcmp.Application.Workflow;

public sealed record SlaDeadline(DateTimeOffset DueAt, DateTimeOffset WarnAt, string RuleCode);

/// <summary>Working-calendar deadline calculation (working days, public holidays, working hours, priority multipliers).</summary>
public static class SlaCalculator
{
    public static SlaDeadline? Compute(TenantConfiguration c, string? slaCode, string? priority, DateTimeOffset start)
    {
        var rule = c.Sla(slaCode);
        if (rule is null || !c.IsModuleEnabled("sla")) return null;
        var multiplier = priority is not null && c.SlaRules.PriorityMultipliers.TryGetValue(priority, out var m) ? m : 1.0;
        var days = Math.Max(1, (int)Math.Ceiling(rule.TargetWorkingDays * multiplier));

        var tz = TimeZoneInfo.TryFindSystemTimeZoneById(c.Tenant.Timezone, out var found) ? found : TimeZoneInfo.Utc;
        var localStart = TimeZoneInfo.ConvertTime(start, tz);
        var dueDate = AddWorkingDays(DateOnly.FromDateTime(localStart.DateTime), days, c.Calendars);
        var end = TimeOnly.TryParse(c.Calendars.WorkingHours.End, CultureInfo.InvariantCulture, out var e) ? e : new TimeOnly(17, 0);
        var localDue = dueDate.ToDateTime(end, DateTimeKind.Unspecified);
        var due = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localDue, tz), TimeSpan.Zero);
        var warn = start + TimeSpan.FromTicks((long)((due - start).Ticks * (rule.WarningPercent / 100.0)));
        return new SlaDeadline(due, warn, rule.Code);
    }

    public static DateOnly AddWorkingDays(DateOnly start, int days, CalendarsSection calendar)
    {
        var date = start;
        var added = 0;
        while (added < days)
        {
            date = date.AddDays(1);
            if (IsWorkingDay(date, calendar)) added++;
        }
        return date;
    }

    public static bool IsWorkingDay(DateOnly date, CalendarsSection calendar)
    {
        var iso = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (calendar.HolidayExceptions.Contains(iso)) return true;
        if (calendar.Holidays.Any(h => h.Date == iso)) return false;
        return calendar.WorkingDays.Contains(date.DayOfWeek.ToString());
    }
}
