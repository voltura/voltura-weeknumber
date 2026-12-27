using System.Globalization;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Platform;
using VolturaWeekNumber.Ui;
using Xunit;
using CalendarMode = VolturaWeekNumber.Features.Calendar.CalendarMode;

namespace VolturaWeekNumber.Tests;

[Collection("WPF")]
public sealed class TrayRefreshTests(WpfTestFixture fixture)
{
    [Fact]
    public void FollowingTodayAdvancesAtMonthEndWhileBrowsingStaysPut() => fixture.Run(() =>
    {
        var model = new TrayCalendarViewModel();
        var options = new CalendarOptions(CalendarMode.Iso);

        model.Refresh(options, new(2026, 12, 31));
        model.Today();
        model.Refresh(options, new(2027, 1, 1));
        Assert.Equal(new DateOnly(2027, 1, 1), model.Anchor);
        model.Move(1);
        model.Refresh(options, new(2027, 3, 1));
        Assert.Equal(new DateOnly(2027, 2, 1), model.Anchor);
        model.Today();
        model.ZoomOut();
        model.Refresh(options, new(2028, 1, 1));
        Assert.Equal(TrayCalendarView.Year, model.View);
        Assert.Equal(2027, model.Anchor.Year);
    });

    [Fact]
    public void AnExplicitDaySelectionKeepsAPinnedMonthAcrossMidnight() => WithTray(window =>
    {
        window.SelectEventDate(new(2026, 9, 14));
        window.Model.Refresh(new(CalendarMode.Iso), new(2026, 10, 1));
        Assert.Equal(new DateOnly(2026, 9, 1), window.Model.Anchor);
        Assert.Equal(new DateOnly(2026, 9, 14), window.SelectedDate);
        window.TodayButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        window.Model.Refresh(new(CalendarMode.Iso), new(2026, 11, 1));
        Assert.Equal(new DateOnly(2026, 11, 1), window.SelectedDate);
    });

    [Fact]
    public void AVisiblePinnedCalendarFollowsTheDisplayLanguage() => WithTray(window =>
    {
        Strings.Current.SetLanguage("sv");
        window.Model.Refresh(new(CalendarMode.Iso), new(2026, 9, 14));
        Idle();
        Assert.Equal(Strings.Current.Culture.IetfLanguageTag, window.Language.IetfLanguageTag,
            ignoreCase: true);
        Assert.Equal("september 2026", window.Model.Heading);
    });

    [Fact]
    public void UnavailableMonthDoesNotOfferExport() => WithTray(window =>
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            window.Model.Refresh(new(), new(1800, 1, 1));
            window.Model.Today();
            Idle();
            Assert.False(window.Model.Month.HasPeriod);
            Assert.False(window.ExportButton.IsEnabled);
            window.Model.Refresh(new(CalendarMode.Iso), new(1800, 1, 1));
            Idle();
            Assert.True(window.ExportButton.IsEnabled);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    });

    [Fact]
    public void TinyWorkAreasKeepTheFooterActionsSeparateAndInsideTheWindow() => WithTray(window =>
    {
        window.Width = 320;
        window.Height = 300;
        Idle();

        var open = Bounds(window.OpenMainButton, window);
        var manage = Bounds(window.CalendarsButton, window);
        var today = Bounds(window.TodayButton, window);

        Assert.True(open.Right <= manage.Left, $"{open} overlaps {manage}");
        Assert.True(today.Right <= window.ActualWidth + 1);
        Assert.True(today.Bottom <= window.ActualHeight + 1);
        Assert.True(Bounds(window.MonthWeeks, window).Bottom <= today.Top + 1);
    });

    [Fact]
    public void EventPlacementUsesTheSideWithMoreRoomWhenNeitherSideFits()
    {
        var bounds = TrayCalendarPlacement.CalculateEventBounds(new(0, 0, 1000, 600), new(215, 72, 440, 456), 360, 456, 8);

        Assert.Equal(640, bounds.X);
        Assert.Equal(72, bounds.Y);
    }

    [Fact]
    public async Task AClickBeforeTheFirstQueryReturnsOpensTheChosenDaysEvents()
    {
        var root = Directory.CreateTempSubdirectory("WeekNumber-query-");
        var selected = new DateOnly(2026, 9, 14);
        TrayCalendarWindow? window = null;
        Task pending = Task.CompletedTask;

        try
        {
            await using var store = new ImportedCalendarStore(root.FullName);

            await store.ImportContentAsync(CalendarImportTests.Calendar(CalendarImportTests.Meeting), "team.ics");
            fixture.Run(() =>
            {
                window = new TrayCalendarWindow();
                window.SetImportStore(store);
                window.Model.Refresh(new(CalendarMode.Iso), selected);
                window.CalendarPin.IsChecked = true;
                window.Open(new(700, 800, 20, 20));
                window.SelectEventDate(selected);
                pending = window.EventRefresh;
            });
            await pending;
            fixture.Run(() =>
            {
                var details = Assert.Single(window!.OwnedWindows.OfType<CalendarEventsWindow>());

                Assert.True(details.IsVisible);
                Assert.Equal(selected, details.Date);
                window.SelectEventDate(selected);
                Assert.False(details.IsVisible);
            });
        }
        finally
        {
            fixture.Run(() => window?.Exit());
            root.Delete(true);
        }
    }

    private void WithTray(Action<TrayCalendarWindow> run) => fixture.Run(() =>
    {
        Strings.Current.SetLanguage("en");

        var window = new TrayCalendarWindow();

        try
        {
            window.Model.Refresh(new(CalendarMode.Iso), new(2026, 9, 14));
            window.CalendarPin.IsChecked = true;
            window.Open(new(700, 800, 20, 20));
            Idle();
            run(window);
        }
        finally
        {
            window.Exit();
            Strings.Current.SetLanguage("en");
        }
    });

    private static Rect Bounds(FrameworkElement element, Window window) =>
        element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}
