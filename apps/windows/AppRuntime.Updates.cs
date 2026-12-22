using VolturaWeekNumber.Ui;

namespace VolturaWeekNumber;

internal sealed partial class AppRuntime
{
    private void NotificationClicked() =>
        OpenPage(_updates.State.Ready
            ? MainPage.About
            : MainPage.WeekNumber, checkUpdates: false);

    private void UpdateChanged()
    {
        if (_shuttingDown)
        {
            return;
        }

        _ = _dispatcher.BeginInvoke(() =>
        {
            if (_shuttingDown)
            {
                return;
            }

            var state = _updates.State;

            _window?.UpdateState(state, _updates.Eligible);

            if (state.Ready && !_updateReadyAnnounced && !_paths.Isolated)
            {
                _updateReadyAnnounced = true;
                _tray.Notify(
                    "Voltura WeekNumber",
                    Strings.Current["Ready"],
                    _settings.Current.SilentNotifications
                );
            }
        });
    }

    // UpdateService owns the network gate. Only the update controls wait for it.
    private async Task CheckForUpdatesAsync()
    {
        Window.SetChecking(true);

        try
        {
            await _updates.CheckAsync();
        }
        catch (OperationCanceledException) when (_shuttingDown) { }
        finally
        {
            if (!_shuttingDown)
            {
                Window.UpdateState(_updates.State, _updates.Eligible);
                Window.SetChecking(false);
            }
        }
    }

    private async Task InstallUpdateAsync()
    {
        if (!_updates.State.Ready)
        {
            return;
        }

        var wasVisible = Window.IsVisible;
        var wasTopmost = Window.Topmost;

        // Setup has its own language picker and wizard. A pinned app must not cover them.

        _calendarFlyout?.Hide();
        Window.ApplyAlwaysOnTop(false);
        Window.Hide();

        try
        {
            await _updates.InstallAsync();
        }
        finally
        {
            // Successful setup stops this process. Cancellation or launch failure leaves it usable.
            if (!_shuttingDown)
            {
                Window.ApplyAlwaysOnTop(wasTopmost);

                if (wasVisible)
                {
                    Window.Show();
                    Window.Activate();
                }
            }
        }
    }
}
