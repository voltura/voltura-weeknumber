using System.ComponentModel;
using System.Globalization;
using VolturaWeekNumber.Features.Localization;
using VolturaWeekNumber.Features.Calendar;

namespace VolturaWeekNumber.Ui;

public sealed class Strings : INotifyPropertyChanged
{
    public static Strings Current { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    private LanguageDefinition _language = LanguageCatalog.All[0];
    public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en-GB");
    public string LanguageHeading => _language.Id == "en"
        ? "Language"
        : $"{this["Language"]} / Language";

    public string this[string key] =>
        key == nameof(LanguageHeading)
            ? LanguageHeading
            : _language.Entries.TryGetValue(key, out var value)
                ? value
                : key;

    public string WeekNumber(int? number) => string.Format(
        Culture,
        this["WeekNumberFormat"],
        number?.ToString("D2", CultureInfo.InvariantCulture) ?? "—"
    );

    internal string Describe(CalendarOptions options)
    {
        var region = CultureInfo.CurrentCulture;

        if (WeekCalculator.ConventionIdentity(options, region) == "ISO8601")
        {
            return this["Iso"];
        }

        var first = Culture.DateTimeFormat.GetDayName(WeekCalculator.FirstWeekday(options, region));
        var rule = WeekCalculator.WeekRule(options, region) switch
        {
            CalendarWeekRule.FirstDay => "FirstDayRule",
            CalendarWeekRule.FirstFullWeek => "FirstFullRule",
            _ => "FirstFourRule",
        };

        return $"{first} · {this[rule]}";
    }

    internal string FormatRange(WeekRange range)
    {
        var (start, end) = range;

        if (Culture.TwoLetterISOLanguageName is "zh" or "ja" or "ko")
        {
            return $"{start.ToString("d", Culture)} – {end.ToString("d", Culture)}";
        }

        var pattern = start.Year != end.Year
            ? "d MMM yyyy"
            : start.Month == end.Month
                ? "d"
                : "d MMM";
        var first = pattern == "d"
            ? start.Day.ToString(Culture)
            : start.ToString(pattern, Culture);

        return $"{first}–{end.ToString("d MMM yyyy", Culture)}";
    }

    public void SetLanguage(string language)
    {
        _language = LanguageCatalog.Resolve(language, CultureInfo.CurrentUICulture);
        Culture = CultureInfo.GetCultureInfo(_language.CultureName);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }
}
