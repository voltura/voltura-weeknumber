using System.ComponentModel;
using System.Globalization;
using VolturaWeekNumber.Features.Calendar;

namespace VolturaWeekNumber.Ui;

public sealed class WeekLookupViewModel : INotifyPropertyChanged
{
    private CalendarOptions _options = new();
    private string _yearInput = string.Empty;
    private string _weekInput = string.Empty;
    private bool _edited;
    private bool _invalid;
    private string? _convention;
    private CultureInfo? _displayCulture;
    private WeekReference[] _references = [];
    public bool CanCopyWeek => _references.Length > 0;

    internal string CopyText(WeekReferenceFormat format) => WeekReferenceFormatter.Format(
        _references, format, Strings.Current.Culture, Strings.Current["WeekNumberFormat"]);

    public event PropertyChangedEventHandler? PropertyChanged;

    public string YearInput
    {
        get => _yearInput;
        set => SetInput(ref _yearInput, value, nameof(YearInput), edited: true);
    }

    public string WeekInput
    {
        get => _weekInput;
        set => SetInput(ref _weekInput, value, nameof(WeekInput), edited: true);
    }

    public string ResultText => string.Join(Environment.NewLine, _references.Select(reference =>
        $"{Format(reference.Range.Start)} – {Format(reference.Range.End)}"));

    public string ErrorText => _invalid
        ? Strings.Current["InvalidWeekLookup"]
        : string.Empty;

    public void Apply(CalendarOptions options)
    {
        _options = options;

        if (_convention is not null)
        {
            RefreshContext();
        }
    }

    internal void RefreshIfOpened(DateTime today)
    {
        if (_convention is not null)
        {
            Refresh(today);
        }
    }

    public void Refresh(DateTime today)
    {
        RefreshContext();

        if (_edited)
        {
            return;
        }

        string year;
        string week;

        try
        {
            var result = WeekCalculator.Calculate(DateOnly.FromDateTime(today), _options, CultureInfo.CurrentCulture);

            year = (result.IsoYear ?? today.Year).ToString(CultureInfo.InvariantCulture);
            week = result.Number.ToString(CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            year = week = string.Empty;
        }

        SetInput(ref _yearInput, year, nameof(YearInput), edited: false);
        SetInput(ref _weekInput, week, nameof(WeekInput), edited: false);
    }

    private void RefreshContext()
    {
        var convention = WeekCalculator.ConventionIdentity(_options, CultureInfo.CurrentCulture);

        if (_convention != convention)
        {
            _convention = convention;
            ClearResult();
        }

        if (_displayCulture != Strings.Current.Culture)
        {
            _displayCulture = Strings.Current.Culture;
            NotifyText();
        }
    }

    public void Find()
    {
        RefreshContext();

        if (
            !int.TryParse(YearInput, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(WeekInput, NumberStyles.None, CultureInfo.InvariantCulture, out var week)
            || year is < 1 or > 9999
            || week is < 1 or > 56
        )
        {
            SetResult([], invalid: true);

            return;
        }

        var region = CultureInfo.CurrentCulture;
        var ranges = WeekCalculator.FindRanges(year, week, _options, region);
        var references = ranges.Select(range => new WeekReference(
            WeekCalculator.FindAnchor(range, week, _options, region), week, range, year)).ToArray();

        SetResult(references, invalid: references.Length == 0);
    }

    private static string Format(DateOnly date) => date.ToString("D", Strings.Current.Culture);

    private void ClearResult()
    {
        if (_invalid || CanCopyWeek)
        {
            SetResult([], invalid: false);
        }
    }

    private void SetResult(WeekReference[] references, bool invalid)
    {
        _references = references;
        _invalid = invalid;
        NotifyText();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanCopyWeek)));
    }

    private void NotifyText()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ResultText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ErrorText)));
    }

    private void SetInput(ref string field, string value, string property, bool edited)
    {
        if (field == value)
        {
            return;
        }

        field = value;
        _edited |= edited;
        ClearResult();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
}
