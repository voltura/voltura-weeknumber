using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VolturaWeekNumber.Platform;

namespace VolturaWeekNumber.Ui;

public partial class ColorPickerWindow : Window
{
    private bool _ready;
    private readonly string _initialColor;
    public string SelectedColor { get; private set; }
    public ColorPickerWindow(string title, string value)
    {
        InitializeComponent();
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(Strings.Current.Culture.Name);
        Title = title;
        _initialColor = value;
        SelectedColor = value;

        var color = (Color)ColorConverter.ConvertFromString(value);

        Red.Value = color.R;
        Green.Value = color.G;
        Blue.Value = color.B;
        Alpha.Value = color.A;
        _ready = true;
        RefreshColor();
        WindowWorkAreaPlacement.KeepVisibleAfterDisplayChanges(this);
        Loaded += (_, _) => WindowWorkAreaPlacement.EnsureVisibleOnCurrentMonitor(this);
    }

    private void ChannelChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (!_ready)
        {
            return;
        }

        // Automation can set fractional slider values despite IsSnapToTickEnabled.
        // Keep the exposed channel value, the preview and the saved byte in sync.

        var channel = Math.Round(args.NewValue, MidpointRounding.AwayFromZero);

        if (channel != args.NewValue)
        {
            ((Slider)sender).Value = channel;

            return;
        }

        RefreshColor();
    }

    private void RefreshColor()
    {
        var color = Color.FromArgb(
            (byte)Alpha.Value,
            (byte)Red.Value,
            (byte)Green.Value,
            (byte)Blue.Value
        );
        var hex = color.ToString(System.Globalization.CultureInfo.InvariantCulture);

        SelectedColor = string.Equals(hex, _initialColor, StringComparison.OrdinalIgnoreCase)
            ? _initialColor
            : hex;
        Hex.Text = SelectedColor;
        Swatch.Background = new SolidColorBrush(color);
    }

    private void AcceptClick(object sender, RoutedEventArgs args) => DialogResult = true;
}
