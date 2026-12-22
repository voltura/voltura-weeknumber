using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Features.Icon;
using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Features.Updates;
using VolturaWeekNumber.Platform;
using VolturaWeekNumber.Ui;

namespace VolturaWeekNumber;

internal sealed partial class AppRuntime : IAsyncDisposable
{
    private readonly AppPaths _paths;
    private readonly bool _traceDpi;
    private readonly SettingsStore _settings;
    private readonly ImportedCalendarStore _calendars;
    private readonly ApplicationLog _log;
    private readonly UpdateService _updates;
    private readonly IClipboardWriter _clipboard;
    private readonly WeekTracker _tracker = new();
    private readonly DispatcherTimer _midnight;
    private readonly NativeTray _tray;
    private readonly SemaphoreSlim _actions = new(1, 1);
    private TrayCalendarWindow? _calendarFlyout;
    private bool _calendarDismissedByTrayClick;
    private bool _hiddenExplained;
    private volatile bool _shuttingDown;
    private bool _settingsDamaged;
    private int _refreshPending;
    private bool _updateReadyAnnounced;
    private string? _calendarIdentity;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private MainWindow? _window;
    private CalendarViewModel? _model;
    private readonly SettingsCommitter _committer;
    public CalendarViewModel Model => _model ??= CreateModel();
    public MainWindow Window => _window ??= CreateWindow();
    internal bool IsWindowCreated => _window is not null;
    internal Task UpdateCheck { get; private set; } = Task.CompletedTask;
    internal bool IsPerMonitorV2 => _tray.IsPerMonitorV2;
    internal uint CurrentDpi => _tray.CurrentDpi;
    internal int IconRenderCount => _tray.RenderCount;

    public AppRuntime(AppPaths paths, bool traceDpi = false, IClipboardWriter? clipboard = null)
    {
        _paths = paths;
        _traceDpi = paths.Isolated && traceDpi;
        _settings = new SettingsStore(paths.Data);
        _calendars = new ImportedCalendarStore(paths.Data);
        _log = new ApplicationLog(paths.Data);
        _updates = new UpdateService(paths, log: _log);
        _clipboard = clipboard ?? new ClipboardWriter();
        _tray = new NativeTray(
            promoteVisibility: !paths.Isolated,
            hotKeyApi: paths.Isolated
                ? new InMemoryHotKeyApi()
                : null
        );
        _committer = new SettingsCommitter(_settings, _tray, paths.Isolated);
        _midnight = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        _midnight.Tick += OnMidnight;
        _tray.OpenRequested += Open;
        _tray.CopyCurrentWeekRequested += CopyCurrentWeek;
        _tray.CalendarToggleRequested += ToggleCalendar;
        _tray.CalendarPointerIdle += ResetCalendarDismissal;
        _tray.PreferencesRequested += Preferences;
        _tray.ExitRequested += RequestExit;
        _tray.DisplayChanged += QueueRefresh;
        _tray.NotificationClicked += NotificationClicked;
        _tray.ActivationRequested += ActivateShortcut;
        _updates.Changed += UpdateChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        SystemEvents.UserPreferenceChanged += OnPreferencesChanged;
        SystemEvents.DisplaySettingsChanged += OnTimeChanged;
    }

    private CalendarViewModel CreateModel()
    {
        var model = new CalendarViewModel();

        model.Apply(_settings.Current);
        model.Refresh();
        return model;
    }

    private MainWindow CreateWindow()
    {
        var window = new MainWindow(Model, _clipboard);

        window.SetValue(CalendarImportActions.StoreProperty, _calendars);
        window.ApplyAlwaysOnTop(_settings.Current.AlwaysOnTop);
        window.UpdateState(_updates.State, _updates.Eligible);
        window.ActionRequested += ActionRequested;
        window.ShortcutAssignmentRequested += AssignShortcut;
        window.HiddenToTray += OnHidden;

        if (_traceDpi)
        {
            window.Title += " · DPI test";
            WindowDpiDiagnostics.Attach(window, message => _log.Record(message));
        }

        return window;
    }

