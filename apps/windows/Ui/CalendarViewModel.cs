using System.ComponentModel;
using System.Globalization;
using System.Windows.Media.Imaging;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Features.Icon;
using VolturaWeekNumber.Features.Settings;

namespace VolturaWeekNumber.Ui;

public sealed class CalendarViewModel : INotifyPropertyChanged
{
    private DateTime? _date = DateTime.Today;
    private bool _followingToday = true;
    private AppSettings _settings = new();
    private string _status = string.Empty;
    private bool? _copyResult;
    private string _weekOffsetInput = "0";
    private string _weekOffsetErrorText = string.Empty;
    private (int Week, IconAppearance Appearance)? _previewKey;
    private WeekReference? _reference;
    private bool _explicitIso;
    private bool _editing;
    internal CalendarOptions Options => _settings.Calendar;
    private CalendarOptions EffectiveOptions => _explicitIso
        ? new CalendarOptions(CalendarMode.Iso)
        : Options;
    public DayOfWeek EffectiveFirstDay => WeekCalculator.FirstWeekday(EffectiveOptions, CultureInfo.CurrentCulture);
    public string RangeText { get; private set; } = "";
    public string InputHint { get; private set; } = "";
    public bool CanCopyWeek => !_editing && _reference is not null;
    private bool _invalidInput;
    public string InputError => _invalidInput
        ? string.Format(Strings.Current.Culture, Strings.Current["InvalidDateOrWeek"], WeekInput.EntryCulture.DateTimeFormat.ShortDatePattern)
        : "";

