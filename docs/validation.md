# Validation

Run commands from the repository root on Windows. See [Contributing](../CONTRIBUTING.md) for prerequisites.

## Build and automated checks

```powershell
dotnet restore VolturaWeekNumber.slnx --locked-mode
dotnet restore tools/CodeStyle/CodeStyle.csproj --locked-mode
./scripts/verify.ps1
```

This builds Release with locked dependencies and runs the Microsoft.Testing.Platform xUnit suite. Tests cover calendar boundaries and rules, date-span and date conversions, midnight scheduling, notification deduplication, settings persistence and language import/export, Windows-language detection (including Chinese scripts and regions), translation completeness, localized runtime and tray states, the always-on-top controls, minimum-width button labels, icon frames, UI state, monitor placement, and signed update handling with simulated HTTP responses.

`verify.ps1` also checks PowerShell syntax, runtime detection, rollback, temporary-key signing and simulated release publication. The release fixtures deliberately trigger error messages. Each expected failure is followed by a passing assertion. No real release is created.

For installer or packaging changes, test both PowerShell editions. The commands below run the maintenance helpers in separate, marked directories.

```powershell
./scripts/package.ps1
./scripts/test-installer.ps1
Copy-Item artifacts/installer-test-results.json artifacts/installer-test-results-7.json
./scripts/test-installer.ps1 -ShellPath powershell.exe
powershell.exe -NoProfile -File ./scripts/test-maintenance-recovery.ps1
powershell.exe -NoProfile -File ./scripts/test-prerequisite.ps1
```

Packaging runs build and tests before creating both NSIS installers with warnings treated as errors and a self-contained portable ZIP in `artifacts/publish`. Installer tests exercise the maintenance helper in marked isolated directories and write `artifacts/installer-test-results.json`. They do not replace clean-machine testing of the actual installer and Windows integration.

The test suite checks that the installer's language identifiers and native labels match the application catalog and that all four setup messages and six runtime-stage labels exist for every language. NSIS supplies 21 wizard translations; `installer/languages/Cantonese.nsh` and `Cantonese.nlf` supply written Cantonese. Keep the `.nlf` file encoded as UTF-8 with a BOM so NSIS reads its characters correctly. `/WX` rejects missing wizard strings during packaging. When changing installer languages, inspect the actual language picker and welcome/license pages in both variants, including Cantonese, Simplified/Traditional Chinese, Japanese, and Korean. Cancel before installation when reviewing on a development machine.

## Dependency checks

Restore both the application solution and the standalone formatting tool from their lock files. Review transitive packages as well as direct references. Check the dependency path with `dotnet nuget why` before overriding a version selected by a test runner.

```powershell
foreach ($project in 'VolturaWeekNumber.slnx', 'tools/CodeStyle/CodeStyle.csproj') {
    dotnet restore $project --locked-mode --force-evaluate --no-http-cache -p:NuGetAudit=true -p:NuGetAuditMode=all
    dotnet package list --project $project --no-restore --vulnerable --include-transitive
    dotnet package list --project $project --no-restore --deprecated --include-transitive
    dotnet package list --project $project --no-restore --outdated --include-transitive
}
```

Compare `global.json` with the supported SDK patches. Check both `artifacts/payload-*/VolturaWeekNumber.runtimeconfig.json` files and the portable archive. The standard configuration must request `LatestPatch`. Packaging reads the minimum for NSIS from that configuration and rejects either package below 10.0.16 or with mismatched Core and Desktop versions. Review this minimum when Microsoft publishes new security guidance. Check the workflow commit pins, NSIS, PSScriptAnalyzer and the signing tools separately. Dependabot checks NuGet, website test packages and GitHub Actions weekly.

## Website tests

From the repository root with Node.js 26 and npm installed, run the following in PowerShell. Browser binaries are only needed for testing.

```powershell
Push-Location tests/site
try {
    npm ci --ignore-scripts
    npm audit
    npm outdated
    npx --no-install playwright install chromium webkit firefox
    foreach ($engine in 'chromium', 'webkit', 'firefox') {
        $env:PW_BROWSER = $engine
        npm test
        if ($LASTEXITCODE) { throw "Website tests failed in $engine" }
    }
}
finally {
    Remove-Item Env:PW_BROWSER -ErrorAction SilentlyContinue
    Pop-Location
}
```

