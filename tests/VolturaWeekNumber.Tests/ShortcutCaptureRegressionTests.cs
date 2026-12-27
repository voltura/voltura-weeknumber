using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Platform;
using VolturaWeekNumber.Ui;
using Xunit;

namespace VolturaWeekNumber.Tests;

[Collection("WPF")]
public sealed class ShortcutCaptureRegressionTests(WpfTestFixture fixture)
{
    private static readonly ActivationShortcut ControlW = new(false, true, false, false, 0x57);

    [Fact]
    public void ReleasingForegroundKeepsSavedAndResetTiles()
    {
        var state = new ShortcutCaptureState(ControlW);

        state.ReleaseModifiers();
        Assert.Equal("Ctrl + W", ShortcutDisplay.Text(state.Preview));

        state.Clear();
        state.Reset(ControlW);
        state.ReleaseModifiers();
        Assert.Equal("Ctrl + W", ShortcutDisplay.Text(state.Preview));
    }

    [Fact]
    public void ANewModifierMustNotAdvertiseDifferentKeysThanSaveWillUse()
    {
        var state = new ShortcutCaptureState(null);

        state.KeyDown(0x11);
        state.KeyDown(0x57);
        state.KeyDown(0xA0);

        Assert.Null(state.Candidate);
        Assert.Equal("Ctrl + Shift", ShortcutDisplay.Text(state.Preview));
        state.KeyDown(0x4B);
        Assert.Equal(new(false, true, false, true, 0x4B), state.Candidate);
        Assert.Equal(ShortcutDisplay.Text(state.Candidate), ShortcutDisplay.Text(state.Preview));
    }

    [Fact]
    public void HoldingMainKeyBeyondModifierReleaseDoesNotReplaceShortcutWithKeyRepeat()
    {
        var state = new ShortcutCaptureState(null);

        state.KeyDown(0x11);
        state.KeyDown(0x57);
        state.KeyUp(0x11);
        state.KeyDown(0x57);

        Assert.Equal(ControlW, state.Candidate);
        state.KeyUp(0x57);
        state.KeyDown(0x57);
        Assert.False(state.Candidate!.IsValid);
    }

    [Fact]
    public void ShiftTabDoesNotDiscardTheNewShortcutOrUndoClear()
    {
        WithDialog((dialog, key) =>
        {
            TypeControlW(key);

            ShiftTab(key);
            Assert.Equal("Ctrl + W", AutomationProperties.GetName(dialog.KeyTiles));
            Assert.True(dialog.SaveButton.IsEnabled);

            dialog.ClearButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ShiftTab(key);
            Assert.True(dialog.SaveButton.IsEnabled);
            Assert.Empty(dialog.KeyTiles.Items);
        }, initial: new(true, false, false, false, 0x43));
    }

    [Fact]
    public void ButtonSpaceAndReleasesFromBeforeCapturePassThroughToWindows()
    {
        WithDialog((dialog, key) =>
        {
            Assert.True(dialog.ResetButton.Focus());
            Assert.False(key(0x20, true));
            Assert.False(key(0x20, false));
            Assert.False(key(0xA2, false));
            Assert.True(key(0xA2, true));
            Assert.True(key(0x20, true));
            Assert.True(key(0x20, false));
            Assert.True(key(0xA2, false));
        });
    }

    [Fact]
    public void ReturningToTheDialogRechecksShortcutAvailability()
    {
        var available = true;

        WithDialog((dialog, key) =>
        {
            TypeControlW(key);
            Assert.True(dialog.SaveButton.IsEnabled);

            var other = new Window { Owner = dialog, ShowInTaskbar = false };

            try
            {
                other.Show();
                Assert.False(dialog.IsActive);
                available = false;
            }
            finally
            {
                other.Close();
            }

            _ = dialog.Activate();
            Assert.True(dialog.IsActive);
            Assert.False(dialog.SaveButton.IsEnabled);
            Assert.Equal(Visibility.Visible, dialog.ConflictBanner.Visibility);
        }, isAvailable: (_, _) => available);
    }

    [Fact]
    public void MultimediaKeysDoNotBorrowUnrelatedLetterNames()
    {
        foreach (var virtualKey in Enumerable.Range(0xA6, 18))
        {
            var name = ShortcutDisplay.KeyName(virtualKey);

            Assert.False(name.Length == 1 && char.IsAsciiLetterOrDigit(name[0]), $"0x{virtualKey:X2}: {name}");
        }
    }

    [Fact]
    public void LargeShiftGlyphUsesTheKeycapFontSize()
    {
        WithDialog((dialog, _) =>
        {
            dialog.SetReviewCandidate(new(false, false, false, true, 0x57));
            dialog.UpdateLayout();

            var shift = Descendants(dialog.KeyTiles).OfType<TextBlock>()
                .Single(item => item.DataContext is ShortcutKeyPart { Large: true });

            Assert.Equal(22, shift.FontSize);
        });
    }

