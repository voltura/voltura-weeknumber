param(
    [string[]]$Runtimes,
    [Parameter(Mandatory)][int]$MinimumPatch
)

# The latest installed Desktop patch requires its matching Core patch or
# a newer 10.0.x. The package supplies the minimum from its runtimeconfig.
$desktop = -1
$core = -1

foreach ($line in $Runtimes)
{
    if ($line -match '^Microsoft\.(WindowsDesktop|NETCore)\.App 10\.0\.([0-9]+) ')
    {
        $patch = [int]$Matches[2]

        if ($Matches[1] -eq 'WindowsDesktop')
        {
            $desktop = [Math]::Max($desktop, $patch)
        }
        else
        {
            $core = [Math]::Max($core, $patch)
        }
    }
}

return $desktop -ge $MinimumPatch -and $core -ge $desktop
