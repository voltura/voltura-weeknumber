using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Platform;
using VolturaWeekNumber.Ui;
using Xunit;
using CalendarMode = VolturaWeekNumber.Features.Calendar.CalendarMode;

namespace VolturaWeekNumber.Tests;

[Collection("WPF")]
public sealed class WeekCopyUiTests(WpfTestFixture fixture)
{
    private static readonly string[] ControlNames = ["SelectedWeekCopy", "LookupWeekCopy"];
    private static readonly string[] Themes = ["light", "dark"];

    [Fact]
    public async Task TrayCopiesTodaysWeekWithoutOpeningMainWindow()
    {
        AppRuntime? runtime = null;
        Task cleanup = Task.CompletedTask;

        try
        {
            fixture.Run(() =>
            {
                Strings.Current.SetLanguage("en");

                var clipboard = new FakeClipboard();

                runtime = new AppRuntime(
                    new(Path.Combine(Path.GetTempPath(), "VolturaWeekNumber-tests", Guid.NewGuid().ToString("N")), false, true),
                    clipboard: clipboard
                );

                var today = DateTime.Today;
                var otherDate = today.AddDays(-14);

                runtime.Model.Refresh(today);

                var expected = runtime.Model.CopyText(WeekReferenceFormat.Localized);

                Assert.NotEmpty(expected);
                runtime.Model.SelectedDate = otherDate;
                Assert.NotEqual(expected, runtime.Model.CopyText(WeekReferenceFormat.Localized));
                runtime.Window.Open();
                runtime.Window.Hide();

                var tray = typeof(AppRuntime).GetField("_tray", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(runtime);
                var menu = (System.Windows.Forms.ContextMenuStrip)typeof(NativeTray)
                    .GetField("_menu", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tray)!;
                var copy = Assert.Single(menu.Items.Cast<System.Windows.Forms.ToolStripItem>(), item => item.Text == "Copy current week");

                copy.PerformClick();

                Assert.Equal(expected, clipboard.Text);
                Assert.Equal("Copied to clipboard.", runtime.Model.Status);
                Assert.Equal(otherDate, runtime.Model.SelectedDate);
                Assert.False(runtime.Window.IsVisible);
            });
        }
        finally
        {
            if (runtime is not null)
            {
                fixture.Run(() => cleanup = runtime.DisposeAsync().AsTask());
            }

            await cleanup;
        }
    }

    [Fact]
    public void BothControlsCopyEachFormatAndReportSuccessOrFailure() => fixture.Run(() =>
    {
        Strings.Current.SetLanguage("en");

        var clipboard = new FakeClipboard();
        var model = new CalendarViewModel();

        model.Apply(new AppSettings { Calendar = new(CalendarMode.Iso) });
        model.SelectedDate = new(2026, 9, 9);

        var window = new MainWindow(model, clipboard);

        try
        {
            window.Open();
            ((Expander)window.FindName("WeekLookupExpander")).IsExpanded = true;
            model.WeekLookup.YearInput = "2026";
            model.WeekLookup.WeekInput = "37";
            model.WeekLookup.Find();
            Idle(window);

            foreach (var name in ControlNames)
            {
                var control = (WeekCopyControl)window.FindName(name);

                Assert.True(control.IsVisible);

                var primary = (Button)control.FindName("CopyButton");
                var arrow = (Button)control.FindName("FormatsButton");

                Assert.Equal("Copy week reference", AutomationProperties.GetName(primary));
                Assert.Equal("Copy formats", AutomationProperties.GetName(arrow));
                primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("Week 37 · Monday, 7 September 2026 – Sunday, 13 September 2026", clipboard.Text);
                Assert.Equal("Copied to clipboard.", model.Status);
                arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(arrow.ContextMenu.IsOpen);

                Idle(window);
                Assert.Equal(10, arrow.ContextMenu.Items.Count);

                foreach (var item in arrow.ContextMenu.Items.Cast<MenuItem>())
                {
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

                    var expected = (string)item.Tag switch
                    {
                        "Iso" => "2026-W37 · 2026-09-07/2026-09-13",
                        "Short" => $"W37 · {new DateOnly(2026, 9, 7).ToString("d", WeekInput.EntryCulture)}–{new DateOnly(2026, 9, 13).ToString("d", WeekInput.EntryCulture)}",
                        "Number" => "37",
                        "Label" => "Week 37",
                        "LabelYear" => "Week 37 2026",
                        "IsoCode" => "2026-W37",
                        "Dates" => "7 September 2026 – 13 September 2026",
                        "First" => "2026-09-07",
                        "Last" => "2026-09-13",
                        _ => "Week 37 · Monday, 7 September 2026 – Sunday, 13 September 2026",
                    };

                    Assert.Equal(expected, clipboard.Text);
                }

                arrow.ContextMenu.IsOpen = false;
                clipboard.Succeeds = false;
                primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("Could not copy. Try again.", model.Status);
                clipboard.Succeeds = true;
            }

            Assert.Equal(new DateTime(2026, 9, 9), model.SelectedDate);
            Assert.Equal("37", model.WeekLookup.WeekInput);
            model.SelectedDate = null;
            model.WeekLookup.WeekInput = "";
            Idle(window);
            Assert.False(((WeekCopyControl)window.FindName("SelectedWeekCopy")).IsEnabled);
            Assert.False(((WeekCopyControl)window.FindName("LookupWeekCopy")).IsVisible);

            var writes = clipboard.Writes;

            ((Button)((WeekCopyControl)window.FindName("LookupWeekCopy")).FindName("CopyButton"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(writes, clipboard.Writes);
        }
        finally
        {
            window.Exit();
        }
    });

    [Fact]
    public void RegionalLookupsKeepMultipleRangesAndRefreshInvalidatesStaleReferences() => fixture.Run(() =>
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Strings.Current.SetLanguage("en");

            var model = new CalendarViewModel();
            var settings = new AppSettings { Calendar = new(CalendarMode.Custom, DayOfWeek.Sunday, CalendarWeekRule.FirstFullWeek) };

            model.Apply(settings);
            model.SelectedDate = new(2026, 9, 9);

            var lookup = model.WeekLookup;

            lookup.YearInput = "2021";
            lookup.WeekInput = "52";
            lookup.Find();
            Assert.True(lookup.CanCopyWeek);
            Assert.Equal(2, lookup.CopyText(WeekReferenceFormat.Short).Split(Environment.NewLine).Length);
            Assert.StartsWith("2020-W52", lookup.CopyText(WeekReferenceFormat.Iso));
            Strings.Current.SetLanguage("sv");
            model.Refresh();
            Assert.StartsWith("Vecka", model.CopyText(WeekReferenceFormat.Localized));
            Assert.StartsWith("Vecka", lookup.CopyText(WeekReferenceFormat.Localized));
            model.Apply(new AppSettings { Calendar = new(CalendarMode.Iso) });
            model.Refresh();
            Assert.False(lookup.CanCopyWeek);
            lookup.Find();
            Assert.True(lookup.CanCopyWeek);
            lookup.WeekInput = "53";
            lookup.Find();
            Assert.False(lookup.CanCopyWeek);
            Assert.Empty(lookup.CopyText(WeekReferenceFormat.Iso));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            model.Apply(new AppSettings());
            model.SelectedDate = new(1800, 1, 1);
            Assert.False(model.CanCopyWeek);
            Assert.Empty(model.CopyText(WeekReferenceFormat.Localized));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            Strings.Current.SetLanguage("en");
        }
    });

    [Fact]
    public void CopyControlsFitMinimumWidthInEveryLanguageAndTheme() => fixture.Run(() =>
    {
        var model = new CalendarViewModel();

        model.Apply(new AppSettings { Calendar = new(CalendarMode.Iso) });
        model.SelectedDate = new(2026, 9, 9);

        var window = new MainWindow(model, new FakeClipboard());

        VolturaWeekNumber.Platform.WindowWorkAreaPlacement.RequestSize(window, window.MinWidth, 850);

        try
        {
            window.Open();
            Idle(window);
            ((Expander)window.FindName("WeekLookupExpander")).IsExpanded = true;
            model.WeekLookup.YearInput = "2026";
            model.WeekLookup.WeekInput = "37";

            foreach (var theme in Themes)
            {
                ThemeManager.Apply(theme);

                foreach (var language in VolturaWeekNumber.Features.Localization.LanguageCatalog.All)
                {
                    Strings.Current.SetLanguage(language.Id);
                    window.UpdateLanguage();
                    model.Refresh();
                    model.WeekLookup.Find();
                    Idle(window);
                    Assert.InRange(window.ActualWidth, window.MinWidth - 1, window.MinWidth + 1);

                    foreach (var name in ControlNames)
                    {
                        var control = (WeekCopyControl)window.FindName(name);
                        var arrow = (Button)control.FindName("FormatsButton");
                        var right = arrow.TranslatePoint(new Point(arrow.ActualWidth, 0), control).X;

                        Assert.True(right <= control.ActualWidth + 1, $"{language.Id}: {name} overflows");
                    }
                }
            }
        }
        finally
        {
            window.Exit();
            Strings.Current.SetLanguage("en");
            ThemeManager.Apply("system");
        }
    });

    private static void Idle(MainWindow window) => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private sealed class FakeClipboard : IClipboardWriter
    {
        internal bool Succeeds { get; set; } = true;
        internal string Text { get; private set; } = "";
        internal int Writes { get; private set; }
        public bool TryWrite(string text)
        {
            Writes++;

            if (Succeeds)
            {
                Text = text;
            }

            return Succeeds;
        }
    }
}