    [Fact]
    public void LongShortcutRemainsEntirelyInsideCaptureSurface()
    {
        WithDialog((dialog, _) =>
        {
            WindowWorkAreaPlacement.RequestSize(dialog, 520, 460);
            dialog.SetReviewCandidate(new(true, true, true, true, 0x08));
            dialog.UpdateLayout();

            var last = Assert.IsAssignableFrom<FrameworkElement>(
                dialog.KeyTiles.ItemContainerGenerator.ContainerFromIndex(4)
            );
            var edge = last.TranslatePoint(new Point(last.ActualWidth, 0), dialog.CaptureSurface).X;

            Assert.InRange(edge, 0, dialog.CaptureSurface.ActualWidth - dialog.CaptureSurface.Padding.Right + 1);
        }, language: "ja");
    }

    [Fact]
    public void InternalConflictsDoNotBlameAnotherApplication()
    {
        using var registry = new ActivationShortcutRegistry(42, new InMemoryHotKeyApi());

        registry.Configure(null, ControlW);
        WithDialog((dialog, _) =>
        {
            dialog.SetReviewCandidate(ControlW);
            Assert.Equal(Visibility.Visible, dialog.ConflictBanner.Visibility);
            Assert.Equal("This shortcut is already in use.", AutomationProperties.GetName(dialog.ConflictBanner));
        }, isAvailable: registry.IsAvailable);
    }

    [Fact]
    public void LongConflictMessagesWrapInsideTheBanner()
    {
        WithDialog((dialog, _) =>
        {
            dialog.ConflictBanner.Width = 260;
            dialog.SetReviewCandidate(ControlW);
            dialog.UpdateLayout();

            var banner = dialog.ConflictBanner;
            var message = Descendants(banner).OfType<TextBlock>()
                .Single(item => item.Text == Strings.Current["ShortcutConflict"]);
            var edge = message.TranslatePoint(new Point(message.ActualWidth, 0), banner).X;

            Assert.InRange(edge, 0, banner.ActualWidth - banner.Padding.Right + 1);
        }, isAvailable: (_, _) => false, language: "de");
    }

    [Fact]
    public void SaveAndCancelStayOnScreenOnShortHighDpiDesktops()
    {
        WithDialog((dialog, _) =>
        {
            WindowWorkAreaPlacement.RequestSize(dialog, 480, 360);
            dialog.UpdateLayout();

            var bottom = dialog.SaveButton.TranslatePoint(new Point(0, dialog.SaveButton.ActualHeight), dialog).Y;

            Assert.InRange(bottom, 1, 360);
            Assert.InRange(dialog.ActualWidth, 1, 481);
        });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);

            yield return child;

            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    [Fact]
    public void CancellingCloseDoesNotReleaseCaptureWhileDialogRemainsOpen()
    {
        var hook = new TestHook();

        WithDialog((dialog, _) =>
        {
            var cancel = true;

            dialog.Closing += (_, args) => args.Cancel = cancel;
            dialog.Close();
            cancel = false;
            Assert.True(dialog.IsVisible);
            Assert.False(hook.IsDisposed);
        }, capture: hook);
    }

    private void WithDialog(
        Action<ShortcutAssignmentWindow, Func<int, bool, bool>> action,
        ActivationShortcut? initial = null,
        Func<ActivationTarget, ActivationShortcut?, bool>? isAvailable = null,
        TestHook? capture = null,
        string language = "en"
    )
    {
        fixture.Run(() =>
        {
            Strings.Current.SetLanguage(language);

            var hook = capture ?? new TestHook();
            var dialog = new ShortcutAssignmentWindow(
                ActivationTarget.WeekNumber,
                initial,
                isAvailable ?? ((_, _) => true),
                callback =>
                {
                    hook.Callback = callback;

                    return hook;
                }
            );

            try
            {
                dialog.Show();
                dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                action(dialog, hook.Callback!);
            }
            finally
            {
                dialog.Close();
                Strings.Current.SetLanguage("en");
            }

            Assert.True(hook.IsDisposed);
        });
    }

    private static void TypeControlW(Func<int, bool, bool> key)
    {
        Assert.True(key(0x11, true));
        Assert.True(key(0x57, true));
        Assert.True(key(0x57, false));
        Assert.True(key(0x11, false));
    }

    private static void ShiftTab(Func<int, bool, bool> key)
    {
        Assert.True(key(0xA0, true));
        Assert.True(key(0x09, true));
        Assert.True(key(0x09, false));
        Assert.True(key(0xA0, false));
    }

    private sealed class TestHook : IShortcutCaptureHook
    {
        internal Func<int, bool, bool>? Callback { get; set; }
        public bool Active { get; set; }
        public bool IsDisposed { get; private set; }
        public void Dispose() => IsDisposed = true;
    }
}