    public async Task StartAsync(bool hidden)
    {
        try
        {
            await _settings.LoadAsync();
        }
        catch (Exception error)
            when (error
                    is InvalidDataException
                        or IOException
                        or UnauthorizedAccessException
                        or JsonException
            )
        {
            _settingsDamaged = true;
        }

        ApplySettings();

        if (_settingsDamaged)
        {
            Model.Status = Strings.Current["SettingsRecovery"];
        }

        Refresh(false);

        if (!hidden || _settingsDamaged)
        {
            Window.Open();
        }

        if (_settings.Current.StartupNotification && !_paths.Isolated)
        {
            _tray.Notify(
                "Voltura WeekNumber",
                Strings.Current["Started"],
                _settings.Current.SilentNotifications
            );
        }

        _log.Record("Started");
    }

    public void Open() => OpenPage(MainPage.WeekNumber);

    private void OpenPage(MainPage page, bool checkUpdates = true)
    {
        if (!_shuttingDown)
        {
            Window.Open(page, checkUpdates);
        }
    }

    private void ToggleCalendar(System.Drawing.Rectangle anchor)
    {
        if (_shuttingDown)
        {
            return;
        }

        if (_calendarDismissedByTrayClick)
        {
            _calendarDismissedByTrayClick = false;

            return;
        }

        if (_calendarFlyout is { IsVisible: true })
        {
            _calendarFlyout.Hide();

            return;
        }

        _calendarFlyout ??= CreateCalendarFlyout();
        _calendarFlyout.Model.Refresh(_settings.Current.Calendar, DateOnly.FromDateTime(DateTime.Today));
        _calendarFlyout.Open(anchor);
    }

    private void ResetCalendarDismissal() => _calendarDismissedByTrayClick = false;

    private TrayCalendarWindow CreateCalendarFlyout()
    {
        var flyout = new TrayCalendarWindow { ClipboardWriter = _clipboard };

        flyout.SetImportStore(_calendars);

        flyout.Dismissed += () => _calendarDismissedByTrayClick = _tray.IsCalendarTrayClick;
        flyout.OpenMainRequested += Open;

        return flyout;
    }

    private void Preferences() => OpenPage(MainPage.Preferences);

    internal Task ApplyReviewSettingsAsync(AppSettings value)
    {
        if (!_paths.Isolated)
        {
            throw new InvalidOperationException("Review settings require an isolated profile.");
        }

        return SaveAsync(value);
    }

    internal Task ApplyReviewShortcutAsync(
        ActivationTarget target,
        ActivationShortcut? shortcut
    )
    {
        if (!_paths.Isolated)
        {
            throw new InvalidOperationException("Review shortcuts require an isolated profile.");
        }

        return SaveShortcutAsync(target, shortcut);
    }

    private void NotificationClicked() =>
        OpenPage(_updates.State.Ready
            ? MainPage.About
            : MainPage.WeekNumber, checkUpdates: false);

    private void ApplySettings()
    {
        var settings = _settings.Current;

        Strings.Current.SetLanguage(settings.Language);
        ThemeManager.Apply(settings.Theme);
        _model?.Apply(settings);
        _window?.ApplyAlwaysOnTop(settings.AlwaysOnTop);
        _window?.UpdateLanguage();
        _tray.ConfigureActivationShortcuts(
            settings.WeekNumberShortcut,
            settings.CalendarShortcut
        );
        _log.Enabled = settings.Logging || _traceDpi;
        _tray.RebuildMenu();
        _updates.Start(settings.AutomaticUpdates && !_settingsDamaged);
        UpdateChanged();
    }

    private void OnHidden()
    {
        if (_hiddenExplained || _paths.Isolated)
        {
            return;
        }

        _hiddenExplained = true;
        _tray.Notify("Voltura WeekNumber", string.Format(Strings.Current.Culture, Strings.Current["Hidden"], Strings.Current["WeekTab"]), true);
    }

    private void OnMidnight(object? sender, EventArgs args) => Refresh(true);

    private void OnTimeChanged(object? sender, EventArgs args) => QueueRefresh();

    private void OnPreferencesChanged(object sender, UserPreferenceChangedEventArgs args) =>
        QueueRefresh();

