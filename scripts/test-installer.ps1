param([string]$ShellPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
# Exercise UTF-8 journals in a path outside the legacy Windows ANSI code page.
$test = Join-Path $root ('artifacts\installer-tests\' + [Guid]::NewGuid().ToString('N') + '-' + [char]0x65E5)

New-Item -ItemType Directory -Path $test -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $test '.voltura-installer-test'), 'Isolated maintenance test')

$payload = Join-Path $root 'artifacts\payload-standard'
$version = (Get-Content (Join-Path $root 'version.json') -Raw | ConvertFrom-Json).version
$setup = Join-Path $root "artifacts\publish\VolturaWeekNumber-Setup-$version-win-x64.exe"
$helper = Join-Path $root 'installer\maintain.ps1'
$target = Join-Path $test 'VolturaWeekNumber'
$control = Join-Path $test '.VolturaWeekNumber-maintenance'
$recovery = Join-Path $control 'RecoveryUninstall.exe'
$testData = Join-Path $test 'Voltura\WeekNumber'
$testSettings = Join-Path $testData 'settings.json'
$unicodeName = 'notice-' + [char]0x65E5 + '.txt'
$shell = if ($ShellPath)
{
    $ShellPath
}
else
{
    (Get-Process -Id $PID).Path
}
$variant = 'standard'
$checks = [Collections.Generic.List[string]]::new()

function New-TestEntry([string]$directory, [string]$name)
{
    $path = Join-Path $directory $name

    [IO.File]::WriteAllText($path, 'Payload test file')

    return @{
        path = $name
        size = (Get-Item -LiteralPath $path).Length
        sha256 = (Get-FileHash -LiteralPath $path).Hash
    }
}

