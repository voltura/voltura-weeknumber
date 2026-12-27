$ErrorActionPreference = 'Stop'
$file = Join-Path (Split-Path $PSScriptRoot -Parent) 'installer\maintain.ps1'
$tokens = $null
$errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($file, [ref]$tokens, [ref]$errors)

if ($errors.Count)
{
    throw ($errors | Out-String)
}

# Load only the two functions being exercised. All process, registration
# and file operations below are in-memory stand-ins.

foreach ($name in @('Stop-OwnedProcess', 'Restore-Transaction'))
{
    $definition = $ast.Find({
            param($node)
            $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name
        }, $false)

    Set-Item -Path "Function:\$name" -Value $definition.Body.GetScriptBlock()
}

$base = Join-Path ([IO.Path]::GetTempPath()) ('WeekNumber-mock-' + [Guid]::NewGuid().ToString('N'))
$target = Join-Path $base 'VolturaWeekNumber'
$journalPath = Join-Path $base 'journal.json'
$mode = 'Install'
$TestRoot = $base
$script:processReads = 0
$other = [pscustomobject]@{
    HasExited = $false
}

Add-Member -InputObject $other -MemberType ScriptProperty -Name Path -Value {
    $script:processReads++

    if ($script:processReads -eq 1)
    {
        'C:\mock\portable.exe'
    }
}

function Get-Process
{
    return $other
}

function Stop-Process
{
    throw 'Tried to stop an unrelated process.'
}

function Test-Path([string]$LiteralPath)
{
    return $files.ContainsKey($LiteralPath)
}

function Move-Item([string]$LiteralPath, [string]$Destination)
{
    if (-not $files.ContainsKey($LiteralPath) -or $files.ContainsKey($Destination))
    {
        throw 'Invalid simulated move.'
    }

    $files[$Destination] = $files[$LiteralPath]

    $files.Remove($LiteralPath)
}

function Assert-Installation([string]$path)
{
    if (-not $files.ContainsKey($path))
    {
        throw 'Missing installation.'
    }
}

function Register-Installation([string]$variant)
{
    if ($interrupt -eq 'registration')
    {
        throw 'Interrupted registration'
    }

    $script:registered = $variant
}

function Remove-Owned([string]$path)
{
    if ($interrupt -eq 'cleanup')
    {
        throw 'Interrupted cleanup'
    }

    $files.Remove($path)
}

function Write-Journal
{
    $files[$journalPath] = $script:transaction | ConvertTo-Json
}

function Remove-Item([string]$LiteralPath, [switch]$Force)
{
    $files.Remove($LiteralPath)
}

Stop-OwnedProcess
Write-Output 'Passed: Ignore another process exiting during the ownership check'

foreach ($interrupt in @('registration', 'cleanup'))
{
    $script:registered = 'full'
    $script:transaction = [pscustomobject]@{
        Mode = 'Install'
        Stage = Join-Path $base 'stage'
        Backup = Join-Path $base 'backup'
        HadPrevious = $true
        PreviousVariant = 'standard'
        Phase = 'Registered'
    }
    $files = @{
        $target = 'failed'
        $script:transaction.Backup = 'previous'
    }

    Write-Journal

    try
    {
        Restore-Transaction
        throw 'Interruption did not occur.'
    }
    catch
    {
        if ($_.Exception.Message -ne "Interrupted $interrupt")
        {
            throw
        }
    }

    if ($files[$target] -ne 'previous')
    {
        throw "The previous application was unavailable during $interrupt."
    }

    $script:transaction = $files[$journalPath] | ConvertFrom-Json
    $point = $interrupt
    $interrupt = ''

    Restore-Transaction

    if ($script:registered -ne 'standard' -or $files.Count -ne 1 -or $files[$target] -ne 'previous')
    {
        throw "Retry after interrupted $point left stale files or registration."
    }

    Write-Output "Passed: Recover after interrupted rollback $point"
}
