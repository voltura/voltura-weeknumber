param([string[]]$Runtimes)

# The app requests both 10.0.0 frameworks. The latest installed Desktop
# patch in turn requires its matching Core patch or a newer 10.0.x.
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

return $desktop -ge 0 -and $core -ge $desktop
