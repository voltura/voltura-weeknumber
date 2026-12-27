using System.Globalization;

namespace VolturaWeekNumber.Features.Calendar;

public enum CalendarMode
{
    Regional,
    Iso,
    Custom,
}

public sealed record CalendarOptions(
    CalendarMode Mode = CalendarMode.Regional,
    DayOfWeek FirstDay = DayOfWeek.Monday,
    CalendarWeekRule Rule = CalendarWeekRule.FirstFourDayWeek
);

public sealed record WeekResult(int Number, int? IsoYear, DateOnly WeekStart);

public sealed record WeekRange(DateOnly Start, DateOnly End);

public static class WeekCalculator
{
    public static WeekResult Calculate(DateOnly date, CalendarOptions options, CultureInfo region)
    {
        var (calendar, first, rule, iso) = ResolveConvention(options, region);

        var value = date.ToDateTime(TimeOnly.MinValue);
        var number = iso
            ? ISOWeek.GetWeekOfYear(value)
            : calendar.GetWeekOfYear(value, rule, first);
        var offset = ((int)date.DayOfWeek - (int)first + 7) % 7;

        return new(
            number,
            iso
                ? ISOWeek.GetYear(value)
                : null,
            DateOnly.FromDayNumber(Math.Max(0, date.DayNumber - offset))
        );
    }

    internal static WeekRange Range(DateOnly date, CalendarOptions options, CultureInfo region)
    {
        var offset = ((int)date.DayOfWeek - (int)FirstWeekday(options, region) + 7) % 7;
        var start = date.DayNumber - offset;

        return new(DateOnly.FromDayNumber(Math.Max(0, start)),
            DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, start + 6)));
    }

    internal static DayOfWeek FirstWeekday(CalendarOptions options, CultureInfo region) =>
        ResolveConvention(options, region).First;

    internal static string ConventionIdentity(CalendarOptions options, CultureInfo region)
    {
        var (calendar, first, rule, iso) = ResolveConvention(options, region);

        if (iso)
        {
            return "ISO8601";
        }

        var identity = FormattableString.Invariant($"{calendar.GetType().Name}|{(int)first}|{(int)rule}");

        return calendar is HijriCalendar { HijriAdjustment: not 0 } hijri
            ? FormattableString.Invariant($"{identity}|{hijri.HijriAdjustment}")
            : identity;
    }

    internal static int LookupYear(DateOnly date, CalendarOptions options, CultureInfo region) =>
        ResolveConvention(options, region).Iso
            ? ISOWeek.GetYear(date.ToDateTime(TimeOnly.MinValue))
            : date.Year;

    internal static CalendarWeekRule WeekRule(CalendarOptions options, CultureInfo region)
    {
        var convention = ResolveConvention(options, region);

        return convention.Iso
            ? CalendarWeekRule.FirstFourDayWeek
            : convention.Rule;
    }

    private static (System.Globalization.Calendar Calendar, DayOfWeek First, CalendarWeekRule Rule, bool Iso)
        ResolveConvention(CalendarOptions options, CultureInfo region)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(region);

        var calendar = region.DateTimeFormat.Calendar;
        var first =
            options.Mode == CalendarMode.Regional
                ? region.DateTimeFormat.FirstDayOfWeek
                : options.FirstDay;
        var rule =
            options.Mode == CalendarMode.Regional
                ? region.DateTimeFormat.CalendarWeekRule
                : options.Rule;
        var iso =
            options.Mode == CalendarMode.Iso
            || (
                calendar is GregorianCalendar
                && first == DayOfWeek.Monday
                && rule == CalendarWeekRule.FirstFourDayWeek
            );

        if (iso)
        {
            first = DayOfWeek.Monday;
        }

        return (calendar, first, rule, iso);
    }

    public static IReadOnlyList<WeekRange> FindRanges(
        int year,
        int week,
        CalendarOptions options,
        CultureInfo region
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(region);

        if (year is < 1 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(year));
        }

        if (week is < 1 or > 56)
        {
            throw new ArgumentOutOfRangeException(nameof(week));
        }

        var ranges = new List<WeekRange>();
        var date = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);

        while (true)
        {
            try
            {
                var result = Calculate(date, options, region);

                if (
                    result.Number == week
                    && (result.IsoYear is null || result.IsoYear == year)
                    && (ranges.Count == 0 || ranges[^1].Start != result.WeekStart)
                )
                {
                    ranges.Add(Range(date, options, region));
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                // The active regional calendar may not support the entire Gregorian year.
            }

            if (date == last)
            {
                return ranges;
            }

            date = date.AddDays(1);
        }
    }

    // A displayed range can cross the calendar's lower limit or contain two
    // different week numbers. Use only a date belonging to the requested week.
    internal static DateOnly FindAnchor(WeekRange range, int week, CalendarOptions options, CultureInfo region, int? year = null)
    {
        var (calendar, _, _, iso) = ResolveConvention(options, region);

        var first = iso
            ? range.Start.DayNumber
            : Math.Max(range.Start.DayNumber, DateOnly.FromDateTime(calendar.MinSupportedDateTime).DayNumber);

        for (var day = first; day <= range.End.DayNumber; day++)
        {
            var date = DateOnly.FromDayNumber(day);

            if ((year is null || date.Year == year) && Calculate(date, options, region).Number == week)
            {
                return date;
            }
        }

        throw new ArgumentException("The range does not contain the requested week.", nameof(range));
    }

    public static TimeSpan UntilNextMidnight(DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var next = DateTime.SpecifyKind(local.Date.AddDays(1), DateTimeKind.Unspecified);

        while (zone.IsInvalidTime(next))
        {
            next = next.AddMinutes(1);
        }

        // A clock change can repeat midnight. The greater offset represents
        // the first occurrence, when the date actually changes.

        var offset = zone.IsAmbiguousTime(next)
            ? zone.GetAmbiguousTimeOffsets(next).Max()
            : zone.GetUtcOffset(next);

        return new DateTimeOffset(next, offset) - now;
    }
}
