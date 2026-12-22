param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root 'artifacts/publish'

function Get-DownloadInfo([string]$fileName)
{
    $item = Get-Item -LiteralPath (Join-Path $publish $fileName)

    return [ordered]@{
        file = $item.Name
        mb = ($item.Length / 1e6).ToString('F1', [Globalization.CultureInfo]::InvariantCulture)
        sha256 = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

$data = [ordered]@{
    version = $Version
    full = Get-DownloadInfo "VolturaWeekNumber-Setup-$Version-win-x64-full.exe"
    standard = Get-DownloadInfo "VolturaWeekNumber-Setup-$Version-win-x64.exe"
    portable = Get-DownloadInfo "VolturaWeekNumber-$Version-win-x64.zip"
}
$directory = Join-Path $root '_data'

New-Item -ItemType Directory -Path $directory -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $directory 'downloads.json'), ($data | ConvertTo-Json) + [Environment]::NewLine)
