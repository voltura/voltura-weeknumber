using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Ui;
using Xunit;
using CalendarMode = VolturaWeekNumber.Features.Calendar.CalendarMode;

namespace VolturaWeekNumber.Tests;

[Collection("WPF")]
public sealed class MainWindowRegressionTests(WpfTestFixture fixture)
{
    [Fact]
    public void ReverseLookupNeverTruncatesPastedYearsOrWeeks() => WithWindow((window, _) =>
    {
        window.WeekLookupExpander.IsExpanded = true;

        static void Check(TextBox input, string text, bool rejected)
        {
            input.SelectAll();

            var paste = new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, text), false,
                DataFormats.UnicodeText);

            input.RaiseEvent(paste);
            Assert.Equal(rejected, paste.CommandCancelled);
        }

        Check(window.WeekYearInput, "02026", true);
        Check(window.WeekNumberInput, "053", true);
        Check(window.WeekYearInput, "0001", false);
        Check(window.WeekNumberInput, "05", false);
    });

    [Fact]
    public void WeekEntryErrorsFollowDisplayLanguageAndRegionalFormatChanges() => WithWindow((window, model) =>
    {
        window.ResolveText("W57");
        Assert.NotEmpty(model.InputError);
        Strings.Current.SetLanguage("sv");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
        model.Refresh();
        window.UpdateLanguage();
        Idle();

        Assert.Equal(string.Format(Strings.Current.Culture, Strings.Current["InvalidDateOrWeek"],
            WeekInput.EntryCulture.DateTimeFormat.ShortDatePattern), model.InputError);
    });

    [Fact]
    public void AuxiliaryPickerErrorClearsWhenCorrectedWithoutClearingUnrelatedStatus() => WithWindow((window, model) =>
    {
        window.Open(MainPage.DateSpan);
        Idle();

        var picker = window.DateSpanPage.FirstDateInput;

        picker.Text = "not a date";
        Idle();
        Assert.Null(picker.SelectedDate);
        Assert.NotEmpty(model.Status);
        picker.Text = "6/28/2027";
        Idle();
        Assert.Equal(new DateTime(2027, 6, 28), picker.SelectedDate);
        Assert.Empty(model.Status);
        model.Status = Strings.Current["SettingsRecovery"];
        picker.Text = "6/29/2027";
        Idle();
        Assert.Equal(Strings.Current["SettingsRecovery"], model.Status);
    });

    [Fact]
    public void WeekSummaryIncludesRegionalNewYearWithinGregorianMonth() => fixture.Run(() =>
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            var region = (CultureInfo)CultureInfo.GetCultureInfo("he-IL").Clone();

            region.DateTimeFormat.Calendar = new HebrewCalendar();
            CultureInfo.CurrentCulture = region;

            var model = new CalendarViewModel();
            var options = new CalendarOptions(CalendarMode.Custom, DayOfWeek.Sunday, CalendarWeekRule.FirstDay);
            var newYear = new DateOnly(2022, 9, 26);
            var row = Assert.Single(CalendarPeriod.Weeks(newYear, newYear, options, region));

            Assert.Equal(2, row.Numbers.Count);
            model.Apply(new AppSettings { Calendar = options });
            model.SelectedDate = newYear.ToDateTime(TimeOnly.MinValue);
            Assert.Equal(string.Join(" / ", row.Numbers.Select(number => Strings.Current.WeekNumber(number))), model.WeekYearText);
            Assert.True(model.CanCopyWeek);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    });

    [Fact]
    public void UsingTodayDoesNotLeaveAStaleCopyConfirmation() => WithWindow((window, model) =>
    {
        window.ResolveText("2000-W17");
        window.CopyWeek(model.CopyText(WeekReferenceFormat.IsoCode));
        Assert.Equal(Strings.Current["Copied"], model.Status);
        model.Today();
        Assert.Empty(model.Status);
        model.Status = Strings.Current["SettingsRecovery"];
        model.NextWeek();
        Assert.Equal(Strings.Current["SettingsRecovery"], model.Status);
    });

    [Theory]
    [InlineData("+0")]
    [InlineData("-00")]
    public void SignedZeroInTheMainEntryResumesFollowingToday(string input) => WithWindow((window, model) =>
    {
        window.ResolveText("2000-W17");
        window.ResolveText(input);
        Assert.Equal(DateTime.Today, model.SelectedDate);

        var tomorrow = DateTime.Today.AddDays(1);

        model.Refresh(tomorrow);
        Assert.Equal(tomorrow, model.SelectedDate);
    });

    [Fact]
    public void EditingAtMidnightDoesNotLosePendingInput() => WithWindow((window, model) =>
    {
        var editor = Assert.IsAssignableFrom<TextBox>(window.DateInput.Template.FindName("PART_TextBox", window.DateInput));

        editor.Focus();
        editor.Text = "2030-W";
        Assert.False(model.CanCopyWeek);
        model.Refresh(DateTime.Today.AddDays(1));
        Idle();
        Assert.Equal("2030-W", editor.Text);
        Assert.False(model.CanCopyWeek);
    });

    [Fact]
    public void BusyStateBeforeFirstShowAlsoDisablesTheHeaderPin() => fixture.Run(() =>
    {
        var window = new MainWindow(new CalendarViewModel());

        try
        {
            window.SetActionsBusy(true);
            window.Open();
            Idle();

            var pin = Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(
                window.Tabs.Template.FindName("HeaderPinToggle", window.Tabs));

            Assert.False(pin.IsEnabled);
            window.SetActionsBusy(false);
            Assert.True(pin.IsEnabled);
        }
        finally
        {
            window.Exit();
        }
    });

    private void WithWindow(Action<MainWindow, CalendarViewModel> action) => fixture.Run(() =>
    {
        var previous = CultureInfo.CurrentCulture;

        Strings.Current.SetLanguage("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        var model = new CalendarViewModel();
        var window = new MainWindow(model, new TestClipboard());

        try
        {
            model.Refresh();
            window.Open();
            Idle();
            action(window, model);
        }
        finally
        {
            window.Exit();
            CultureInfo.CurrentCulture = previous;
            Strings.Current.SetLanguage("en");
        }
    });

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private sealed class TestClipboard : Platform.IClipboardWriter
    {
        public bool TryWrite(string text) => true;
    }
}
