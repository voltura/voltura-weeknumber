using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Ui;
using Xunit;

namespace VolturaWeekNumber.Tests;

[Collection("WPF")]
public sealed class ColorPickerRegressionTests(WpfTestFixture fixture)
{
    [Fact]
    public void ConfirmingAnUnchangedMixedCaseColorKeepsPreferencesClean()
    {
        fixture.Run(() =>
        {
            var editor = new SettingsEditor();

            editor.Load(new AppSettings { AutomaticIcon = false, Foreground = "#7faAbbcc" });

            var picker = new ColorPickerWindow("Color", editor.Foreground);

            try
            {
                editor.Foreground = picker.SelectedColor;
                Assert.False(editor.HasChanges);

                picker.Alpha.Value = 255;
                Assert.Equal("#FFAABBCC", picker.SelectedColor);
                picker.Alpha.Value = 127;
                editor.Foreground = picker.SelectedColor;
                Assert.False(editor.HasChanges);
            }
            finally
            {
                picker.Close();
            }
        });
    }

    [Fact]
    public void FractionalAutomationValuesShowTheNearestColorInBothHexAndSwatch()
    {
        fixture.Run(() =>
        {
            var picker = new ColorPickerWindow("Color", "#FF000000");

            try
            {
                SetValue(picker.Red, 254.8);
                SetValue(picker.Green, 66.75);
                SetValue(picker.Blue, 32.2);
                SetValue(picker.Alpha, 127.9);
                Assert.Equal(255, picker.Red.Value);
                Assert.Equal(67, picker.Green.Value);
                Assert.Equal(32, picker.Blue.Value);
                Assert.Equal(128, picker.Alpha.Value);
                Assert.Equal("#80FF4320", picker.SelectedColor);
                Assert.Equal(picker.SelectedColor, picker.Hex.Text);
                Assert.Equal(
                    Color.FromArgb(128, 255, 67, 32),
                    Assert.IsType<SolidColorBrush>(picker.Swatch.Background).Color
                );
            }
            finally
            {
                picker.Close();
            }
        });
    }

    private static void SetValue(Slider slider, double value) =>
        Assert.IsAssignableFrom<IRangeValueProvider>(
            new SliderAutomationPeer(slider).GetPattern(PatternInterface.RangeValue)
        ).SetValue(value);
}
