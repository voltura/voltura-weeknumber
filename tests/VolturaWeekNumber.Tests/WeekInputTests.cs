using System.Globalization;
using System.Windows.Automation;
using System.Windows.Threading;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Ui;
using Xunit;

namespace VolturaWeekNumber.Tests;

public sealed class WeekInputTests
{
    [Theory]
    [InlineData("2027-W03", "2027-01-18", true)]
    [InlineData("2026-W53", "2026-12-28", true)]
    [InlineData("v. 12 2027", "2027-03-22", false)]
    [InlineData("W52", "2026-12-21", false)]
    [InlineData("+6", "2027-02-02", false)]
    [InlineData("-1", "2026-12-15", false)]
    [InlineData("2027-02-18", "2027-02-18", false)]
    [InlineData("03/04/2027", "2027-03-04", false)]
    public void ParseCommonInputs(string input, string expected, bool iso)
    {
        var result = WeekInput.Parse(input, new(2026, 12, 22), new(CalendarMode.Iso), CultureInfo.GetCultureInfo("en-US"));

        Assert.NotNull(result);
        Assert.Equal(expected, result.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Assert.Equal(iso, result.Iso);
    }

    [Theory]
    [InlineData("2027-W53")]
    [InlineData("0000-W01")]
    [InlineData("2027-02-29")]
    [InlineData("W0")]
    [InlineData("v. 57")]
    [InlineData("31/02/2027")]
    [InlineData("+2147483647")]
    [InlineData("-99999999999")]
    public void RejectsInvalidInputs(string input) =>
        Assert.Null(WeekInput.Parse(input, new(2026, 12, 22), new(CalendarMode.Iso), CultureInfo.GetCultureInfo("en-GB")));

    [Fact]
    public void DatesAndReverseLookupsAgreeWithIndependentThursdayRuleAcrossFourCenturies()
    {
        var iso = new CalendarOptions(CalendarMode.Iso);
        var region = CultureInfo.InvariantCulture;
        var seen = new Dictionary<(int Year, int Number), WeekRange>();
        var end = new DateOnly(2400, 1, 1);

        for (var date = new DateOnly(2000, 1, 1); date < end; date = date.AddDays(1))
        {
            var monday = date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
            var thursday = monday.AddDays(3);
            var expected = (thursday.DayOfYear - 1) / 7 + 1;
            var actual = WeekCalculator.Calculate(date, iso, region);

            Assert.Equal(thursday.Year, actual.IsoYear);
            Assert.Equal(expected, actual.Number);
            Assert.Equal(monday, actual.WeekStart);
            seen.TryAdd((thursday.Year, expected), new(monday, monday.AddDays(6)));
        }

        for (var year = 2000; year < 2400; year++)
        {
            for (var week = 1; week <= 53; week++)
            {
                var result = WeekCalculator.FindRanges(year, week, iso, region);

                if (seen.TryGetValue((year, week), out var expected))
                {
                    Assert.Equal(expected, Assert.Single(result));
                }
                else
                {
                    Assert.Empty(result);
                }
            }
        }
    }

    [Fact]
    public void ClippedFirstWeekEndsBeforeNextSunday()
    {
        var options = new CalendarOptions(CalendarMode.Custom, DayOfWeek.Sunday, CalendarWeekRule.FirstDay);
        var expected = new WeekRange(DateOnly.MinValue, new(1, 1, 6));

        Assert.Equal(expected, Assert.Single(WeekCalculator.FindRanges(1, 1, options, CultureInfo.InvariantCulture)));
        Assert.Equal(expected, WeekCalculator.Range(DateOnly.MinValue, options, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void RegionalAmbiguityReturnsBothPeriodsForReview()
    {
        var options = new CalendarOptions(CalendarMode.Custom, DayOfWeek.Sunday, CalendarWeekRule.FirstFullWeek);
        var result = WeekInput.Parse("W52", new(2026, 1, 1), options, CultureInfo.InvariantCulture);

        Assert.Equal(2026, result?.AmbiguousYear);
        Assert.Equal(52, result?.AmbiguousWeek);
    }
}

[Collection("WPF")]
public sealed class WeekInputUiTests(WpfTestFixture fixture)
{
    [Theory]
    [InlineData("0001-W01")]
    [InlineData("1800-W01")]
    [InlineData("9999-W52")]
    public void GregorianDatesWorkBeyondRegionalCalendarBounds(string input) =>
        fixture.Run(() =>
        {
            var previous = CultureInfo.CurrentCulture;

            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");

                var model = new CalendarViewModel();

                model.Apply(new AppSettings { Calendar = new(CalendarMode.Iso) });
                model.Refresh();

                var window = new MainWindow(model);

                try
                {
                    window.Open();
                    window.ResolveText(input);
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Assert.Equal(input, model.CopyText(WeekReferenceFormat.IsoCode));
                    Assert.NotEmpty(model.CopyText(WeekReferenceFormat.Short));
                    Assert.Equal(model.SelectedDate?.ToString("d", WeekInput.EntryCulture), window.DateInput.Text);
                }
                finally
                {
                    window.Exit();
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        });

    [Fact]
    public void InvalidPickerInputClearsResultsAndIsoInputOverridesRegionalModeOnlyUntilReselected() =>
        fixture.Run(() =>
        {
            var previous = CultureInfo.CurrentCulture;

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Strings.Current.SetLanguage("en");

            var model = new CalendarViewModel();

            model.Apply(new AppSettings());
            model.Refresh();

            var window = new MainWindow(model);

            try
            {
                window.Open();

                void Layout() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

                Layout();
                window.DateInput.Text = "03/04/2027";
                Layout();
                Assert.Equal(new DateTime(2027, 3, 4), model.SelectedDate);
                Assert.True(model.CanCopyWeek);
                window.DateInput.Text = "31/02/2027";
                Layout();
                Assert.False(model.CanCopyWeek);
                Assert.NotEmpty(model.InputError);
                Assert.Empty(model.CopyText(WeekReferenceFormat.Localized));
                Assert.Equal("Year", AutomationProperties.GetName(window.WeekYearInput));
                Assert.Equal("Week", AutomationProperties.GetName(window.WeekNumberInput));

                window.ResolveText("2026-W53");
                Layout();
                Assert.True(model.CanCopyWeek);
                Assert.Equal("2026-W53", model.CopyText(WeekReferenceFormat.IsoCode));
                Assert.Equal("2026-12-28", model.CopyText(WeekReferenceFormat.First));
                Assert.Equal("2027-01-03", model.CopyText(WeekReferenceFormat.Last));
                Assert.Contains("ISO", model.ConventionText, StringComparison.Ordinal);
                Assert.Equal(DayOfWeek.Monday, window.DateInput.FirstDayOfWeek);
                model.SetEditing(true);
                Assert.False(model.CanCopyWeek);
                window.ResolveText(window.DateInput.Text);
                Assert.True(model.CanCopyWeek);
                Assert.Contains("ISO", model.ConventionText, StringComparison.Ordinal);
                Assert.Equal("W53 · 12/28/2026–1/3/2027", model.CopyText(WeekReferenceFormat.Short));
                model.Today();
                Layout();
                Assert.Equal(DayOfWeek.Sunday, window.DateInput.FirstDayOfWeek);
                Assert.Contains("Sunday", model.ConventionText, StringComparison.Ordinal);
            }
            finally
            {
                window.Exit();
                CultureInfo.CurrentCulture = previous;
            }
        });
}
