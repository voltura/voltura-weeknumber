param(
    [ValidateSet('Install', 'Uninstall')][string]$Mode = 'Install',
    [string]$Payload,
    [ValidateSet('standard', 'full')][string]$Variant = 'standard',
    [string]$SetupPath,
    [string]$TestRoot,
    [ValidateSet('', 'AfterBackup', 'AfterPromotion', 'AfterHealth', 'AfterRegistration', 'AfterCommit')][string]$FailurePoint = '',
    [switch]$RemoveSettings
)
$ErrorActionPreference = 'Stop'

Set-StrictMode -Version Latest

$product = 'VolturaWeekNumber'
$registryPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\VolturaWeekNumber'
$base = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs'

if ($TestRoot)
{
    $base = [IO.Path]::GetFullPath($TestRoot)

    if (-not (Test-Path -LiteralPath (Join-Path $base '.voltura-installer-test') -PathType Leaf))
    {
        throw 'Test root must have an explicit test marker.'
    }
}

$target = [IO.Path]::GetFullPath((Join-Path $base $product))
$control = Join-Path $base '.VolturaWeekNumber-maintenance'
$journalPath = Join-Path $control 'journal.json'
$recovery = Join-Path $control 'RecoveryUninstall.exe'
$markerText = 'VolturaWeekNumber.Installation.v1'
$script:transaction = $null
$script:completedRemoval = $false
$script:restartPrevious = $false