    private void OnPowerChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume)
        {
            QueueRefresh();
        }
    }

    private void QueueRefresh()
    {
        if (_shuttingDown || Interlocked.Exchange(ref _refreshPending, 1) != 0)
        {
            return;
        }

        _ = _dispatcher.BeginInvoke(
            () =>
            {
                Interlocked.Exchange(ref _refreshPending, 0);

                if (_shuttingDown)
                {
                    return;
                }

                CultureInfo.CurrentCulture.ClearCachedData();
                TimeZoneInfo.ClearCachedData();
                ThemeManager.Apply(_settings.Current.Theme);
                Refresh(true);
                if (_window is not null)
                {
                    _window.UpdateLanguage();
                    WindowWorkAreaPlacement.EnsureVisibleOnCurrentMonitor(_window);
                }

                if (_calendarFlyout is { IsVisible: true })
                {
                    TrayCalendarPlacement.Place(_calendarFlyout, _tray.CalendarAnchor());
                }

                if (_traceDpi && _window is not null)
                {
                    _log.Record(
                        "DPI system-refresh "
                            + JsonSerializer.Serialize(WindowDpiDiagnostics.Capture(Window))
                    );
                }
            },
            DispatcherPriority.ContextIdle
        );
    }

    private void CopyCurrentWeek()
    {
        var strings = Strings.Current;
        var settings = _settings.Current;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var copied = false;

        try
        {
            var reference = WeekReference.ForDate(today, settings.Calendar);
            var text = WeekReferenceFormatter.Format(
                [reference],
                WeekReferenceFormat.Localized,
                strings.Culture,
                strings["WeekNumberFormat"]
            );

            copied = _clipboard.TryWrite(text);
        }
        catch (ArgumentOutOfRangeException error)
        {
            _log.Record("Copy current week", error);
        }

        var status = strings[copied
            ? "Copied"
            : "CopyFailed"];

        if (_model is not null)
        {
            _model.Status = status;
        }

        if (!_paths.Isolated)
        {
            _tray.Notify("Voltura WeekNumber", status, settings.SilentNotifications);
        }
    }

    private void Refresh(bool notify) => Refresh(notify, DateTimeOffset.Now);

    internal void Refresh(bool notify, DateTimeOffset now)
    {
        if (_shuttingDown)
        {
            return;
        }

        _midnight.Stop();

        var date = DateOnly.FromDateTime(now.LocalDateTime);
        var settings = _settings.Current;
        var region = CultureInfo.CurrentCulture;
        var identity = WeekCalculator.ConventionIdentity(settings.Calendar, region);
        var rulesUnchanged = _calendarIdentity == identity;
        WeekResult? result = null;

        try
        {
            result = WeekCalculator.Calculate(date, settings.Calendar, region);
        }
        catch (ArgumentOutOfRangeException error)
        {
            _log.Record("Calendar refresh", error);
        }

        // A failed calculation must neither leave a stale week in the tray nor
        // announce a new week when a supported date becomes available again.

        _calendarIdentity = result is null
            ? null
            : identity;

        var text = result is null
            ? $"{Strings.Current.WeekNumber(null)}\n{Strings.Current["Invalid"]}"
            : $"{Strings.Current.WeekNumber(result.Number)}\n{date.ToString("D", Strings.Current.Culture)}";

        _tray.Update(
            result?.Number,
            IconAppearance.Resolve(
                settings,
                ThemeManager.IsTaskbarDark(),
                SystemParameters.HighContrast
            ),
            _traceDpi
                ? "Voltura WeekNumber · DPI test\n" + text
                : text
        );

        if (
            result is not null
            && _tracker.Observe(result, notify && rulesUnchanged)
            && settings.WeekNotification
            && !_paths.Isolated
        )
        {
            _tray.Notify(Strings.Current["NewWeek"], text, settings.SilentNotifications);
        }

        _model?.Refresh(date.ToDateTime(TimeOnly.MinValue));

        if (_calendarFlyout is { IsVisible: true })
        {
            _calendarFlyout.Model.Refresh(settings.Calendar, date);
        }

        _midnight.Interval = WeekCalculator.UntilNextMidnight(now, TimeZoneInfo.Local);
        _midnight.Start();
    }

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

    private async void ActionRequested(string action)
    {
        if (action == "about-update"
            && (_settingsDamaged || !_settings.Current.AutomaticUpdates || !_updates.Eligible))
        {
            return;
        }

        if (_shuttingDown)
        {
            return;
        }

        if (action == "auto-updates" && Model.Editor.AutomaticUpdates == _settings.Current.AutomaticUpdates)
        {
            return;
        }

        if (action is "about-update" or "check-update" && _updates.Eligible)
        {
            if (UpdateCheck.IsCompleted && !_updates.State.Busy)
            {
                UpdateCheck = CheckForUpdatesAsync();
            }

            return;
        }

        if (!await _actions.WaitAsync(0))
        {
            Model.Status = Strings.Current["Busy"];
            return;
        }

        try
        {
            Window.SetActionsBusy(true);
            await ExecuteAsync(action);
        }
        catch (OperationCanceledException) when (_shuttingDown) { }
        catch (Exception error)
            when (error
                    is InvalidDataException
                        or IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or ArgumentException
                        or InvalidOperationException
                        or System.ComponentModel.Win32Exception
                        or System.Security.SecurityException
            )
        {
            _log.Record(action, error);
            Model.Status =
                Strings.Current[
                    error is InvalidDataException or ArgumentException
                        ? "Invalid"
                        : "Error"
                ]
                + " "
                + error.Message;
        }
        finally
        {
            Window.SetActionsBusy(false);
            _actions.Release();
        }
    }

    private void ActivateShortcut(ActivationTarget target)
    {
        if (_shuttingDown)
        {
            return;
        }

        _ = _dispatcher.BeginInvoke(() => OpenPage(
            target == ActivationTarget.WeekNumber
                ? MainPage.WeekNumber
                : MainPage.Calendar
        ));
    }

    private async void AssignShortcut(ActivationTarget target)
    {
        if (_shuttingDown || !await _actions.WaitAsync(0))
        {
            return;
        }

        try
        {
            Window.SetActionsBusy(true);

            if (_settingsDamaged)
            {
                Model.Status = Strings.Current["SettingsRecovery"];

                return;
            }

            var initial = target == ActivationTarget.WeekNumber
                ? _settings.Current.WeekNumberShortcut
                : _settings.Current.CalendarShortcut;
            var dialog = new ShortcutAssignmentWindow(
                target,
                initial,
                (candidateTarget, candidate) =>
                    _tray.CanAssignShortcut(candidateTarget, candidate)
            )
            {
                Owner = Window,
            };
            var accepted = dialog.ShowDialog();

            if (dialog.CaptureFailure is { } captureFailure)
            {
                throw new InvalidOperationException(captureFailure.Message, captureFailure);
            }

            if (accepted == true && dialog.Result is { } result)
            {
                await SaveShortcutAsync(result.Target, result.Shortcut);
            }
        }
        catch (Exception error)
            when (error
                    is InvalidDataException
                        or IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or InvalidOperationException
                        or System.ComponentModel.Win32Exception
                        or System.Security.SecurityException
            )
        {
            _log.Record("activation-shortcut", error);
            Model.Status = Strings.Current["Error"] + " " + error.Message;
        }
        finally
        {
            Window.SetActionsBusy(false);
            _actions.Release();
        }
    }

    private async Task SaveShortcutAsync(
        ActivationTarget target,
        ActivationShortcut? shortcut
    )
    {
        var previous = target == ActivationTarget.WeekNumber
            ? _settings.Current.WeekNumberShortcut
            : _settings.Current.CalendarShortcut;

        if (!_tray.TryReplaceShortcut(target, shortcut))
        {
            Model.Status = Strings.Current["ShortcutConflict"];

            return;
        }

        var draft = Model.Editor.Value;
        var saved = target == ActivationTarget.WeekNumber
            ? _settings.Current with { WeekNumberShortcut = shortcut }
            : _settings.Current with { CalendarShortcut = shortcut };

        try
        {
            saved.Validate();
            await _settings.SaveAsync(saved);
        }
        catch
        {
            _ = _tray.TryReplaceShortcut(target, previous);

            throw;
        }

        ApplySettings();
        Refresh(false);
        Model.Editor.Edit(target == ActivationTarget.WeekNumber
            ? draft with { WeekNumberShortcut = shortcut }
            : draft with { CalendarShortcut = shortcut });
        Model.Status = Strings.Current["Saved"];
        _log.Record("Activation shortcut saved");
    }

    private async Task SaveAsync(AppSettings value, bool imported = false)
    {
        value.Validate();

        if (_settingsDamaged && !imported)
        {
            Model.Status = Strings.Current["SettingsRecovery"];

            return;
        }

        await _committer.CommitAsync(value);
        _settingsDamaged = false;
        ApplySettings();
        Refresh(false);
        Model.Status = Strings.Current[imported
            ? "Imported"
            : "Saved"];
        _log.Record("Settings saved");
    }

    private async Task ExecuteAsync(string action)
    {
        switch (action)
        {
            case "save":
                await SaveAsync(Model.Editor.Value);
                break;
            case "auto-updates":
                var draft = Model.Editor.Value;

                try
                {
                    await SaveAsync(_settings.Current with { AutomaticUpdates = draft.AutomaticUpdates });
                }
                finally
                {
                    Model.Editor.Edit(draft with { AutomaticUpdates = _settings.Current.AutomaticUpdates });
                }
                break;
            case "always-on-top":
                {
                    var alwaysOnTopDraft = Model.Editor.Value;

                    if (_settingsDamaged)
                    {
                        Model.Editor.Edit(alwaysOnTopDraft with
                        {
                            AlwaysOnTop = _settings.Current.AlwaysOnTop,
                        });
                        Window.ApplyAlwaysOnTop(_settings.Current.AlwaysOnTop);
                        Model.Status = Strings.Current["SettingsRecovery"];

                        break;
                    }

                    try
                    {
                        await SaveAsync(
                            _settings.Current with
                            {
                                AlwaysOnTop = alwaysOnTopDraft.AlwaysOnTop,
                            }
                        );
                        Model.Editor.Edit(alwaysOnTopDraft);
                    }
                    catch
                    {
                        Model.Editor.Edit(alwaysOnTopDraft with
                        {
                            AlwaysOnTop = _settings.Current.AlwaysOnTop,
                        });
                        Window.ApplyAlwaysOnTop(_settings.Current.AlwaysOnTop);

                        throw;
                    }

                    break;
                }
            case "discard":
                Model.Editor.Load(_settings.Current);
                Model.Status = string.Empty;
                break;
            case "reset-icon":
                Model.Editor.Edit(
                    Model.Editor.Value with
                    {
                        AutomaticIcon = true,
                        Foreground = "#FFFFFFFF",
                        Background = "#FF151B26",
                    }
                );
                break;
            case "foreground":
            case "background":
                var foreground = action == "foreground";
                var color = foreground
                    ? Model.Editor.Foreground
                    : Model.Editor.Background;

                try
                {
                    AppSettings.ValidateColor(color);
                }
                catch (InvalidDataException)
                {
                    color = foreground
                        ? "#FFFFFFFF"
                        : "#FF151B26";
                }

                var colorPicker = new ColorPickerWindow(
                    Strings.Current[foreground
                        ? "Foreground"
                        : "Background"],
                    color
                )
                {
                    Owner = Window,
                };

                if (colorPicker.ShowDialog() == true)
                {
                    if (foreground)
                    {
                        Model.Editor.Foreground = colorPicker.SelectedColor;
                    }
                    else
                    {
                        Model.Editor.Background = colorPicker.SelectedColor;
                    }
                }

                break;
            case "import":
                var open = new OpenFileDialog
                {
                    Filter = "Voltura WeekNumber (*.json)|*.json",
                    CheckFileExists = true,
                    Title = Strings.Current["Import"],
                };

                if (open.ShowDialog(Window) == true)
                {
                    await SaveAsync(await SettingsStore.ReadAsync(open.FileName), true);
                }

                break;
            case "export":
                var export = new SaveFileDialog
                {
                    Filter = "Voltura WeekNumber (*.json)|*.json",
                    FileName = "VolturaWeekNumber-settings.json",
                    Title = Strings.Current["Export"],
                };

                if (export.ShowDialog(Window) == true)
                {
                    await SettingsStore.WriteAsync(export.FileName, _settings.Current);
                    Model.Status = Strings.Current["Exported"];
                }

                break;
            case "export-icon":
                var saveIcon = new SaveFileDialog
                {
                    Filter = Strings.Current["IconFile"] + "|*.ico",
                    FileName = "WeekNumber.ico",
                    Title = Strings.Current["ExportIcon"],
                };

                if (saveIcon.ShowDialog(Window) == true)
                {
                    var settings = _settings.Current;
                    var week = WeekCalculator.Calculate(
                        DateOnly.FromDateTime(DateTime.Now),
                        settings.Calendar,
                        CultureInfo.CurrentCulture
                    );
                    var bytes = CalendarIconRenderer.EncodeIco(
                        week.Number,
                        IconAppearance.Resolve(
                            settings,
                            ThemeManager.IsTaskbarDark(),
                            SystemParameters.HighContrast
                        )
                    );

                    await File.WriteAllBytesAsync(saveIcon.FileName, bytes);
                    Model.Status = Strings.Current["Exported"];
                }

                break;
            case "log":
                Directory.CreateDirectory(_paths.Data);

                if (!File.Exists(_log.FilePath))
                {
                    await File.WriteAllTextAsync(_log.FilePath, string.Empty);
                }

                Launch(_log.FilePath);
                break;
            case "check-update":
                Launch(UpdateService.ProjectUrl + "/releases/latest");
                break;
            // Setup stops the verified installed process only after payload verification.
            // Cancelling setup before that point leaves this application running.
            case "install-update":
                await InstallUpdateAsync();
                break;
            case "product":
                Launch(UpdateService.ProductUrl);
                break;
            case "license":
                Launch(Path.Combine(AppContext.BaseDirectory, "LICENSE.txt"));
                break;
            case "donate":
                Launch("https://www.paypal.com/donate?hosted_button_id=7PN65YXN64DBG");
                break;
            case "coffee":
                Launch("https://ko-fi.com/G2G74W5F8");
                break;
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

    private static void Launch(string target)
    {
        using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    private async void RequestExit() => await ((App)System.Windows.Application.Current).StopAsync();

    public async ValueTask DisposeAsync()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        _midnight.Stop();
        _midnight.Tick -= OnMidnight;
        SystemEvents.TimeChanged -= OnTimeChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        SystemEvents.UserPreferenceChanged -= OnPreferencesChanged;
        SystemEvents.DisplaySettingsChanged -= OnTimeChanged;
        if (_window is not null)
        {
            _window.ActionRequested -= ActionRequested;
            _window.ShortcutAssignmentRequested -= AssignShortcut;
            _window.HiddenToTray -= OnHidden;
        }
        _tray.OpenRequested -= Open;
        _tray.CopyCurrentWeekRequested -= CopyCurrentWeek;
        _tray.PreferencesRequested -= Preferences;
        _tray.ExitRequested -= RequestExit;
        _tray.DisplayChanged -= QueueRefresh;
        _tray.NotificationClicked -= NotificationClicked;
        _tray.ActivationRequested -= ActivateShortcut;
        _updates.Changed -= UpdateChanged;
        await _updates.DisposeAsync();
        await UpdateCheck;
        await _actions.WaitAsync();
        _actions.Release();
        _tray.CalendarToggleRequested -= ToggleCalendar;
        _tray.CalendarPointerIdle -= ResetCalendarDismissal;
        await _calendars.DisposeAsync();

        if (_calendarFlyout is not null)
        {
            _calendarFlyout.OpenMainRequested -= Open;
        }

        _calendarFlyout?.Exit();

        if (_calendarFlyout is not null)
        {
            await _calendarFlyout.DrainEventQueriesAsync();
        }

        _tray.Dispose();
        _window?.Exit();
        _settings.Dispose();
        _actions.Dispose();
        await _log.DisposeAsync();
    }
}