    internal void SetEditing(bool editing)
    {
        if (_editing == editing)
        {
            return;
        }

        _editing = editing;
        _invalidInput = false;
        ClearCopyResult();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanCopyWeek)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(InputError)));
    }

    internal void ResolveInput(WeekInput? input)
    {
        _editing = false;
        _explicitIso = input?.Iso == true;
        _date = input is { AmbiguousYear: null }
            ? input.Date.ToDateTime(TimeOnly.MinValue)
            : null;
        _followingToday = input?.FollowToday == true;
        _invalidInput = input is null;
        ClearCopyResult();
        WeekOffsetErrorText = "";
        Refresh();
    }

    private void ResetInput()
    {
        _editing = false;
        _explicitIso = false;
        _invalidInput = false;
        ClearCopyResult();
    }

    internal string CopyText(WeekReferenceFormat format) => WeekReferenceFormatter.Format(
        !_editing && _reference is { } reference
            ? [reference]
            : [],
        format, Strings.Current.Culture, Strings.Current["WeekNumberFormat"]);
    public event PropertyChangedEventHandler? PropertyChanged;
    public WeekLookupViewModel WeekLookup { get; } = new();
    internal CalendarBrowserViewModel CalendarBrowser { get; } = new();
    public DateSpanViewModel DateSpan { get; } = new();
    public DateLookupViewModel DayOfYear { get; } = new(false);
    public DateLookupViewModel JulianDay { get; } = new(true);
    public SettingsEditor Editor { get; } = new();
    public DateTime? SelectedDate
    {
        get => _date;
        set
        {
            if (_date == value?.Date)
            {
                return;
            }

            ResetInput();
            _date = value?.Date;
            _followingToday = false;
            WeekOffsetErrorText = string.Empty;
            Refresh();
        }
    }
    public string WeekOffsetInput
    {
        get => _weekOffsetInput;
        set
        {
            if (_weekOffsetInput == value)
            {
                return;
            }

            _weekOffsetInput = value;
            WeekOffsetErrorText = string.Empty;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WeekOffsetInput)));
        }
    }
    public string WeekOffsetErrorText
    {
        get => _weekOffsetErrorText;
        private set
        {
            if (_weekOffsetErrorText == value)
            {
                return;
            }

            _weekOffsetErrorText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WeekOffsetErrorText)));
        }
    }
    public bool CanMovePreviousWeek => CanMoveWeek(-1);
    public bool CanMoveNextWeek => CanMoveWeek(1);
    public string WeekText { get; private set; } = string.Empty;
    public string DateText { get; private set; } = string.Empty;
    public string ConventionText { get; private set; } = string.Empty;
    public string WeekYearText { get; private set; } = string.Empty;
    public BitmapSource? Preview { get; private set; }
    public string Status
    {
        get => _copyResult is { } success
            ? Strings.Current[success
                ? "Copied"
                : "CopyFailed"]
            : _status;
        set
        {
            _copyResult = null;
            _status = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        }
    }

    internal void ShowCopyResult(bool success)
    {
        _copyResult = success;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
    }

    private void ClearCopyResult()
    {
        if (_copyResult is not null)
        {
            _copyResult = null;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        }
    }
    public string VersionText { get; } =
        "Voltura WeekNumber " + typeof(CalendarViewModel).Assembly.GetName().Version?.ToString(3);

    // AppRuntime refreshes the calendar and tray together after applying settings.
    public void Apply(AppSettings settings)
    {
        if (_settings.Calendar != settings.Calendar)
        {
            _explicitIso = false;
        }

        _settings = settings;
        Editor.Load(settings);
        Editor.RefreshLabels();
        WeekLookup.Apply(settings.Calendar);
        CalendarBrowser.Apply(settings.Calendar);
        WeekOffsetErrorText = string.Empty;
    }

    public void Refresh() => Refresh(DateTime.Today);

    public void Today()
    {
        ResetInput();
        _followingToday = true;
        WeekOffsetErrorText = string.Empty;
        Refresh();
    }

    public void PreviousWeek() => MoveWeek(-1);

    public void NextWeek() => MoveWeek(1);

    public void ApplyWeekOffset() => ApplyWeekOffset(DateTime.Today);

    internal void ApplyWeekOffset(DateTime today)
    {
        if (!TryParseWeekOffset(WeekOffsetInput, out var weeks))
        {
            WeekOffsetErrorText = Strings.Current["InvalidWeekOffset"];

            return;
        }

        if (weeks == 0)
        {
            ResetInput();
            _followingToday = true;
            WeekOffsetErrorText = string.Empty;
            Refresh(today);

            return;
        }

        var dayNumber = (long)DateOnly.FromDateTime(today).DayNumber + (long)weeks * 7;

        if (dayNumber is < 0 || dayNumber > DateOnly.MaxValue.DayNumber)
        {
            WeekOffsetErrorText = Strings.Current["InvalidWeekOffset"];

            return;
        }

        ResetInput();
        _date = DateOnly.FromDayNumber((int)dayNumber).ToDateTime(TimeOnly.MinValue);
        _followingToday = false;
        WeekOffsetErrorText = string.Empty;
        Refresh(today);
    }

    internal void Refresh(DateTime today)
    {
        if (_followingToday && !_editing && _date != today.Date)
        {
            _date = today.Date;
            ClearCopyResult();
        }

        WeekLookup.RefreshIfOpened(today);
        DayOfYear.Refresh(today);
        JulianDay.Refresh(today);
        DateSpan.Refresh(today);
        CalendarBrowser.Refresh(today);

        var strings = Strings.Current;

        WeekYearText = string.Empty;
        _reference = null;
        InputHint = $"{WeekInput.EntryCulture.DateTimeFormat.ShortDatePattern}  ·  {today.Year:D4}-W03  ·  +6";
        RangeText = "";

        var options = EffectiveOptions;

        ConventionText = strings.Describe(options);

        if (_date is { } date)
        {
            try
            {
                var result = WeekCalculator.Calculate(
                    DateOnly.FromDateTime(date),
                    options,
                    CultureInfo.CurrentCulture
                );

                WeekText = strings.WeekNumber(result.Number);
                _reference = WeekReference.ForDate(DateOnly.FromDateTime(date), options);
                RangeText = strings.FormatRange(_reference.Range);
                DateText = date.ToString("D", strings.Culture);
                WeekYearText =
                    result.IsoYear is { } year && year != date.Year
                        ? $"{strings["IsoYear"]}: {year}"
                        : string.Empty;

                if (result.IsoYear is null)
                {
                    // A regional year can change in any Gregorian month. Boundary weeks
                    // can also extend beyond the range of the active calendar.
                    var culture = CultureInfo.CurrentCulture;
                    var calendar = culture.DateTimeFormat.Calendar;
                    var start = DateOnly.FromDayNumber(Math.Max(_reference.Range.Start.DayNumber,
                        DateOnly.FromDateTime(calendar.MinSupportedDateTime).DayNumber));
                    var end = DateOnly.FromDayNumber(Math.Min(_reference.Range.End.DayNumber,
                        DateOnly.FromDateTime(calendar.MaxSupportedDateTime).DayNumber));
                    var first = WeekCalculator.Calculate(start, options, culture).Number;
                    var last = WeekCalculator.Calculate(end, options, culture).Number;

                    if (first != last)
                    {
                        WeekYearText = $"{strings.WeekNumber(first)} / {strings.WeekNumber(last)}";
                    }
                }

                var appearance = IconAppearance.Resolve(
                    _settings,
                    ThemeManager.IsTaskbarDark(),
                    System.Windows.SystemParameters.HighContrast
                );
                var previewKey = (result.Number, appearance);

                if (Preview is null || _previewKey != previewKey)
                {
                    Preview = CalendarIconRenderer.Render(result.Number, 128, appearance);
                    _previewKey = previewKey;
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                WeekText = "—";
                DateText = strings["CalendarUnavailable"];
                _reference = null;
                RangeText = "";
                Preview = null;
            }
        }
        else
        {
            WeekText = "—";
            DateText = strings["ChooseDate"];
            Preview = null;
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private bool CanMoveWeek(int direction) =>
        _date is { } date
        && (direction < 0
            ? date.Date >= DateTime.MinValue.AddDays(7)
            : date.Date <= DateTime.MaxValue.AddDays(-7));

    private void MoveWeek(int direction)
    {
        if (!CanMoveWeek(direction) || _date is not { } date)
        {
            return;
        }

        _editing = false;
        _invalidInput = false;
        ClearCopyResult();
        _date = date.AddDays(direction * 7);
        _followingToday = false;
        WeekOffsetErrorText = string.Empty;
        Refresh();
    }

    private static bool TryParseWeekOffset(string text, out int weeks)
    {
        weeks = 0;

        var digits = text.Length > 0 && text[0] is '-' or '+'
            ? text.AsSpan(1)
            : text.AsSpan();

        return digits.Length > 0
            && digits.IndexOfAnyExceptInRange('0', '9') < 0
            && int.TryParse(text, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out weeks);
    }
}
