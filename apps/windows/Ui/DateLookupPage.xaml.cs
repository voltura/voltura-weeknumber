using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VolturaWeekNumber.Ui;

public partial class DateLookupPage : UserControl
{
    private string _lastYear = "1";
    private string _lastNumber = "1";
    private bool _updating;

    public DateLookupPage() => InitializeComponent();

    private static bool ContainsOnlyDigits(string text) =>
        text.All(character => character is >= '0' and <= '9');

    private bool ValidInput(TextBox input, string text)
    {
        if (text.Length > input.MaxLength || !ContainsOnlyDigits(text))
        {
            return false;
        }

        if (DataContext is not DateLookupViewModel { ShowYear: true })
        {
            return true;
        }

        if (text.Length == 0)
        {
            return true; // Allow clearing a field while replacing its value.
        }

        var maximum = input == YearInput
            ? 9999
            : MaximumDay();

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && value >= 1
            && value <= maximum;
    }

    private int MaximumDay() =>
        int.TryParse((DataContext as DateLookupViewModel)?.YearInput, out var year) && year is >= 1 and <= 9999 && DateTime.IsLeapYear(year)
            ? 366
            : 365;

    private bool ValidInsertion(TextBox input, string text) =>
        ValidInput(
            input,
            input
                .Text.Remove(input.SelectionStart, input.SelectionLength)
                .Insert(input.SelectionStart, text)
        );

    private void NumberTextInput(object sender, TextCompositionEventArgs args) =>
        args.Handled = !ValidInsertion((TextBox)sender, args.Text);

    private void NumberKeyDown(object sender, KeyEventArgs args)
    {
        // WPF handles Space as a key command instead of text input.

        if (args.Key == Key.Space)
        {
            args.Handled = true;
        }
    }

    private void NumberPasting(object sender, DataObjectPastingEventArgs args)
    {
        if (
            args.DataObject.GetData(DataFormats.UnicodeText) is not string text
            || !ValidInsertion((TextBox)sender, text)
        )
        {
            args.CancelCommand();
        }
    }

    private void OrdinalTextChanged(object sender, TextChangedEventArgs args)
    {
        if (_updating || DataContext is not DateLookupViewModel { ShowYear: true } model)
        {
            return;
        }

        var input = (TextBox)sender;

        _updating = true;

        try
        {
            if (!ValidInput(input, input.Text))
            {
                var caret = input.CaretIndex;

                input.SetCurrentValue(
                    TextBox.TextProperty,
                    input == YearInput
                        ? _lastYear
                        : _lastNumber
                );
                input.CaretIndex = Math.Min(caret, input.Text.Length);
            }

            if (input.Text.Length == 0)
            {
                return;
            }

            if (input == YearInput)
            {
                _lastYear = input.Text;

                // A year prefix like 2 or 202 is not the final leap-year choice.

                if (input.Text.Length == input.MaxLength)
                {
                    ClampDay(model);
                }
            }
            else
            {
                _lastNumber = input.Text;
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void ClampDay(DateLookupViewModel model)
    {
        // The other control may still show the previous date during a binding refresh.
        if (NumberInput is not null && int.TryParse(model.NumberInput, out var day) && day > MaximumDay())
        {
            _lastNumber = MaximumDay().ToString(CultureInfo.InvariantCulture);
            NumberInput.SetCurrentValue(TextBox.TextProperty, _lastNumber);
        }
    }

    private void OrdinalLostFocus(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (DataContext is not DateLookupViewModel { ShowYear: true } model || sender is not TextBox input)
        {
            return;
        }

        if (input.Text.Length == 0 && (input == YearInput || model.SelectedDate.HasValue))
        {
            input.SetCurrentValue(
                TextBox.TextProperty,
                input == YearInput
                    ? _lastYear
                    : _lastNumber
            );
        }

        if (input == YearInput)
        {
            ClampDay(model);
        }
    }

    private void TodayClick(object sender, RoutedEventArgs args) =>
        ((DateLookupViewModel)DataContext).Today();

    private void ConvertClick(object sender, RoutedEventArgs args) =>
        ((DateLookupViewModel)DataContext).Convert();
}
