using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace VolturaWeekNumber.Ui;

public partial class CalendarBrowserPage : System.Windows.Controls.UserControl
{
    public static IValueConverter HiddenWhenTrue { get; } = new InvertedVisibilityConverter();
    public static readonly DependencyProperty MonthColumnsProperty = DependencyProperty.Register(
        nameof(MonthColumns), typeof(int), typeof(CalendarBrowserPage), new PropertyMetadata(3));
    public int MonthColumns
    {
        get => (int)GetValue(MonthColumnsProperty);
        set => SetValue(MonthColumnsProperty, value);
    }
    private CalendarBrowserViewModel Model => (CalendarBrowserViewModel)DataContext;

    private bool _initialMonthShown;
    public CalendarBrowserPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!_initialMonthShown && DataContext is CalendarBrowserViewModel { IsYear: true })
            {
                _initialMonthShown = true;
                RevealCurrentMonth();
            }
        };
    }

    private void PageSizeChanged(object sender, SizeChangedEventArgs args)
    {
        MonthColumns = ActualWidth >= 710
            ? 3
            : ActualWidth >= 466
                ? 2
                : 1;
        // Put the period on its own row before a month name can break mid-word.

        var narrow = ActualWidth < 690;

        Grid.SetRow(PeriodTitle, narrow
            ? 0
            : 1);
        Grid.SetColumn(PeriodTitle, narrow
            ? 0
            : 1);
        Grid.SetColumnSpan(PeriodTitle, narrow
            ? 9
            : 1);
        PeriodTitle.Margin = narrow
            ? new Thickness(0, 0, 0, 6)
            : new Thickness(12, 0, 12, 0);
    }

    private void OpenMonthClick(object sender, RoutedEventArgs args)
    {
        Model.ShowMonth(((CalendarMonthItem)((Button)sender).DataContext).Date);
        FocusNavigation();
    }
    private void OpenWeekClick(object sender, RoutedEventArgs args)
    {
        Model.ShowWeek((CalendarWeekItem)((Button)sender).DataContext);
        FocusNavigation();
    }
    private void YearClick(object sender, RoutedEventArgs args)
    {
        Model.ZoomOut(CalendarZoom.Year);
        FocusNavigation();
    }
    private void MonthClick(object sender, RoutedEventArgs args)
    {
        Model.ZoomOut(CalendarZoom.Month);
        FocusNavigation();
    }
    private void PreviousClick(object sender, RoutedEventArgs args) => Model.Move(-1);
    private void NextClick(object sender, RoutedEventArgs args) => Model.Move(1);
    private void ExportClick(object sender, RoutedEventArgs args) =>
        CalendarExportActions.Export(Window.GetWindow(this), Model.ExportRequest, Model.Options);
    private async void ImportClick(object sender, RoutedEventArgs args) =>
        await CalendarImportActions.ImportAsync(Window.GetWindow(this));
    private void TodayClick(object sender, RoutedEventArgs args)
    {
        Model.Today();
        RevealCurrentMonth();
    }

    internal void RevealCurrentMonth()
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible || DataContext is not CalendarBrowserViewModel)
            {
                return;
            }

            if (Model.IsYear && Model.HasPeriod)
            {
                YearMonths.UpdateLayout();

                var month = Model.Months.FirstOrDefault(item => item.Date.Month == Model.Anchor.Month);

                if (month is not null
                    && YearMonths.ItemContainerGenerator.ContainerFromItem(month) is FrameworkElement card)
                {
                    card.BringIntoView();
                }
            }
            else
            {
                CalendarScroll.ScrollToTop();
            }
        }, DispatcherPriority.ContextIdle);
    }

    private void FocusNavigation()
    {
        CalendarScroll.ScrollToTop();
        _ = Dispatcher.InvokeAsync(() => TodayButton.Focus(), DispatcherPriority.Loaded);
    }

    private sealed class InvertedVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is true
                ? Visibility.Collapsed
                : Visibility.Visible;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
