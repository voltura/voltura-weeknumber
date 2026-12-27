using System.Globalization;
using System.Text.RegularExpressions;

namespace VolturaWeekNumber.Features.Calendar;

// Explicit ISO identifiers always refer to ISO week-years. Bare weeks use the
// user's convention and may identify two different weeks in a Gregorian year.
internal sealed partial record WeekInput(DateOnly Date, bool Iso, int? AmbiguousYear = null, int? AmbiguousWeek = null, bool FollowToday = false)
{
    // WPF's picker represents Gregorian dates across years 1–9999, even in
    // regions whose default calendar only supports a small part of that span.
    internal static CultureInfo EntryCulture => EntryCultureFor(CultureInfo.CurrentCulture);

    private static CultureInfo EntryCultureFor(CultureInfo region) =>
        region.DateTimeFormat.Calendar is GregorianCalendar
            ? region
            : CultureInfo.GetCultureInfo("en-CA");

    [GeneratedRegex(@"^(?:(?<iso>[0-9]{4})-W(?<week>[0-9]{1,2})|(?:W|v\.?)\s*(?<week>[0-9]{1,2})(?:\s+(?<year>[0-9]{4}))?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WeekPattern();

    internal static WeekInput? Parse(string text, DateOnly today, CalendarOptions options, CultureInfo region)
    {
        text = text.Trim();

        if (text.Length is 0 or > 64)
        {
            return null;
        }

        if (text[0] is '+' or '-')
        {
            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var offset))
            {
                return null;
            }

            var day = today.DayNumber + offset * 7L;

            return day >= 0 && day <= DateOnly.MaxValue.DayNumber
                ? new(DateOnly.FromDayNumber((int)day), false, FollowToday: offset == 0)
                : null;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return new(date, false);
        }

        var match = WeekPattern().Match(text);

        if (!match.Success)
        {
            var entry = EntryCultureFor(region);

            return DateOnly.TryParseExact(text, "d", entry, DateTimeStyles.AllowWhiteSpaces, out date)
                || DateOnly.TryParse(text, entry, DateTimeStyles.AllowWhiteSpaces, out date)
                ? new(date, false)
                : null;
        }

        var iso = match.Groups["iso"].Success;
        var digits = match.Groups[iso
            ? "iso"
            : "year"].Value;
        var week = int.Parse(match.Groups["week"].Value, CultureInfo.InvariantCulture);
        var year = digits.Length == 0
            ? WeekCalculator.LookupYear(today, options, region)
            : int.Parse(digits, CultureInfo.InvariantCulture);

        if (year == 0 || week is < 1 or > 56)
        {
            return null;
        }

        var effective = iso
            ? new CalendarOptions(CalendarMode.Iso)
            : options;
        var ranges = WeekCalculator.FindRanges(year, week, effective, region);

        if (ranges.Count == 0)
        {
            return null;
        }

        if (ranges.Count > 1)
        {
            return new(today, false, year, week);
        }

        var anchor = WeekCalculator.FindAnchor(ranges[0], week, effective, region, iso
            ? null
            : year);

        return new(anchor, iso);
    }
}
