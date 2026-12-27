using System.Globalization;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Ui;
using Xunit;

namespace VolturaWeekNumber.Tests;

[Collection("WPF")]
public sealed class ReverseWeekLookupTests(WpfTestFixture fixture)
{
    [Fact]
    public void IsoCopyOfASplitWeekUsesADateWithTheRequestedNumber() => fixture.Run(() =>
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

            var lookup = new WeekLookupViewModel { YearInput = "2026", WeekInput = "1" };

            lookup.Apply(new(CalendarMode.Custom, DayOfWeek.Sunday, CalendarWeekRule.FirstDay));
            lookup.Find();

            // Sunday 28 December belongs to regional week 53, not the week 1 portion.
            Assert.Equal("2026-W01", lookup.CopyText(WeekReferenceFormat.IsoCode));
            Assert.Equal("2025-12-28", lookup.CopyText(WeekReferenceFormat.First));
            Assert.Equal("2026-01-03", lookup.CopyText(WeekReferenceFormat.Last));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    });

    [Fact]
    public void ModifiedWeekDoesNotStartFollowingTodayWhenThatWeekArrives() => fixture.Run(() =>
    {
        var lookup = new WeekLookupViewModel();

        lookup.Apply(new(CalendarMode.Iso));
        lookup.Refresh(new(2026, 3, 16));
        lookup.WeekInput = "13";
        lookup.Find();
        lookup.Refresh(new(2026, 3, 23));
        lookup.Refresh(new(2026, 3, 30));

        Assert.Equal("13", lookup.WeekInput);
        Assert.Equal("2026-W13", lookup.CopyText(WeekReferenceFormat.IsoCode));
    });

    [Fact]
    public void OpenLookupDefaultsAdvanceAcrossTheNewIsoYear() => fixture.Run(() =>
    {
        var model = new CalendarViewModel();
        var lastDay = new DateTime(2027, 1, 3);

        model.Apply(new AppSettings { Calendar = new(CalendarMode.Iso) });
        model.Refresh(lastDay);
        Assert.Empty(model.WeekLookup.YearInput);
        model.WeekLookup.Refresh(lastDay);
        Assert.Equal("2026", model.WeekLookup.YearInput);
        Assert.Equal("53", model.WeekLookup.WeekInput);
        model.Refresh(lastDay.AddDays(1));

        Assert.Equal("2027", model.WeekLookup.YearInput);
        Assert.Equal("1", model.WeekLookup.WeekInput);
    });

    [Fact]
    public void ChangedWindowsRulesInvalidateCopiesOfOldResults() => fixture.Run(() =>
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

            var lookup = new WeekLookupViewModel();
            var today = new DateTime(2026, 1, 1);

            lookup.Refresh(today);
            lookup.WeekInput = "37";
            lookup.Find();
            Assert.Equal("2026-09-06", lookup.CopyText(WeekReferenceFormat.First));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            lookup.Refresh(today);
            Assert.False(lookup.CanCopyWeek);
            Assert.Empty(lookup.ResultText);
            lookup.Find();
            Assert.Equal("2026-09-07", lookup.CopyText(WeekReferenceFormat.First));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    });

    [Fact]
    public void UnrelatedPreferenceChangesPreserveTheUsersLookup() => fixture.Run(() =>
    {
        var model = new CalendarViewModel();
        var settings = new AppSettings { Calendar = new(CalendarMode.Iso) };

        model.Apply(settings);
        model.WeekLookup.YearInput = "2026";
        model.WeekLookup.WeekInput = "37";
        model.WeekLookup.Find();
        model.Apply(settings with { Theme = "dark" });
        model.Refresh();

        Assert.Equal("2026-W37", model.WeekLookup.CopyText(WeekReferenceFormat.IsoCode));
    });

    [Fact]
    public void RefreshLocalizesVisibleDatesAndErrorsWithoutRepeatingTheSearch() => fixture.Run(() =>
    {
        try
        {
            Strings.Current.SetLanguage("en");

            var model = new CalendarViewModel();

            model.Apply(new AppSettings { Calendar = new(CalendarMode.Iso) });
            model.WeekLookup.YearInput = "2026";
            model.WeekLookup.WeekInput = "37";
            model.WeekLookup.Find();
            Assert.Contains("Monday", model.WeekLookup.ResultText, StringComparison.Ordinal);

            var changed = new List<string?>();

            model.WeekLookup.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
            Strings.Current.SetLanguage("sv");
            model.Refresh();
            Assert.Contains("måndag", model.WeekLookup.ResultText, StringComparison.Ordinal);
            Assert.Contains(nameof(WeekLookupViewModel.ResultText), changed);
            model.WeekLookup.WeekInput = "56";
            model.WeekLookup.Find();
            Assert.Equal(Strings.Current["InvalidWeekLookup"], model.WeekLookup.ErrorText);
            changed.Clear();
            Strings.Current.SetLanguage("en");
            model.Refresh();
            Assert.Equal(Strings.Current["InvalidWeekLookup"], model.WeekLookup.ErrorText);
            Assert.Contains(nameof(WeekLookupViewModel.ErrorText), changed);
        }
        finally
        {
            Strings.Current.SetLanguage("en");
        }
    });

    [Fact]
    public void UnsupportedTodayClearsAutomaticDefaultsAndRecovers() => fixture.Run(() =>
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");

            var lookup = new WeekLookupViewModel();

            lookup.Refresh(new(2077, 11, 16));
            lookup.Find();
            Assert.True(lookup.CanCopyWeek);
            lookup.Refresh(new(2077, 11, 17));
            Assert.Empty(lookup.WeekInput);
            Assert.Empty(lookup.YearInput);
            Assert.False(lookup.CanCopyWeek);
            lookup.Refresh(new(2077, 11, 16));
            Assert.NotEmpty(lookup.WeekInput);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    });
}
