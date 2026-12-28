# Privacy

Voltura WeekNumber is a desktop calendar utility from Voltura AB. It requires no account. Calendar and date conversions run on your computer; the app does not upload selected dates, settings, or diagnostic logs, and has no usage analytics or automatic crash-reporting service.

## Local data

- **Installed app:** `%LOCALAPPDATA%\Voltura\WeekNumber` holds settings, optional application logs, setup diagnostics, and downloaded update data.
- **Portable app:** the `Data` folder beside `VolturaWeekNumber.exe` holds settings and optional application logs.
- `settings.json` stores language, appearance, calendar rules, assigned shortcuts, notification choices, autostart, logging and update preferences.
- **Imported calendars:** `Calendars` inside the app's data folder stores local copies of imported `.ics` content and source metadata. These can contain private event titles, locations, and descriptions. Imports are never uploaded, synchronized, or included in settings exports. Remove them through **Calendars…** in the tray calendar; the original files remain where you saved them.
- **Optional logging:** disabled by default. `application.log` and its rotated `.1` file contain operational events and error types, with rotation at approximately 1 MiB. Explicit display diagnostics also record display geometry and DPI information.
- **Setup diagnostics:** `setup.log` records installer output and is replaced on each installation attempt. Diagnostic output may contain local paths.
- Settings backups, exported icons and iCalendar week markers are written to locations you choose.

Starting with Windows creates an application-specific entry in the current user's Windows registry. The installed app also has uninstall registration and a Start menu shortcut.

The app also attempts to make its tray icon visible and, once per Windows user, save a position near the clock using the current user's Windows tray settings. A `TrayOrderPlacementAttempted` marker under `HKCU\Software\Voltura\WeekNumber` remains after uninstall so reinstalling does not repeat the placement attempt. It contains no personal information.

## Website

The promo site uses GitHub Pages. The browser calculates the interactive ISO week calendar locally. Language and theme choices are saved in browser storage when available. Selecting a week does not send its dates to a server. Copy writes a week reference to the clipboard when requested. Fonts and graphics load from the same site. The page has no analytics or third-party tracking scripts.

## Network requests

Importing a calendar from a web address downloads it from that address and any redirects. The calendar provider receives the requested address, including its query parameters, and normal network information such as your IP address. This happens only when you import or replace a calendar; there is no automatic refresh. The app stores the downloaded calendar and its filename without separately saving the entered web address.

Installed copies enable automatic updates by default. You can turn them off on the About page. Update checks use the GitHub API and download metadata, signatures and installers from GitHub over HTTPS. The user-agent identifies WeekNumber and the running version. GitHub receives normal network information such as your IP address and the requested resource. Settings and calendar lookups stay on your computer. You choose when to install the downloaded update.

The standard installer may contact Microsoft to download the .NET Desktop Runtime. The offline installer and portable ZIP include the runtime. Portable copies do not use the in-app updater.

Opening project, video, release or donation links opens the relevant website in your browser. GitHub, Microsoft, YouTube, Ko-fi and PayPal handle requests under their own privacy policies.

## Removing data and sharing diagnostics

The uninstaller offers settings removal. If you keep settings during uninstall, the local data folder remains. To remove retained data manually, exit the app and delete `%LOCALAPPDATA%\Voltura\WeekNumber`. For a portable copy, delete its `Data` folder or the extracted application folder. Exported backups and icons remain wherever you saved them.

Review logs and screenshots before attaching them to a public issue; remove private paths, usernames, and unrelated personal information. Privacy questions can be raised through the [issue tracker](https://github.com/voltura/voltura-weeknumber/issues) without private details. Report vulnerabilities using [SECURITY.md](SECURITY.md).