The tests render the layout and `_data/downloads.json` in memory. To check a published version, set `$env:WEEKNUMBER_SITE_URL = 'https://weeknumber.voltura.se'` before running the browser checks and remove that variable afterward. The checkout must match the release on the site. Browser tests verify links, displayed sizes, digests and all screenshot combinations. Download and verify the actual release files separately.

## Release a version

Run from the repository root on the branch intended for publication. Review `git status` first. The default command publishes and includes all unignored changes.

```powershell
pwsh -NoProfile -File .\scripts\release.ps1
```

To prepare a newer version locally without publishing, run this command with `$nextVersion` set to the intended stable version.

```powershell
pwsh -NoProfile -File .\scripts\release.ps1 -Version $nextVersion -PrepareOnly
```

Each component of `x.y.z` must be between 0 and 65534. `-KeyPath` defaults to `WEEKNUMBER_KEYPATH` in the current process environment. Open a new terminal after changing persistent environment variables. A missing key or a key inside the checkout stops publication.

The command checks GitHub releases and reuses a version in `version.json` that is newer than the existing stable version numbers (including reserved draft versions). Otherwise it prompts for a stable `x.y.z` version. An explicit `-Version` must also be newer. GitHub authentication/network errors stop the release instead of being treated as an absent release.

Notes live in `docs/releases/<version>.md`. Existing notes with meaningful content are reused. Missing or empty notes are created with the release heading, then opened in a separate Notepad++ instance. Notepad++ is discovered through `PATH` or its standard Program Files/local installation locations. Save your notes and close that separate window to continue. Heading-only or unsaved notes stop the command without staging, committing, or pushing; the notes file remains for editing and retrying.

After updating `version.json`, the script validates the signing key, builds/tests, packages once, and signs. Packaging signs and timestamps both installers using the certificate selected in `installer/signing.json` before their hashes are signed in the update manifest. The certificate and private key must be available in the current user's certificate store, and Windows SDK SignTool and the timestamp service must be available. The Voltura certificate is self-signed, so it is not automatically trusted by Windows. The script then stages **all current tracked and non-ignored untracked changes**, commits them as `Release <version>` if needed, pushes the current branch to `origin`, verifies the pushed commit, and publishes the five release assets. Review your working tree before running: existing code and installer edits are included. Push failures do not trigger an automatic pull, rebase, or force-push.

GitHub creates `v<version>` at the checked release commit if the tag does not exist; a matching existing tag is reused and a conflicting tag stops publication. No manual tag creation is needed. If an attempt fails before publication, fix the reported error and rerun: the pending version/notes and any existing release commit are reused. If GitHub publication itself fails, inspect the release first because GitHub may have accepted part of the request. Published versions are never overwritten.

Add `-PrepareOnly` to prepare version/notes and signed artifacts locally without staging, committing, pushing, or publishing. This still queries GitHub to validate the version. Edited files and generated artifacts remain available locally.

Add `-NoTests` to skip test execution, including the UI tests: `pwsh -NoProfile -File .\scripts\release.ps1 -NoTests`. Packaging still builds the application and creates and signs all release artifacts. Tests run by default. This option also works with `-Version`, `-KeyPath`, and `-PrepareOnly`.

The signing passphrase still comes from `VOLTURA_AIR_UPDATE_SIGNING_PASSPHRASE`. If unset, empty, or whitespace, it prompts securely. The passphrase and matching key are validated before building or packaging; signing reuses the unlocked key without a second prompt. Standalone `scripts/sign-update.ps1` retains its explicit `-KeyPath` parameter and the same passphrase behavior. Keep private keys outside the repository.

The release command compares the names and hashes of tracked and unignored files before and after packaging. It stops if the inputs change. After pushing it verifies that the remote branch tip equals the release commit. The website metadata is generated from the signed files. If testing prepared installers in a sandbox, publish the exact bytes tested or repeat the acceptance checks after repackaging.

## UI captures

Calendar export tests cover scope resolution, boundary weeks, regional/custom rules, iCalendar encoding, safe file replacement, and owned tray interactions. Set `VOLTURA_CALENDAR_REVIEW` to an artifact directory when running the tests to also write week/month/year/Unicode `.ics` samples and calendar layout captures. Before claiming compatibility with a calendar client, open a sample in a separate test calendar and verify the dates, all-day markers, free/busy behavior, and reminder state. Repeated-import handling belongs to the receiving client.

