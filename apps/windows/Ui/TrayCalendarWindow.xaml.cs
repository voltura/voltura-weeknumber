using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using VolturaWeekNumber.Platform;

namespace VolturaWeekNumber.Ui;

public partial class TrayCalendarWindow : Window
{
    internal IClipboardWriter ClipboardWriter { get; init; } = new ClipboardWriter();
    private CancellationTokenSource? _copyFeedback;
    internal void CopyWeek(string text)
    {
        _copyFeedback?.Cancel();
        CopyStatus.Text = Strings.Current[ClipboardWriter.TryWrite(text)
            ? "Copied"
            : "CopyFailed"];
        CopyStatus.Visibility = Visibility.Visible;
        _ = ClearCopyStatusAsync();
    }

    private async Task ClearCopyStatusAsync()
    {
        using var feedback = new CancellationTokenSource();

        _copyFeedback = feedback;

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), feedback.Token);
            CopyStatus.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_copyFeedback == feedback)
            {
                _copyFeedback = null;
            }
        }
    }

    private bool _exit;
    private int _ownedInteractions;
    internal IDisposable BeginCalendarInteraction()
    {
        _ownedInteractions++;

        return new CalendarInteraction(this);
    }

    private sealed class CalendarInteraction(TrayCalendarWindow owner) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            owner._ownedInteractions--;

            owner.QueueGroupDismissal();
        }
    }
    public static readonly DependencyProperty SelectedDateProperty = DependencyProperty.Register(
        nameof(SelectedDate), typeof(DateOnly?), typeof(TrayCalendarWindow));
    public DateOnly? SelectedDate
    {
        get => (DateOnly?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }
    public static IMultiValueConverter DatesMatch { get; } = new DateMatchConverter();
    internal bool IsPinned => CalendarPin.IsChecked == true;

    internal TrayCalendarViewModel Model { get; } = new();
    internal event Action? Dismissed;
    internal event Action? OpenMainRequested;

    public TrayCalendarWindow()
    {
        InitializeComponent();
        WindowCorners.Apply(this, WindowBorder);
        DataContext = Model;
        Deactivated += (_, _) => QueueGroupDismissal();
        LocationChanged += (_, _) => _eventsWindow?.Hide();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                _eventsWindow?.Hide();

                foreach (var manager in OwnedWindows.OfType<ImportedCalendarsWindow>())
                {
                    manager.Hide();
                }

                ClearProjection();
                _copyFeedback?.Cancel();
                CopyStatus.Visibility = Visibility.Collapsed;
            }
            else
            {
                RefreshEvents();
            }
        };

        Model.PropertyChanged += (_, _) =>
        {
            Language = XmlLanguage.GetLanguage(Strings.Current.Culture.Name);

            if (Model.FollowingToday && SelectedDate.HasValue)
            {
                SelectedDate = Model.TodayDate;
            }

            _eventsWindow?.Hide();
            RefreshEvents();
        };
    }

    internal void Exit()
    {
        _exit = true;
        ReleaseEvents();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exit)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    internal void DismissOnDeactivate()
    {
        if (IsVisible && !IsPinned && _ownedInteractions == 0)
        {
            Dismissed?.Invoke();
            Hide();
        }
    }
    internal void Open(System.Drawing.Rectangle anchor)
    {
        SelectedDate = null;
        Model.Today();
        TrayCalendarPlacement.Place(this, anchor);
        Show();
        TrayCalendarPlacement.Place(this, anchor);
        Activate();
        HeadingButton.Focus();
    }

    private void HeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs args)
    {
        if (args.LeftButton == MouseButtonState.Pressed && CanDragFrom(args.GetPosition(this)))
        {
            args.Handled = true;
            DragMove();
        }
    }

    internal bool CanDragFrom(Point position)
    {
        var headerBottom = CalendarHeader.TranslatePoint(new Point(0, CalendarHeader.ActualHeight), this).Y;

        if (position.X < 0 || position.X >= ActualWidth || position.Y < 0 || position.Y > headerBottom)
        {
            return false;
        }

        for (var element = InputHitTest(position) as DependencyObject;
            element is not null && element != this;
            element = VisualTreeHelper.GetParent(element))
        {
            if (element is ButtonBase)
            {
                return false;
            }
        }

        return true;
    }

    private void OnKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            Hide();
            args.Handled = true;
        }
    }

    private void HeadingClick(object sender, RoutedEventArgs args)
    {
        Model.ZoomOut();

        if (!Model.CanZoomOut)
        {
            PreviousButton.Focus();
        }
    }
    private void PreviousClick(object sender, RoutedEventArgs args) => Model.Move(-1);
    private void NextClick(object sender, RoutedEventArgs args) => Model.Move(1);
    private void OpenMainClick(object sender, RoutedEventArgs args) => OpenMainRequested?.Invoke();
    private void ExportClick(object sender, RoutedEventArgs args) =>
        CalendarExportActions.Export(this, Model.ExportRequest, Model.Month.Options);
    private void TodayClick(object sender, RoutedEventArgs args)
    {
        Model.Today();
        SelectedDate = Model.TodayDate;
        HeadingButton.Focus();
    }
    private void PickerClick(object sender, RoutedEventArgs args)
    {
        Model.Select((CalendarPickerItem)((Button)sender).DataContext);
        HeadingButton.Focus();
    }
    private void DayClick(object sender, RoutedEventArgs args) =>
        SelectEventDate(((CalendarDayItem)((RadioButton)sender).DataContext).Date);

    private sealed class DateMatchConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            values.Length == 2 && values[0] is DateOnly date && values[1] is DateOnly selected && date == selected;
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