function Prepare-TestPayload([string]$source, [string]$name)
{
    $prepared = Join-Path $test $name

    Copy-Item -LiteralPath $source -Destination $prepared -Recurse

    $manifestPath = Join-Path $prepared 'payload.json'
    $originalEntries = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
    $originalEntries = @($originalEntries) + @(New-TestEntry $prepared $unicodeName)

    [IO.File]::WriteAllText($manifestPath, (ConvertTo-Json -InputObject $originalEntries -Depth 4))

    # The maintenance helper copies/verifies this fixture; it never executes it.

    $uninstallerPath = Join-Path $prepared 'Uninstall.exe'

    [IO.File]::WriteAllBytes($uninstallerPath, [byte[]](77, 90, 1, 2, 3, 4))
    & $shell `
        -NoProfile `
        -NonInteractive `
        -ExecutionPolicy Bypass `
        -File (Join-Path $root 'installer\prepare-payload.ps1') `
        -Payload $prepared

    if ($LASTEXITCODE)
    {
        throw 'NSIS payload preparation failed.'
    }

    $preparedEntries = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json

    if (@($preparedEntries).Count -ne (@($originalEntries).Count + 1) -or
        $unicodeName -notin $preparedEntries.path)
    {
        throw 'Prepared manifest entry count changed.'
    }

    foreach ($entry in $preparedEntries)
    {
        if (-not $entry.path -or
            -not $entry.sha256 -or
            $null -eq $entry.size)
        {
            throw 'Prepared manifest contains a wrapped or incomplete entry.'
        }
    }

    $uninstallerEntry = @($preparedEntries | Where-Object path -eq 'Uninstall.exe')

    if ($uninstallerEntry.Count -ne 1 -or
        $uninstallerEntry[0].sha256 -ne (Get-FileHash -LiteralPath $uninstallerPath).Hash)
    {
        throw 'Generated uninstaller hash missing.'
    }

    $checks.Add("NSIS manifest preparation: $name")

    return $prepared
}

$payload = Prepare-TestPayload $payload 'prepared-standard'

function Run-Maintenance([string]$mode, [string]$failure = '', [switch]$RemoveSettings)
{
    $arguments = @(
        '-NoProfile',
        '-NonInteractive',
        '-ExecutionPolicy',
        'Bypass',
        '-File',
        $helper,
        '-Mode',
        $mode,
        '-Payload',
        $payload,
        '-SetupPath',
        $setup,
        '-TestRoot',
        $test,
        '-Variant',
        $variant)

    if ($failure)
    {
        $arguments += @('-FailurePoint', $failure)
    }

    if ($RemoveSettings)
    {
        $arguments += '-RemoveSettings'
    }

    & $shell @arguments

    return $LASTEXITCODE
}

$manifestPath = Join-Path $payload 'payload.json'
$preparedManifest = [IO.File]::ReadAllText($manifestPath)
$entries = $preparedManifest | ConvertFrom-Json
$alias = $entries | Where-Object path -eq 'Ical.Net.dll' | ConvertTo-Json | ConvertFrom-Json
$alias.path = '.\Ical.Net.dll'
$badManifests = [ordered]@{
    'missing uninstaller' = @($entries | Where-Object path -ne 'Uninstall.exe')
    'missing calendar library' = @($entries | Where-Object path -ne 'Ical.Net.dll')
    'installed app marked portable' = @($entries) + @(New-TestEntry $payload 'portable.marker')
    'duplicate path alias' = @($entries) + @($alias)
}

foreach ($case in $badManifests.Keys)
{
    [IO.File]::WriteAllText($manifestPath, (ConvertTo-Json -InputObject $badManifests[$case] -Depth 4))

    if ((Run-Maintenance 'Install') -eq 0 -or (Test-Path -LiteralPath $target))
    {
        throw "Accepted malformed payload: $case."
    }

    $checks.Add("Reject $case before installation")
}

[IO.File]::WriteAllText($manifestPath, $preparedManifest)

if ((Run-Maintenance 'Install' 'AfterPromotion') -eq 0 -or
    (Test-Path -LiteralPath $target))
{
    throw 'Fresh installation rollback failed.'
}

$checks.Add('Fresh installation rollback')

if ((Run-Maintenance 'Install') -ne 0 -or
    -not (Test-Path -LiteralPath (Join-Path $target $unicodeName)))
{
    throw 'Fresh isolated installation failed.'
}

$checks.Add('Fresh installation, UTF-8 manifest and health check')

$original = (Get-FileHash -LiteralPath (Join-Path $target 'VolturaWeekNumber.exe')).Hash

foreach ($point in @('AfterBackup', 'AfterPromotion', 'AfterHealth', 'AfterRegistration'))
{
    if ((Run-Maintenance 'Install' $point) -eq 0)
    {
        throw "Expected failure at $point."
    }

    if ((Get-FileHash -LiteralPath (Join-Path $target 'VolturaWeekNumber.exe')).Hash -ne $original)
    {
        throw "Rollback failed at $point."
    }

    if (Test-Path -LiteralPath (Join-Path $test '.VolturaWeekNumber-maintenance\journal.json'))
    {
        throw "Journal not closed at $point."
    }

    $checks.Add("Rollback after $point")
}

if ((Run-Maintenance 'Install') -ne 0)
{
    throw 'Upgrade failed.'
}

$checks.Add('Upgrade and health check')

$rollbackOnly = Join-Path $target 'rollback-only.txt'

[IO.File]::WriteAllText($rollbackOnly, 'Only the previous installation contains this file.')

if ((Run-Maintenance 'Install' 'AfterCommit') -eq 0 -or
    (Test-Path -LiteralPath $rollbackOnly) -or
    (Get-FileHash -LiteralPath (Join-Path $target 'VolturaWeekNumber.exe')).Hash -ne $original -or
    (Test-Path -LiteralPath (Join-Path $test '.VolturaWeekNumber-maintenance\journal.json')))
{
    throw 'Committed upgrade rolled back instead of completing backup cleanup.'
}

$checks.Add('Keep the new installation after a committed upgrade failure')

$cleanPayload = $payload
$payload = Join-Path $test 'corrupt-payload'

Copy-Item -LiteralPath $cleanPayload -Destination $payload -Recurse
[IO.File]::AppendAllText((Join-Path $payload 'VolturaWeekNumber.dll'), 'corrupted')

if ((Run-Maintenance 'Install') -eq 0)
{
    throw 'Corrupt payload must be rejected.'
}

if ((Get-FileHash -LiteralPath (Join-Path $target 'VolturaWeekNumber.exe')).Hash -ne $original)
{
    throw 'Corrupt payload changed installed application.'
}

$checks.Add('Reject corrupt payload before stopping or replacing installation')

foreach ($keepMarker in @($true, $false))
{
    $backup = Join-Path $test ('.VolturaWeekNumber-backup-' + [Guid]::NewGuid().ToString('N'))
    $stage = Join-Path $test ('.VolturaWeekNumber-stage-' + [Guid]::NewGuid().ToString('N'))

    New-Item -ItemType Directory -Path $backup | Out-Null
    [IO.File]::WriteAllText((Join-Path $backup 'remaining.txt'), 'Partially removed backup')

    if ($keepMarker)
    {
        Copy-Item -LiteralPath (Join-Path $target 'installation.marker') -Destination $backup
    }

    $journal = [ordered]@{
        Mode = 'Install'
        Stage = $stage
        Backup = $backup
        HadPrevious = $true
        PreviousVariant = 'standard'
        Phase = 'Committed'
    }
    $journalPath = Join-Path $test '.VolturaWeekNumber-maintenance\journal.json'

    [IO.File]::WriteAllText($journalPath, ($journal | ConvertTo-Json))

    # The corrupt payload stops the next install after recovery, so a fresh install
    # cannot conceal damage caused by restoring the incomplete backup.

    if ((Run-Maintenance 'Install') -eq 0 -or
        (Get-FileHash -LiteralPath (Join-Path $target 'VolturaWeekNumber.exe')).Hash -ne $original -or
        (Test-Path -LiteralPath $backup) -or
        (Test-Path -LiteralPath $journalPath))
    {
        throw "Interrupted backup cleanup damaged the installed application (marker: $keepMarker)."
    }

    $checks.Add("Recover partial backup cleanup without rollback (marker: $keepMarker)")
}

$payload = $cleanPayload
$backup = Join-Path $test ('.VolturaWeekNumber-backup-' + [Guid]::NewGuid().ToString('N'))
$stage = Join-Path $test ('.VolturaWeekNumber-stage-' + [Guid]::NewGuid().ToString('N'))

Move-Item -LiteralPath $target -Destination $backup

$journal = [ordered]@{
    Mode = 'Install'
    Stage = $stage
    Backup = $backup
    HadPrevious = $true
    PreviousVariant = 'standard'
    Phase = 'Staged'
}

[IO.File]::WriteAllText(
    (Join-Path $test '.VolturaWeekNumber-maintenance\journal.json'),
    ($journal | ConvertTo-Json))

if ((Run-Maintenance 'Install') -ne 0)
{
    throw 'Interrupted upgrade recovery failed.'
}

$checks.Add('Recover an interrupted upgrade from its journal')

New-Item -ItemType Directory -Path $testData -Force | Out-Null
[IO.File]::WriteAllText($testSettings, 'Keep me by default')
[IO.File]::WriteAllText($recovery, 'Old recovery uninstaller')

if ((Run-Maintenance 'Uninstall') -ne 0 -or (Test-Path -LiteralPath $target) -or
    (Test-Path -LiteralPath $recovery) -or -not (Test-Path -LiteralPath $testSettings))
{
    throw 'Uninstall failed.'
}

$checks.Add('Remove owned installation and recovery copy while retaining user settings by default')

if ((Run-Maintenance 'Install') -ne 0)
{
    throw 'Setup for interrupted removal failed.'
}

$backup = Join-Path $test ('.VolturaWeekNumber-backup-' + [Guid]::NewGuid().ToString('N'))

Move-Item -LiteralPath $target -Destination $backup
Remove-Item -LiteralPath (Join-Path $backup 'installation.marker')

$journal = [ordered]@{
    Mode = 'Uninstall'
    Stage = $stage
    Backup = $backup
    HadPrevious = $true
    PreviousVariant = 'standard'
    Phase = 'Removing'
}

[IO.File]::WriteAllText(
    (Join-Path $test '.VolturaWeekNumber-maintenance\journal.json'),
    ($journal | ConvertTo-Json))

if ((Run-Maintenance 'Uninstall') -ne 0 -or
    (Test-Path -LiteralPath $backup) -or -not (Test-Path -LiteralPath $testSettings))
{
    throw 'Interrupted partial removal did not complete.'
}

$checks.Add('Finish interrupted partial removal without restoring incomplete files')

if ((Run-Maintenance 'Install') -ne 0)
{
    throw 'Setup for settings removal failed.'
}

$held = [IO.File]::Open($testSettings, 'Open', 'Read', 'None')

try
{
    if ((Run-Maintenance 'Uninstall' -RemoveSettings) -eq 0 -or
        -not (Test-Path -LiteralPath $journalPath) -or -not (Test-Path -LiteralPath $recovery))
    {
        throw 'A locked settings file should leave removal recoverable.'
    }

    $pending = [IO.File]::ReadAllText($journalPath) | ConvertFrom-Json

    if ($pending.Phase -ne 'Removing' -or $pending.RemoveSettings -ne $true)
    {
        throw 'Removal journal lost the user choice.'
    }
}
finally
{
    $held.Dispose()
}

if ((Run-Maintenance 'Uninstall') -ne 0 -or
    (Test-Path -LiteralPath $testData) -or (Test-Path -LiteralPath $journalPath) -or
    (Test-Path -LiteralPath $recovery))
{
    throw 'A removal retry should honor the prior selection and clean up recovery files.'
}

$checks.Add('Retry locked settings removal using the saved uninstall choice')

$payload = Prepare-TestPayload (Join-Path $root 'artifacts\payload-full') 'prepared-full'
$setup = Join-Path $root "artifacts\publish\VolturaWeekNumber-Setup-$version-win-x64-full.exe"
$variant = 'full'

if ((Run-Maintenance 'Install') -ne 0)
{
    throw 'Full offline payload installation failed.'
}

if ([IO.File]::ReadAllText((Join-Path $target 'package.variant')).Trim() -ne 'full')
{
    throw 'Full installer variant was not retained.'
}

$checks.Add('Full offline payload installation and health check')

if ((Run-Maintenance 'Uninstall') -ne 0)
{
    throw 'Full offline payload uninstall failed.'
}

$checks.Add('Full offline payload uninstall')
New-Item -ItemType Directory -Path $target | Out-Null
[IO.File]::WriteAllText((Join-Path $target 'unrelated.txt'), 'preserve')

if ((Run-Maintenance 'Install') -eq 0)
{
    throw 'Unowned target must be rejected.'
}

if ([IO.File]::ReadAllText((Join-Path $target 'unrelated.txt')) -ne 'preserve')
{
    throw 'Unrelated file changed.'
}

$checks.Add('Reject unowned existing directory')

# Even an owned target must survive an inconsistent journal. A failed
# recovery must preserve the evidence for retry or diagnosis.

$marker = Join-Path $target 'installation.marker'

[IO.File]::WriteAllText($marker, 'VolturaWeekNumber.Installation.v1')

$journal.Mode = 'Damaged'
$journal.Phase = 'Promoted'
$journal.HadPrevious = $false

[IO.File]::WriteAllText($journalPath, ($journal | ConvertTo-Json))

if ((Run-Maintenance 'Uninstall') -eq 0 -or -not (Test-Path -LiteralPath $journalPath) -or
    -not (Test-Path -LiteralPath $marker))
{
    throw 'An invalid maintenance journal changed the installation.'
}

$checks.Add('Reject inconsistent journal before any file moves')

$report = [ordered]@{
    passed = $checks.Count
    checks = @($checks)
    shell = $shell
    root = $test
    utc = [DateTimeOffset]::UtcNow.ToString('O')
}

[IO.File]::WriteAllText(
    (Join-Path $root 'artifacts\installer-test-results.json'),
    ($report | ConvertTo-Json -Depth 4))
$checks | Write-Output
