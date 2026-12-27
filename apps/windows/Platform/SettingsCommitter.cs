using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Ui;

namespace VolturaWeekNumber.Platform;

// Keep native side effects and the persisted draft in sync when a write fails.
internal sealed class SettingsCommitter(SettingsStore settings, NativeTray tray, bool isolated)
{
    internal async Task CommitAsync(AppSettings value)
    {
        var previous = settings.Current;
        var shortcutsChanged = value.WeekNumberShortcut != previous.WeekNumberShortcut
            || value.CalendarShortcut != previous.CalendarShortcut;

        if (
            shortcutsChanged
            && !tray.TryReplaceShortcuts(
                value.WeekNumberShortcut,
                value.CalendarShortcut
            )
        )
        {
            throw new InvalidDataException(Strings.Current["ShortcutConflict"]);
        }

        try
        {
            if (!isolated && value.StartWithWindows != previous.StartWithWindows)
            {
                StartupRegistration.Apply(value.StartWithWindows);
            }

            await settings.SaveAsync(value);
        }
        catch
        {
            if (shortcutsChanged)
            {
                // A previously saved key can be unavailable. Restore its configured
                // value without leaving an uncommitted replacement active.
                tray.ConfigureActivationShortcuts(
                    previous.WeekNumberShortcut,
                    previous.CalendarShortcut
                );
            }

            if (!isolated && value.StartWithWindows != previous.StartWithWindows)
            {
                StartupRegistration.Apply(previous.StartWithWindows);
            }

            throw;
        }
    }
}