function Assert-OwnedPath([string]$path, [ValidateSet('stage', 'backup')][string]$Kind)
{
    $resolved = [IO.Path]::GetFullPath($path)

    if ([IO.Path]::GetDirectoryName($resolved) -ne [IO.Path]::GetFullPath($base).TrimEnd('\'))
    {
        throw 'Maintenance path escaped installation parent.'
    }

    if ([IO.Path]::GetFileName($resolved) -notmatch '^\.VolturaWeekNumber-(stage|backup)-[a-f0-9]{32}\z' -or
        ($Kind -and $Kind -ne $Matches[1]))
    {
        throw 'Unrecognized maintenance directory.'
    }
}

function Assert-Transaction($tx)
{
    # Unknown or inconsistent journal entries cannot authorize a rollback.
    if ($tx.Mode -notin @('Install', 'Uninstall') -or $tx.HadPrevious -isnot [bool] -or
        $tx.PreviousVariant -notin @('standard', 'full') -or
        ($tx.PSObject.Properties['RemoveSettings'] -and $tx.RemoveSettings -isnot [bool]))
    {
        throw 'Invalid maintenance journal.'
    }

    $phases = if ($tx.Mode -eq 'Install')
    {
        @('Preparing', 'Staged', 'Promoting', 'Promoted', 'Healthy', 'Registered', 'Committed', 'Restoring')
    }
    else
    {
        @('Preparing', 'Removing', 'Restoring')
    }

    if ($tx.Phase -notin $phases -or ($tx.Phase -in @('Restoring', 'Removing') -and -not $tx.HadPrevious))
    {
        throw 'Invalid maintenance phase.'
    }

    Assert-OwnedPath $tx.Stage -Kind 'stage'
    Assert-OwnedPath $tx.Backup -Kind 'backup'
}

function Assert-NoLinks([string]$path)
{
    if (-not (Test-Path -LiteralPath $path))
    {
        return
    }

    $node = Get-Item -LiteralPath $path -Force

    if ($node.Attributes -band [IO.FileAttributes]::ReparsePoint)
    {
        throw 'Linked installation directories are not supported.'
    }

    foreach ($child in Get-ChildItem -LiteralPath $path -Force -Recurse)
    {
        if ($child.Attributes -band [IO.FileAttributes]::ReparsePoint)
        {
            throw 'Linked installation files are not supported.'
        }
    }
}

function Assert-Installation([string]$path)
{
    Assert-NoLinks $path

    $marker = Join-Path $path 'installation.marker'

    if (-not (Test-Path -LiteralPath $marker -PathType Leaf) -or
        [IO.File]::ReadAllText($marker).Trim() -ne $markerText)
    {
        throw 'The existing directory is not an owned Voltura WeekNumber installation.'
    }
}

function Remove-Owned([string]$path)
{
    Assert-OwnedPath $path
    Assert-NoLinks $path

    if (Test-Path -LiteralPath $path)
    {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}

function Write-Journal
{
    $temporary = $journalPath + '.pending'

    [IO.File]::WriteAllText($temporary, ($script:transaction | ConvertTo-Json -Depth 8))

    if (Test-Path -LiteralPath $journalPath)
    {
        [IO.File]::Replace($temporary, $journalPath, [NullString]::Value)
    }
    else
    {
        [IO.File]::Move($temporary, $journalPath)
    }
}

function Stop-OwnedProcess
{
    $expected = Join-Path $target 'VolturaWeekNumber.exe'

    foreach ($process in Get-Process -Name VolturaWeekNumber -ErrorAction SilentlyContinue)
    {
        # A concurrent health check or portable copy can exit between reads.
        $processPath = $process.Path

        if ($processPath -and [IO.Path]::GetFullPath($processPath) -eq $expected -and -not $process.HasExited)
        {
            if ($Mode -eq 'Install')
            {
                $script:restartPrevious = $true
            }

            Stop-Process -InputObject $process -Force

            if (-not $process.WaitForExit(15000))
            {
                throw 'The installed application did not stop.'
            }
        }
    }
}

function Register-Installation([string]$installVariant)
{
    if ($TestRoot)
    {
        return
    }

    $version = (Get-Item -LiteralPath (Join-Path $target 'VolturaWeekNumber.exe')).VersionInfo.ProductVersion.Split('+')[0]

    New-Item -Path $registryPath -Force | Out-Null

    $values = @{

        DisplayName = 'Voltura WeekNumber'
        DisplayVersion = $version
        Publisher = 'Voltura AB'
        InstallLocation = $target
        UninstallString = ('"' + (Join-Path $target 'Uninstall.exe') + '"')
        ModifyPath = ('"' + (Join-Path $target 'Maintenance.exe') + '"')
        DisplayIcon = (Join-Path $target 'VolturaWeekNumber.exe')
        PackageVariant = $installVariant
        URLInfoAbout = 'https://github.com/voltura/voltura-weeknumber'
    }

    foreach ($name in $values.Keys)
    {
        New-ItemProperty -Path $registryPath -Name $name -Value $values[$name] -PropertyType String -Force |
            Out-Null
    }

    New-ItemProperty -Path $registryPath -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null

    Sync-StartMenuShortcut
}

function Sync-StartMenuShortcut([switch]$Remove)
{
    if ($TestRoot)
    {
        return
    }

    $startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Voltura WeekNumber.lnk'
    $expected = Join-Path $target 'VolturaWeekNumber.exe'
    $exists = Test-Path -LiteralPath $startMenu -PathType Leaf

    if ($Remove -and -not $exists)
    {
        return
    }

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $null

    try
    {
        $shortcut = $shell.CreateShortcut($startMenu)

        if ($exists -and (-not $shortcut.TargetPath -or [IO.Path]::GetFullPath($shortcut.TargetPath) -ne $expected))
        {
            return
        }

        if ($Remove)
        {
            Remove-Item -LiteralPath $startMenu -Force

            return
        }

        $shortcut.TargetPath = $expected
        $shortcut.WorkingDirectory = $target

        $shortcut.Save()
    }
    finally
    {
        if ($shortcut)
        {
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut)
        }

        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
    }
}

function Restore-Transaction
{
    if (-not $script:transaction)
    {
        return
    }

    $tx = $script:transaction

    if ($tx.Mode -eq 'Install' -and $tx.Phase -eq 'Committed')
    {
        # Backup deletion may already be partial. Keep the healthy installed target.
        Remove-Owned $tx.Backup
        Remove-Item -LiteralPath $journalPath -Force

        return
    }

    if ($tx.Mode -eq 'Uninstall' -and $tx.Phase -eq 'Removing')
    {
        Complete-Removal $tx
        Remove-Item -LiteralPath $journalPath -Force

        $script:completedRemoval = $true

        return
    }

    if (Test-Path -LiteralPath $tx.Backup)
    {
        Assert-Installation $tx.Backup
        Stop-OwnedProcess

        if (Test-Path -LiteralPath $target)
        {
            Assert-Installation $target

            if (Test-Path -LiteralPath $tx.Stage)
            {
                throw 'Rollback staging directory is already occupied.'
            }

            # Keep the failed payload under its journaled name. Cleanup may
            # need another attempt, but should not hold up the old installation.

            Move-Item -LiteralPath $target -Destination $tx.Stage
        }

        $tx.Phase = 'Restoring'

        Write-Journal
        Move-Item -LiteralPath $tx.Backup -Destination $target
    }

    if ($tx.Phase -eq 'Restoring' -or
        ($tx.Mode -eq 'Uninstall' -and $tx.HadPrevious -and $tx.Phase -eq 'Preparing'))
    {
        Assert-Installation $target
        Register-Installation $tx.PreviousVariant

        if ($tx.Mode -eq 'Uninstall' -and (Test-Path -LiteralPath $recovery))
        {
            Remove-Item -LiteralPath $recovery -Force
        }
    }
    elseif (-not $tx.HadPrevious -and $tx.Phase -in @('Promoting', 'Promoted', 'Healthy', 'Registered'))
    {
        if (Test-Path -LiteralPath $target)
        {
            Assert-Installation $target
            Stop-OwnedProcess
            Move-Item -LiteralPath $target -Destination $tx.Stage
            Remove-Owned $tx.Stage
        }

        Sync-StartMenuShortcut -Remove

        if (-not $TestRoot -and (Test-Path $registryPath))
        {
            Remove-Item -LiteralPath $registryPath -Recurse -Force
        }
    }

    if (Test-Path -LiteralPath $tx.Stage)
    {
        Remove-Owned $tx.Stage
    }

    Remove-Item -LiteralPath $journalPath -Force -ErrorAction SilentlyContinue
}

function Complete-Removal($tx)
{
    # Removal is forward-recoverable once deletion starts; never restore a partial directory.
    # Older journals lack this choice. Preserve user data in that case.
    if ($tx.PSObject.Properties['RemoveSettings'] -and $tx.RemoveSettings)
    {
        $dataRoot = if ($TestRoot)
        {
            $base
        }
        else
        {
            [Environment]::GetFolderPath('LocalApplicationData')
        }
        $parent = Join-Path $dataRoot 'Voltura'
        $data = Join-Path $parent 'WeekNumber'

        if ((Test-Path -LiteralPath $parent) -and
            ((Get-Item -LiteralPath $parent -Force).Attributes -band [IO.FileAttributes]::ReparsePoint))
        {
            throw 'Linked data directories are not supported.'
        }

        Assert-NoLinks $data

        if (Test-Path -LiteralPath $data)
        {
            Remove-Item -LiteralPath $data -Recurse -Force
        }
    }

    Remove-Owned $tx.Backup

    if (-not $TestRoot)
    {
        Sync-StartMenuShortcut -Remove

        $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        $expectedCommand = '"' + (Join-Path $target 'VolturaWeekNumber.exe') + '" --autostart'
        # Windows PowerShell 5.1 throws a terminating error from Get-ItemPropertyValue
        # for a missing value even with -ErrorAction SilentlyContinue.
        $runValues = Get-ItemProperty -Path $run -ErrorAction SilentlyContinue
        $entry = if ($runValues -and $runValues.PSObject.Properties['Voltura WeekNumber'])
        {
            $runValues.'Voltura WeekNumber'
        }

        if ($entry -eq $expectedCommand)
        {
            Remove-ItemProperty -Path $run -Name 'Voltura WeekNumber'
        }

        # Keep recovery registered until shortcut and startup cleanup succeed.

        if (Test-Path -LiteralPath $registryPath)
        {
            Remove-Item -LiteralPath $registryPath -Recurse -Force
        }
    }

    if (Test-Path -LiteralPath $recovery)
    {
        Remove-Item -LiteralPath $recovery -Force
    }
}

function Fail-At([string]$point)
{
    if ($FailurePoint -eq $point)
    {
        throw ('Controlled maintenance failure: ' + $point)
    }
}

try
{
    New-Item -ItemType Directory -Path $base -Force | Out-Null
    Assert-NoLinks $control
    New-Item -ItemType Directory -Path $control -Force | Out-Null

    $lock = [IO.File]::Open((Join-Path $control 'maintenance.lock'), 'OpenOrCreate', 'ReadWrite', 'None')

    if (Test-Path -LiteralPath $journalPath)
    {
        if ((Get-Item -LiteralPath $journalPath).Length -gt 65536)
        {
            throw 'Invalid maintenance journal.'
        }

        # Write-Journal emits UTF-8 even on Windows PowerShell 5.1.

        $pending = [IO.File]::ReadAllText($journalPath) | ConvertFrom-Json

        Assert-Transaction $pending

        $script:transaction = $pending

        Restore-Transaction

        if ($script:completedRemoval -and $Mode -eq 'Uninstall')
        {
            exit 0
        }

        $script:transaction = $null
    }

    $hadPrevious = Test-Path -LiteralPath $target

    if ($hadPrevious)
    {
        Assert-Installation $target
    }

    $stage = Join-Path $base ('.VolturaWeekNumber-stage-' + [Guid]::NewGuid().ToString('N'))
    $backup = Join-Path $base ('.VolturaWeekNumber-backup-' + [Guid]::NewGuid().ToString('N'))
    $previousVariant = 'standard'

    if ($hadPrevious -and
        (Test-Path -LiteralPath (Join-Path $target 'package.variant')))
    {
        $previousVariant = [IO.File]::ReadAllText((Join-Path $target 'package.variant')).Trim()
    }

    if ($previousVariant -notin @('standard', 'full'))
    {
        throw 'Invalid installed package variant.'
    }

    $script:transaction = [pscustomobject][ordered]@{
        Mode = $Mode
        Stage = $stage
        Backup = $backup
        HadPrevious = [bool]$hadPrevious
        PreviousVariant = $previousVariant
        RemoveSettings = [bool]$RemoveSettings
        Phase = 'Preparing'
    }

    Write-Journal

    if ($Mode -eq 'Uninstall')
    {
        if (-not $hadPrevious)
        {
            throw 'No owned installation found.'
        }

        Stop-OwnedProcess
        Copy-Item -LiteralPath (Join-Path $target 'Uninstall.exe') -Destination $recovery -Force

        if (-not $TestRoot)
        {
            New-ItemProperty -Path $registryPath -Name UninstallString -Value ('"' + $recovery + '"') -PropertyType String -Force |
                Out-Null
        }

        Move-Item -LiteralPath $target -Destination $backup

        $script:transaction.Phase = 'Removing'

        Write-Journal
        Complete-Removal $script:transaction
    }
    else
    {
        if (-not $Payload -or -not $SetupPath)
        {
            throw 'Payload and original installer are required.'
        }

        Assert-NoLinks $Payload

        $manifestFile = Join-Path $Payload 'payload.json'

        if ((Get-Item -LiteralPath $manifestFile).Length -gt 1048576)
        {
            throw 'Payload manifest too large.'
        }

        $manifest = [IO.File]::ReadAllText($manifestFile) | ConvertFrom-Json

        New-Item -ItemType Directory -Path $stage | Out-Null

        $seen = @{
        }

        foreach ($entry in $manifest)
        {
            $relative = ([string]$entry.path).Replace('/', '\')

            foreach ($part in $relative.Split('\'))
            {
                if (-not $part -or $part.EndsWith('.') -or $part.EndsWith(' ') -or
                    $part.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0)
                {
                    throw 'Invalid payload path component.'
                }
            }

            if ($relative -in @('portable.marker', 'installation.marker', 'package.variant', 'Maintenance.exe', 'payload.json') -or
                $seen.ContainsKey($relative))
            {
                throw 'Invalid or duplicate payload path.'
            }

            $seen[$relative] = [long]$entry.size
            $source = [IO.Path]::GetFullPath((Join-Path $Payload $relative))

            if (-not $source.StartsWith(
                    [IO.Path]::GetFullPath($Payload).TrimEnd('\') + '\',
                    [StringComparison]::OrdinalIgnoreCase))
            {
                throw 'Payload path escaped root.'
            }

            if ((Get-Item -LiteralPath $source).Length -ne $entry.size -or
                (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $entry.sha256)
            {
                throw ('Payload integrity check failed: ' + $relative)
            }

            $destination = Join-Path $stage $relative

            New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($destination)) -Force | Out-Null
            Copy-Item -LiteralPath $source -Destination $destination

            if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $entry.sha256)
            {
                throw 'Staged payload integrity check failed.'
            }
        }

        foreach ($required in @(
                'VolturaWeekNumber.exe',
                'VolturaWeekNumber.dll',
                'Ical.Net.dll',
                'NodaTime.dll',
                'Uninstall.exe',
                'VolturaWeekNumber.runtimeconfig.json',
                'VolturaWeekNumber.deps.json'))
        {
            if (-not $seen.ContainsKey($required) -or $seen[$required] -lt 1)
            {
                throw ('Required payload file missing: ' + $required)
            }
        }

        Copy-Item -LiteralPath $SetupPath -Destination (Join-Path $stage 'Maintenance.exe')
        [IO.File]::WriteAllText((Join-Path $stage 'installation.marker'), $markerText)
        [IO.File]::WriteAllText((Join-Path $stage 'package.variant'), $Variant)

        $script:transaction.Phase = 'Staged'

        Write-Journal
        Stop-OwnedProcess

        if ($hadPrevious)
        {
            Move-Item -LiteralPath $target -Destination $backup
        }

        Fail-At 'AfterBackup'

        $script:transaction.Phase = 'Promoting'

        Write-Journal
        Move-Item -LiteralPath $stage -Destination $target

        $script:transaction.Phase = 'Promoted'

        Write-Journal
        Fail-At 'AfterPromotion'

        $health = Start-Process `
            -FilePath (Join-Path $target 'VolturaWeekNumber.exe') `
            -ArgumentList '--installer-health-check' `
            -PassThru `
            -WindowStyle Hidden

        try
        {
            if (-not $health.WaitForExit(30000))
            {
                $health.Kill()
                [void]$health.WaitForExit(15000)
                throw 'Application health check timed out.'
            }

            if ($health.ExitCode -ne 0)
            {
                throw 'Application health check failed.'
            }
        }
        finally
        {
            $health.Dispose()
        }

        $script:transaction.Phase = 'Healthy'

        Write-Journal
        Fail-At 'AfterHealth'
        Register-Installation $Variant

        $script:transaction.Phase = 'Registered'

        Write-Journal
        Fail-At 'AfterRegistration'

        # Rollback is no longer safe once any backup files have been deleted.

        $script:transaction.Phase = 'Committed'

        Write-Journal
        Fail-At 'AfterCommit'

        if ($hadPrevious)
        {
            Remove-Owned $backup
        }
    }

    Remove-Item -LiteralPath $journalPath -Force
    exit 0
}
catch
{
    $failure = $_.Exception.Message

    try
    {
        Restore-Transaction
    }
    catch
    {
        $failure += ' Recovery requires retrying setup: ' + $_.Exception.Message
    }

    if ($script:restartPrevious -and (Test-Path -LiteralPath (Join-Path $target 'VolturaWeekNumber.exe')))
    {
        try
        {
            Start-Process -FilePath (Join-Path $target 'VolturaWeekNumber.exe') -ArgumentList '--autostart' -WindowStyle Hidden |
                Out-Null
        }
        catch
        {
            $failure += ' Please reopen Voltura WeekNumber manually.'
        }
    }

    [Console]::Error.WriteLine($failure)
    exit 1
}
finally
{
    if (Get-Variable lock -ErrorAction SilentlyContinue)
    {
        if ($lock)
        {
            $lock.Dispose()
        }
    }
}