Use a separate profile so normal settings are unaffected. The capture writes the main window, default- and minimum-width Date span views, and Calendar year, month, and week views plus tray month, year, and decade views in light and dark themes, an icon review sheet, the application ICO, and DPI metadata, then exits. Captures use the isolated profile's language and calendar rules.

```powershell
$reviewRoot = Join-Path (Get-Location) 'artifacts/ui-review'
./apps/windows/bin/Release/net10.0-windows/VolturaWeekNumber.exe --isolated-test-mode "$reviewRoot/profile" --render-review "$reviewRoot/images"
```

The README screenshot is `docs/images/en/window-light.png`. Isolated review captures set the second Date span endpoint two weeks ahead to show a worked example. Normal app launches keep both dates at today.

## Display and idle diagnostics

For a monitor or TV/receiver reconnection check, launch with `--isolated-test-mode <absolute-profile-directory> --trace-dpi`. The profile's bounded `application.log` records display events, native and monitor DPI, WPF scale, bounds, and visibility without polling.

For a 90-second idle measurement:

```powershell
$reviewRoot = Join-Path (Get-Location) 'artifacts/ui-review'
./apps/windows/bin/Release/net10.0-windows/VolturaWeekNumber.exe --isolated-test-mode "$reviewRoot/idle-profile" --autostart --measure-idle "$reviewRoot/idle.json"
```

The report includes startup time, CPU, memory, handles, icon render count, and DPI awareness. This diagnostic launch does not register Windows autostart.

## Manual acceptance

Choose checks relevant to the changed behavior and record the build, environment, and observed result:

- **Calendar and appearance:** test date entry and invalid input, year boundaries, each calendar mode, all 22 language options, light/dark/high-contrast appearance, keyboard navigation, the always-on-top pin against other applications, custom icon transparency, and export/import dialogs.
- **Tray and notifications:** restart Explorer; reopen the window; activate a second instance; test notification clicks, Exit, startup/new-week notifications, sound settings, and Windows quiet mode. Resume across midnight and change the clock or time zone.
- **One-time tray placement:** in a disposable Windows 11 profile, compare visible application-icon coordinates with `UIOrderList` order, then verify that the helper moves only WeekNumber's identifier to the rightmost end. Check the attempt marker and confirm another launch preserves the user's subsequent order, including after a failed attempt. Saved-order verification does not prove visible relocation: allow Explorer to apply or discard it naturally, without restarting Explorer/Windows or requesting a restart for this check. Placement is disabled in isolated test/review mode; automated registry tests use temporary keys and injected failures.
- **Displays:** move the window and taskbar between different DPI displays, change the primary monitor, disconnect/reconnect a display, and power-cycle relevant TV/receiver hardware. Check scale, icon sharpness, visible placement, and manual window sizing.
- **Installation:** use a clean Windows Sandbox or VM for both installer wizards, missing-runtime download, UAC cancellation, offline failure, reboot-required outcomes, autostart, upgrade, and uninstall with and without settings removal. Check the portable ZIP separately.
- **Updates:** test a real installed-version upgrade with authorized signed release metadata, both package variants, failure/retry behavior, and settings retention. With Always on top enabled, verify that starting setup hides the main window and tray calendar, and cancellation restores the main window and its saved pin setting. Launch both installer variants with `/AUTOUPDATE` against an older pinned app: the wizard must appear on top without a preliminary language picker. A normal manual launch must still offer the language picker. After upgrading, restart and open About before checking online: the already-installed package must not produce an error or an install action. Then check online and confirm the latest-version message. Cancel setup and confirm it can be reopened. Confirm that portable copies use manual updates.

Generated output belongs under ignored `artifacts/`; retain only intentional documentation images in Git. A passing automated suite does not establish hardware or operating-system acceptance.

### Tray calendar

#### Imported events

Import buttons in the tray calendar and main calendar browser open a themed chooser for a local `.ics` file or an HTTP/HTTPS calendar address. File selection uses the native picker. Web imports download a snapshot with a 30-second timeout, at most five redirects, and a 10 MiB limit on downloaded content, including decompressed or chunked responses. Event dots and details are tray-only. **Calendars…** in the tray and event form lists import sources and offers replacement and removal from either source type. Identical content is rejected as already imported; replacement is explicit and retains the source identity. Settings exports do not include calendar data.

