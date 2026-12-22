using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using VolturaWeekNumber.Features.Calendar;
using VolturaWeekNumber.Features.Icon;
using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Features.Updates;
using VolturaWeekNumber.Platform;
using VolturaWeekNumber.Ui;

namespace VolturaWeekNumber;

internal sealed partial class AppRuntime
{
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

    private static void Launch(string target)
    {
        using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }
}
