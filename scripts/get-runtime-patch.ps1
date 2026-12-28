param(
    [Parameter(Mandatory)]$RuntimeConfig,
    [Parameter(Mandatory)][ValidateSet('standard', 'full')][string]$Variant
)

$options = $RuntimeConfig.runtimeOptions
$frameworks = if ($Variant -eq 'full')
{
    $options.includedFrameworks
}
else
{
    if ($options.rollForward -ne 'LatestPatch')
    {
        throw 'The small installer requires patch roll-forward within .NET 10.0.'
    }

    $options.frameworks
}
$core = @($frameworks | Where-Object name -eq 'Microsoft.NETCore.App')
$desktop = @($frameworks | Where-Object name -eq 'Microsoft.WindowsDesktop.App')

# CVE-2026-128145. Fail packaging on an old SDK or a changed deployment
# layout. A newer SDK raises the installer requirement with the payload.

if ($core.Count -ne 1 -or $desktop.Count -ne 1 -or
    $core[0].version -ne $desktop[0].version -or
    $core[0].version -notmatch '\A10\.0\.[0-9]+\z' -or
    [version]$core[0].version -lt [version]'10.0.16')
{
    throw 'The package must contain matching, serviced .NET 10.0 Core and Desktop framework versions.'
}

return ([version]$core[0].version).Build
