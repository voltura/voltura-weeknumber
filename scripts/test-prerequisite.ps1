$ErrorActionPreference = 'Stop'
$check = Join-Path (Split-Path $PSScriptRoot -Parent) 'installer\check-runtime.ps1'

function Assert-Runtime([string]$name, [bool]$expected, [string[]]$versions)
{
    $runtimes = foreach ($version in $versions)
    {
        "Microsoft.$version [C:\Program Files\dotnet\shared]"
    }
    $actual = & $check -Runtimes $runtimes

    if ($actual -isnot [bool] -or $actual -ne $expected)
    {
        throw "Unexpected runtime detection for $name."
    }

    Write-Output "Passed: $name"
}

Assert-Runtime 'No shared runtimes' $false @()
Assert-Runtime 'Core without Desktop' $false @('NETCore.App 10.0.16')
Assert-Runtime 'Desktop without Core' $false @('WindowsDesktop.App 10.0.16')
Assert-Runtime 'Core is older than selected Desktop' $false @('WindowsDesktop.App 10.0.9', 'WindowsDesktop.App 10.0.10', 'NETCore.App 10.0.9')
Assert-Runtime 'Stable matching 10.0.0' $true @('WindowsDesktop.App 10.0.0', 'NETCore.App 10.0.0')
Assert-Runtime 'Latest compatible patch' $true @('NETCore.App 10.0.10', 'NETCore.App 10.0.9', 'WindowsDesktop.App 10.0.9')
Assert-Runtime 'Preview does not satisfy stable requirement' $false @('WindowsDesktop.App 10.0.0-preview.1', 'NETCore.App 10.0.0')
Assert-Runtime 'A different major does not qualify' $false @('WindowsDesktop.App 10.0.16', 'NETCore.App 11.0.1')
