using System.Globalization;

namespace VolturaWeekNumber.Features.Calendar;

internal enum WeekReferenceFormat
{
    Iso,
    Short,
    Localized,
    Number,
    Label,
    LabelYear,
    IsoCode,
    Dates,
    First,
    Last,
}

internal sealed record WeekReference(DateOnly Anchor, int Number, WeekRange Range, int? Year = null)
{
    internal static WeekReference ForDate(DateOnly date, CalendarOptions options)
    {
        var region = CultureInfo.CurrentCulture;
        var week = WeekCalculator.Calculate(date, options, region);

        return new(date, week.Number, WeekCalculator.Range(date, options, region), week.IsoYear ?? date.Year);
    }
}

internal static class WeekReferenceFormatter
{
    internal static string Format(
        IEnumerable<WeekReference> references,
        WeekReferenceFormat format,
        CultureInfo culture,
        string weekNumberPattern
    ) => string.Join(Environment.NewLine, references.Select(reference =>
        FormatOne(reference, format, culture, weekNumberPattern)).Distinct(StringComparer.Ordinal));

    private static string FormatOne(
        WeekReference reference,
        WeekReferenceFormat format,
        CultureInfo culture,
        string weekNumberPattern
    )
    {
        if (format is WeekReferenceFormat.Iso or WeekReferenceFormat.IsoCode)
        {
            var iso = WeekCalculator.Calculate(reference.Anchor, new(CalendarMode.Iso), CultureInfo.InvariantCulture);
            var code = FormattableString.Invariant($"{iso.IsoYear:D4}-W{iso.Number:D2}");

            if (format == WeekReferenceFormat.IsoCode)
            {
                return code;
            }

            var range = WeekCalculator.Range(reference.Anchor, new(CalendarMode.Iso), CultureInfo.InvariantCulture);

            return string.Create(CultureInfo.InvariantCulture,
                $"{code} · {range.Start:yyyy-MM-dd}/{range.End:yyyy-MM-dd}");
        }

        var number = reference.Number.ToString("D2", CultureInfo.InvariantCulture);
        var start = reference.Range.Start;
        var end = reference.Range.End;

        var label = culture.TwoLetterISOLanguageName == "sv"
            ? $"v. {reference.Number}"
            : string.Format(culture, weekNumberPattern, reference.Number);
        var year = reference.Year ?? reference.Anchor.Year;

        return format switch
        {
            WeekReferenceFormat.Number => reference.Number.ToString(CultureInfo.InvariantCulture),
            WeekReferenceFormat.Label => label,
            WeekReferenceFormat.LabelYear => $"{label} {year}",
            WeekReferenceFormat.Dates => $"{start.ToString("d MMMM yyyy", culture)} – {end.ToString("d MMMM yyyy", culture)}",
            WeekReferenceFormat.First => start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WeekReferenceFormat.Last => end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WeekReferenceFormat.Short => $"W{number} · {start.ToString("d", culture)}–{end.ToString("d", culture)}",
            WeekReferenceFormat.Localized =>
                $"{string.Format(culture, weekNumberPattern, number)} · {start.ToString("D", culture)} – {end.ToString("D", culture)}",
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
    }
}
