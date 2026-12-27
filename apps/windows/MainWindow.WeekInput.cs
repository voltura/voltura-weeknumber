using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Ui;

namespace VolturaWeekNumber;

public partial class MainWindow
{
    private bool _committing;
    private DatePicker? _invalidPicker;
    private string? _pickerError;
    private CalendarViewModel CalendarModel => (CalendarViewModel)DataContext;
    private DatePickerTextBox? DateEditor => DateInput.Template?.FindName("PART_TextBox", DateInput) as DatePickerTextBox;

    private void SummarySizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (SelectedWeekCopy is null)
        {
            return;
        }

        var compact = args.NewSize.Width < 625;

        Grid.SetRow(SelectedWeekCopy, compact
            ? 1
            : 0);
        Grid.SetColumn(SelectedWeekCopy, compact
            ? 0
            : 2);
        Grid.SetColumnSpan(SelectedWeekCopy, compact
            ? 3
            : 1);
        SelectedWeekCopy.Margin = compact
            ? new Thickness(0, 12, 0, 0)
            : new Thickness(10, 0, 0, 0);
    }

    private void DateEdited(object sender, TextChangedEventArgs args)
    {
        if (!_committing && DateEditor is { IsKeyboardFocused: true } editor)
        {
            CalendarModel.SetEditing(editor.Text != DateInput.SelectedDate?.ToString("d", WeekInput.EntryCulture));
        }
    }

    private static void InvalidDate(object? sender, DatePickerDateValidationErrorEventArgs args)
    {
        args.ThrowException = false;

        if (sender is not DatePicker picker || Window.GetWindow(picker) is not MainWindow owner || owner._committing)
        {
            return;
        }

        // WPF otherwise restores the old date on invalid input. Clear both the result
        // and the editor so that a previous week cannot be copied by accident.

        if (picker == owner.DateInput)
        {
            owner.ResolveText(args.Text);
        }
        else
        {
            picker.SetCurrentValue(DatePicker.SelectedDateProperty, null);
            owner._invalidPicker = picker;
            owner._pickerError = $"{Strings.Current["ChooseDate"]} · {WeekInput.EntryCulture.DateTimeFormat.ShortDatePattern}";
            owner.CalendarModel.Status = owner._pickerError;
        }
    }

    private static void DateCorrected(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is DatePicker { SelectedDate: not null } picker
            && Window.GetWindow(picker) is MainWindow owner && owner._invalidPicker == picker)
        {
            owner.ClearPickerError();
        }
    }

    private void ClearPickerError()
    {
        if (_pickerError is not null && CalendarModel.Status == _pickerError)
        {
            CalendarModel.Status = "";
        }

        _invalidPicker = null;
        _pickerError = null;
    }

    private void CommitOnBlur(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (!_committing && args.OldFocus == DateEditor && !DateInput.IsDropDownOpen
            && DateEditor is { } editor && editor.Text != DateInput.SelectedDate?.ToString("d", WeekInput.EntryCulture))
        {
            ResolveText(editor.Text);
        }
    }

    internal void ResolveText(string text)
    {
        if (_committing)
        {
            return;
        }

        if (DateInput.SelectedDate is { } selected && text == selected.ToString("d", WeekInput.EntryCulture))
        {
            CalendarModel.SetEditing(false);

            return;
        }

        _committing = true;

        try
        {
            var model = CalendarModel;
            WeekInput? input;

            try
            {
                input = WeekInput.Parse(text, DateOnly.FromDateTime(DateTime.Today), model.Options, CultureInfo.CurrentCulture);
            }
            catch (ArgumentOutOfRangeException)
            {
                input = null;
            }

            model.ResolveInput(input);
            DateInput.SetCurrentValue(DatePicker.TextProperty, model.SelectedDate?.ToString("d", WeekInput.EntryCulture) ?? "");

            if (input is { AmbiguousYear: { } year, AmbiguousWeek: { } week })
            {
                WeekLookupExpander.IsExpanded = true;
                model.WeekLookup.YearInput = year.ToString(CultureInfo.InvariantCulture);
                model.WeekLookup.WeekInput = week.ToString(CultureInfo.InvariantCulture);
                FindWeek();
                FindWeekButton.Focus();
            }
            else
            {
                WeekScroll.ScrollToTop();
            }
        }
        finally
        {
            _committing = false;
        }
    }

    private void WindowKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Handled || DateInput.IsDropDownOpen || Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true })
        {
            return;
        }

        if (args.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (Tabs.SelectedIndex == (int)MainPage.WeekNumber || Tabs.SelectedIndex == (int)MainPage.Calendar)
            {
                Close();
                args.Handled = true;
            }

            return;
        }

        if (Tabs.SelectedIndex != (int)MainPage.WeekNumber)
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.L)
        {
            DateEditor?.Focus();
            DateEditor?.SelectAll();
            args.Handled = true;
        }
        else if (args.Key == Key.Enter && DateEditor is { IsKeyboardFocused: true } editor)
        {
            ResolveText(editor.Text);
            editor.Select(0, 0);
            args.Handled = true;
        }
        else if (args.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control
            && Keyboard.FocusedElement is not TextBox { SelectionLength: > 0 })
        {
            var model = CalendarModel;

            CopyWeek(WeekLookupExpander.IsKeyboardFocusWithin
                ? model.WeekLookup.CopyText(WeekReferenceFormat.Localized)
                : model.CopyText(WeekReferenceFormat.Localized));
            args.Handled = true;
        }
    }
}
