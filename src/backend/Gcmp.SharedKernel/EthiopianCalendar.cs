namespace Gcmp.SharedKernel;

/// <summary>
/// Gregorian ⇄ Ethiopian (Amete Mihret) conversion using Julian Day Numbers.
/// .NET has no built-in Ethiopian calendar, so this small, well-tested helper is used for
/// reference numbers and server-rendered documents.
/// </summary>
public static class EthiopianCalendar
{
    private const int JdEpochOffset = 1723856;

    public static (int Year, int Month, int Day) FromGregorian(DateOnly date)
    {
        var jdn = ToJulianDayNumber(date);
        var r = Mod(jdn - JdEpochOffset, 1461);
        var n = Mod(r, 365) + 365 * (r / 1460);
        var year = 4 * FloorDiv(jdn - JdEpochOffset, 1461) + r / 365 - r / 1460;
        var month = n / 30 + 1;
        var day = Mod(n, 30) + 1;
        return (year, month, day);
    }

    public static DateOnly ToGregorian(int year, int month, int day)
    {
        var jdn = JdEpochOffset + 365 + 365 * (year - 1) + FloorDiv(year, 4) + 30 * month + day - 31;
        return FromJulianDayNumber(jdn);
    }

    public static int YearOf(DateOnly date) => FromGregorian(date).Year;

    public static string Format(DateOnly date)
    {
        var (y, m, d) = FromGregorian(date);
        return $"{d:00}/{m:00}/{y}";
    }

    private static int ToJulianDayNumber(DateOnly date) => date.DayNumber + 1721426;
    private static DateOnly FromJulianDayNumber(int jdn) => DateOnly.FromDayNumber(jdn - 1721426);
    private static int Mod(int a, int b) => ((a % b) + b) % b;
    private static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);
}
