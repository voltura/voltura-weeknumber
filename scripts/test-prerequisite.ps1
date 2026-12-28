$ErrorActionPreference = 'Stop'
$check = Join-Path (Split-Path $PSScriptRoot -Parent) 'installer\check-runtime.ps1'

function Get-TestPatch([string]$variant, [string]$core, [string]$desktop)
{
    $frameworks = @(
        @{ name = 'Microsoft.NETCore.App'; version = $core }

        @{ name = 'Microsoft.WindowsDesktop.App'; version = $desktop }
    )
    $options = if ($variant -eq 'full')
    {
        @{ includedFrameworks = $frameworks }
    }
    else
    {
        @{ frameworks = $frameworks; rollForward = 'LatestPatch' }
    }

    return & "$PSScriptRoot\get-runtime-patch.ps1" -RuntimeConfig @{ runtimeOptions = $options } -Variant $variant
}

foreach ($variant in @('standard', 'full'))
{
    foreach ($version in @('10.0.15', '10.0.16-preview.1', '11.0.1'))
    {
        try
        {
            Get-TestPatch $variant $version $version
            throw "Accepted an unsupported $variant package runtime $version."
        }
        catch
        {
            if ($_.Exception.Message -notlike '*matching, serviced*')
            {
                throw
            }
        }

        Write-Output "Passed: Reject $variant runtime configuration $version"
    }

    if ((Get-TestPatch $variant '10.0.16' '10.0.16') -ne 16 -or
        (Get-TestPatch $variant '10.0.17' '10.0.17') -ne 17)
    {
        throw "The $variant package did not follow its published runtime."
    }

    Write-Output "Passed: $variant runtime follows the published patch"
}

function Assert-Runtime([string]$name, [bool]$expected, [string[]]$versions, [int]$minimumPatch = 16)
{
    $runtimes = foreach ($version in $versions)
    {
        "Microsoft.$version [C:\Program Files\dotnet\shared]"
    }
    $actual = & $check -Runtimes $runtimes -MinimumPatch $minimumPatch

    if ($actual -isnot [bool] -or $actual -ne $expected)
    {
        throw "Unexpected runtime detection for $name."
    }

    Write-Output "Passed: $name"
}

Assert-Runtime 'No shared runtimes' $false @()
Assert-Runtime 'Core without Desktop' $false @('NETCore.App 10.0.16')
Assert-Runtime 'Desktop without Core' $false @('WindowsDesktop.App 10.0.16')
Assert-Runtime 'Reject vulnerable shared runtimes' $false @('WindowsDesktop.App 10.0.15', 'NETCore.App 10.0.15')
Assert-Runtime 'Reject older Desktop with patched Core' $false @('WindowsDesktop.App 10.0.15', 'NETCore.App 10.0.16')
Assert-Runtime 'Reject older Core with patched Desktop' $false @('WindowsDesktop.App 10.0.16', 'NETCore.App 10.0.15')
Assert-Runtime 'Core is older than selected Desktop' $false @('WindowsDesktop.App 10.0.16', 'WindowsDesktop.App 10.0.17', 'NETCore.App 10.0.16')
Assert-Runtime 'Stable matching 10.0.16' $true @('WindowsDesktop.App 10.0.16', 'NETCore.App 10.0.16')
Assert-Runtime 'Latest compatible patch' $true @('NETCore.App 10.0.18', 'NETCore.App 10.0.9', 'WindowsDesktop.App 10.0.17')
Assert-Runtime 'Newer package can require a newer patch' $false @('WindowsDesktop.App 10.0.16', 'NETCore.App 10.0.16') 17
Assert-Runtime 'Preview does not satisfy stable requirement' $false @('WindowsDesktop.App 10.0.17-preview.1', 'NETCore.App 10.0.17')
Assert-Runtime 'A different major does not qualify' $false @('WindowsDesktop.App 10.0.16', 'NETCore.App 11.0.1')
