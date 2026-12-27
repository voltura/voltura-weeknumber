using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Ui;
using Xunit;

namespace VolturaWeekNumber.Tests;

[Collection("WPF")]
public sealed class DateLookupEditingTests(WpfTestFixture fixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearingADateClearsTheBoundNumberAndCannotRestoreAnOldDay(bool julian) => fixture.Run(() =>
    {
        var model = new DateLookupViewModel(julian) { SelectedDate = new(2024, 12, 31) };

        var (year, number) = Inputs(model);

        model.SelectedDate = null;
        Idle();
        Assert.Equal("—", model.Result);
        Assert.Empty(number.Text);
        Assert.Empty(model.NumberInput);
        Blur(number, year);
        Assert.Empty(number.Text);
        model.Convert();
        Assert.Null(model.SelectedDate);
        Assert.NotEmpty(model.Error);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DraftForTomorrowSurvivesWhenTodayCatchesUp(bool julian) => fixture.Run(() =>
    {
        var model = new DateLookupViewModel(julian);
        var date = new DateTime(2026, 3, 10);

        model.Refresh(date);

        var (_, number) = Inputs(model);

        var draft = julian
            ? DateLookup.ToJulianDay(DateOnly.FromDateTime(date.AddDays(1))).ToString(CultureInfo.InvariantCulture)
            : date.AddDays(1).DayOfYear.ToString("D3", CultureInfo.InvariantCulture);

        number.SetCurrentValue(TextBox.TextProperty, draft);
        model.Refresh(date.AddDays(1));
        model.Refresh(date.AddDays(2));
        Idle();
        Assert.Equal(draft, number.Text);
        Assert.Equal(draft, model.NumberInput);
        model.Convert();
        Assert.Equal(date.AddDays(1), model.SelectedDate);
    });

    [Fact]
    public void EditingARejectedJulianDayClearsTheOldError() => fixture.Run(() =>
    {
        var model = new DateLookupViewModel(true);

        var (_, number) = Inputs(model);

        number.SetCurrentValue(TextBox.TextProperty, "12");
        model.Convert();
        Idle();
        Assert.NotEmpty(model.Error);

        var changes = new List<string?>();

        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        number.SetCurrentValue(TextBox.TextProperty, "2451545");
        Assert.Empty(model.Error);
        Assert.Contains(nameof(model.Error), changes);
    });

    [Theory]
    [InlineData(false, "YearInput", "02026")]
    [InlineData(false, "NumberInput", "00000000365")]
    [InlineData(true, "NumberInput", "00024515456")]
    public void PasteCannotTruncateToADifferentValidValue(bool julian, string name, string text) => fixture.Run(() =>
    {
        var model = new DateLookupViewModel(julian);

        var (year, number) = Inputs(model);

        var input = name == "YearInput"
            ? year
            : number;

        input.SelectAll();

        var paste = new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, text), false, DataFormats.UnicodeText);

        input.RaiseEvent(paste);
        Assert.True(paste.CommandCancelled);
    });

    [Fact]
    public void TypingAnotherLeapYearDoesNotLoseDay366OnTheFirstDigit() => fixture.Run(() =>
    {
        var model = new DateLookupViewModel(false) { SelectedDate = new(2024, 12, 31) };

        var (year, number) = Inputs(model);

        for (var length = 1; length <= 4; length++)
        {
            year.SetCurrentValue(TextBox.TextProperty, "2028"[..length]);
        }

        Blur(year, number);
        Assert.Equal("366", number.Text);
        Assert.Equal("366", model.NumberInput);
        model.Convert();
        Assert.Equal(new DateTime(2028, 12, 31), model.SelectedDate);

        year.SetCurrentValue(TextBox.TextProperty, "101");
        Blur(year, number);
        Assert.Equal("365", number.Text);
        Assert.Equal("365", model.NumberInput);
    });

    private static (TextBox Year, TextBox Number) Inputs(DateLookupViewModel model)
    {
        var page = new DateLookupPage { DataContext = model };

        page.Measure(new Size(720, 640));
        Idle();

        return (Assert.IsType<TextBox>(page.FindName("YearInput")), Assert.IsType<TextBox>(page.FindName("NumberInput")));
    }

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Blur(TextBox from, TextBox to) =>
        from.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, from, to)
        {
            RoutedEvent = Keyboard.LostKeyboardFocusEvent,
        });
}