Focused URL-import tests cover address validation, query preservation, Unicode content, duplicate imports, replacement, restart persistence, HTTP errors, cancellation, and declared/streamed size limits without opening windows. Manually check the source chooser in light/dark/high-contrast themes, keyboard file and URL selection, and failed URL imports from both calendar windows. URL-import work does not run automated UI reviews or restart the user's app.

Successful file imports, URL imports, and replacements show a localized confirmation using the themed calendar message window after saving. Cancellation and failed imports do not show success. Event details use pages of ten events to bound UI construction and text layout. Calendar persistence runs off the UI thread; shutdown cancels downloads and waits for active calendar operations before disposing the store or closing their owners. Event queries are serialized, with canceled queued requests skipped. Damaged saved sources are isolated from healthy calendars and remain listed with an error and a removal action in the calendar manager.

Recurrence validation also conservatively bounds the intermediate BY-part expansion to 10,000 candidates per interval and 1,000,000 estimated candidates across the checked intervals per source, including exception rules and negative BYSETPOS. Complex schedules may report the limit even when their final occurrence count is small.

Explicit recurrence-period endpoints are indexed once per event during each query, preserving the first matching endpoint without repeated scans. Retained calendar text has a combined 50 MiB UTF-16 limit, checked on import, replacement, and loading saved sources. Replacement excludes the old source from that budget. Saved sources exceeding the budget remain on disk and appear with the existing limit error in the calendar manager.

Automated import coverage includes revisions, exclusions, moved and cancelled events, date-line and daylight saving transitions, floating times, duration and all-day overlap. Storage tests cover failed replacement, partial downloads, damaged UTF-8, saved content digests and restart persistence. Inputs are limited to 10 MiB and 20,000 event components per file, 100 sources and 10,000 evaluated occurrences per range. The engine can prune expired rules without dropping later additions or exceptions. It advances simple daily and weekly schedules by whole intervals while preserving elapsed duration. A conservative limit of 10,000 recurrence intervals per source bounds the remaining traversal, including exception rules. Excessive or unsupported sources produce a named error while healthy sources remain visible. Replacement preflight also checks the aggregate occurrence budget. Sources are stored atomically beneath the selected profile's `Calendars` directory.

Set `VOLTURA_CALENDAR_REVIEW` to an ignored artifact directory when running import UI tests for event-dot and detail captures. Check long titles/descriptions, multiple sources, all-day and midnight events, light/dark/high-contrast appearance, keyboard navigation, and localized labels. On real Explorer, verify unpinned focus transfers between both windows, owned dialogs and menus, outside dismissal, Escape while pinned, dragging, repeated tray clicks, and placement at both screen edges on mixed-DPI monitors. Native input and physical monitor checks remain manual acceptance gates.

Left-click the tray icon to toggle the flyout; outside click dismisses it unless pinned; Escape always dismisses it. Every opening starts at the current month. Click the heading to browse months, then decades. Up/down moves one month, one year, or one decade according to the current view. Today always returns to the current month. Muted months and years remain selectable and open their actual period.

Verify second-click dismissal without reopening, rapid clicks, keyboard tray activation, and the overflow tray. Check selectable next-year months and years before/after the decade, all calendar rules, midnight/resume refresh, and placement beside taskbars on mixed-DPI monitors. Confirm the main calendar keeps its independent browsing state. Render-review writes `tray-calendar-{month,year,decade}-{light,dark}.png`; captures and automated tests do not replace real Explorer input and display checks.

Clicking a day selects it with an outline while today keeps its filled highlight. The calendar pin is independent of the main window pin and remains set for the app session, including when the flyout is hidden and reopened. Verify pinned outside-click behavior, explicit dismissal, unpinning, and selection across navigation. Selected/pinned captures are saved as `tray-calendar-selected-{light,dark}.png`.

## Release site and regression checks

The Windows workflow restores locked packages, builds Release and runs the suite on pull requests and pushes to main. Run the release script on the branch that will reach main. The release step writes the exact package names, decimal sizes and SHA-256 digests to _data/downloads.json. Use the same signed files for publication. GitHub Pages renders index.html with the default layout from main.

Verify the public download links, update manifest and both installed variants against the published assets. Check the ISO year boundary, calendar copy fallback, keyboard dismissal, English and Swedish text, light and dark screenshots, small screens and the import and export links. To refresh screenshots, use the isolated UI capture in each language and copy the matching window, calendar-month, tray-calendar-month and date-span PNGs for both themes to docs/images/en and docs/images/sv.
