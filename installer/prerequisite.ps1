param(
    [Parameter(Mandatory)][int]$MinimumPatch,
    [long]$StatusHandle,
    [long]$ProgressHandle,
    [string]$DownloadText = 'Downloading .NET 10',
    [string]$VerifyText = 'Verifying Microsoft signature',
    [string]$InstallText = 'Installing .NET 10 Desktop Runtime'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
# NSIS extracts a native plug-in called System.dll. Keep it out of the
# Windows PowerShell compiler's search path for the framework assembly.
[Environment]::CurrentDirectory = $PSHOME

Set-Location -LiteralPath $PSHOME

$runtimeExe = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'

function Test-DesktopRuntime
{
    if (-not (Test-Path -LiteralPath $runtimeExe -PathType Leaf))
    {
        return $false
    }

    $runtimes = & $runtimeExe --list-runtimes

    return $LASTEXITCODE -eq 0 -and (& "$PSScriptRoot\check-runtime.ps1" -Runtimes $runtimes -MinimumPatch $MinimumPatch)
}

function Initialize-RuntimeProgress
{
    if (-not $StatusHandle)
    {
        return
    }

    try
    {
        # NSIS owns both controls. Never wait indefinitely for the wizard UI.
        Add-Type -Namespace Voltura -Name SetupProgress -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern System.IntPtr SendMessageTimeout(System.IntPtr window, uint message, System.IntPtr wParam,
    string text, uint flags, uint timeout, out System.IntPtr result);
[System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
public static extern System.IntPtr SendNumber(System.IntPtr window, uint message, System.IntPtr wParam,
    System.IntPtr lParam, uint flags, uint timeout, out System.IntPtr result);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool ShowWindowAsync(System.IntPtr window, int command);
'@

        $script:ControlsReady = $true
    }
    catch
    {
        Write-Output ('Native progress unavailable. ' + $_.Exception.Message)
    }
}

function Show-RuntimeStage([string]$Text, [int]$Percent = -1)
{
    if (-not $script:ControlsReady)
    {
        return
    }

    $result = [IntPtr]::Zero
    $sent = [Voltura.SetupProgress]::SendMessageTimeout([IntPtr]$StatusHandle, 12, [IntPtr]::Zero, $Text, 2, 250, [ref]$result)

    if ($sent -eq [IntPtr]::Zero)
    {
        $script:ControlsReady = $false

        return
    }

    if ($ProgressHandle)
    {
        $bar = [IntPtr]$ProgressHandle
        $showBar = $Percent -ge 0

        if ($showBar -ne $script:BarVisible)
        {
            $script:BarVisible = $showBar
            $null = [Voltura.SetupProgress]::ShowWindowAsync($bar, (5 * [int]$showBar))
        }

        if (-not $showBar)
        {
            return
        }

        # PBM_GETRANGE and PBM_SETPOS use the wizard's existing range.

        $null = [Voltura.SetupProgress]::SendNumber($bar, 0x407, [IntPtr]::Zero, [IntPtr]::Zero, 2, 250, [ref]$result)
        $position = [int]($result.ToInt64() * $Percent / 100)
        $null = [Voltura.SetupProgress]::SendNumber($bar, 0x402, [IntPtr]$position, [IntPtr]::Zero, 2, 250, [ref]$result)
    }
}

function Receive-DesktopRuntime([uri]$Uri, [string]$Destination)
{
    $request = [Net.HttpWebRequest]::CreateHttp($Uri)
    $request.Timeout = 30000
    $request.ReadWriteTimeout = 30000
    $request.MaximumAutomaticRedirections = 8
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $response = $request.GetResponse()

    try
    {
        $total = $response.ContentLength

        if ($response.ResponseUri.Scheme -ne 'https' -or $total -gt 256MB)
        {
            throw 'Unexpected runtime download.'
        }

        $stream = $response.GetResponseStream()
        $output = [IO.File]::Open($Destination, 'CreateNew', 'Write', 'None')

        try
        {
            $buffer = New-Object byte[] 131072
            $received = 0L
            $next = 0L

            while (($count = $stream.Read($buffer, 0, $buffer.Length)) -gt 0)
            {
                $received += $count

                if ($received -gt 256MB -or $timer.Elapsed.TotalMinutes -gt 5)
                {
                    throw 'Runtime download exceeded its time or size limit.'
                }

                $output.Write($buffer, 0, $count)

                if ($timer.ElapsedMilliseconds -ge $next -or $received -eq $total)
                {
                    $next = $timer.ElapsedMilliseconds + 150

                    if ($total -gt 0)
                    {
                        $percent = [int][Math]::Floor(100.0 * $received / $total)
                        $status = '{0}   {1:N1} / {2:N1} MB ({3}%)' -f $DownloadText, ($received / 1e6), ($total / 1e6), $percent

                        Show-RuntimeStage $status $percent
                    }
                    else
                    {
                        Show-RuntimeStage ('{0}   {1:N1} MB' -f $DownloadText, ($received / 1e6))
                    }
                }
            }

            if ($received -eq 0 -or ($total -ge 0 -and $received -ne $total))
            {
                throw 'Incomplete runtime download.'
            }

            Write-Output ("Runtime download: {0} bytes in {1:N1}s" -f $received, $timer.Elapsed.TotalSeconds)
        }
        finally
        {
            $output.Dispose()
            $stream.Dispose()
        }
    }
    finally
    {
        $response.Dispose()
    }
}

if (Test-DesktopRuntime)
{
    exit 0
}

$download = Join-Path ([IO.Path]::GetTempPath()) ('VolturaWeekNumber-runtime-' + [Guid]::NewGuid().ToString('N') + '.exe')

try
{
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

    Initialize-RuntimeProgress
    Show-RuntimeStage $DownloadText
    Receive-DesktopRuntime 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe' $download
    Show-RuntimeStage $VerifyText

    $signature = Get-AuthenticodeSignature -LiteralPath $download

    if ($signature.Status -ne 'Valid' -or
        -not $signature.SignerCertificate -or
        $signature.SignerCertificate.Subject -notmatch '(?:^|,\s*)O=Microsoft Corporation(?:,|$)')
    {
        throw 'Invalid Microsoft runtime signature.'
    }

    Show-RuntimeStage $InstallText

    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process `
        -FilePath $download `
        -ArgumentList '/install /quiet /norestart' `
        -Verb RunAs `
        -PassThru `
        -WindowStyle Hidden

    try
    {
        while (-not $process.WaitForExit(1000))
        {
            Show-RuntimeStage ('{0}   {1:mm\:ss}' -f $InstallText, $watch.Elapsed)
        }

        $result = $process.ExitCode

        Write-Output ("Runtime installation: {0:N1}s. Exit: {1}" -f $watch.Elapsed.TotalSeconds, $result)
    }
    finally
    {
        $process.Dispose()
    }

    if ($result -notin @(0, 3010, 1641))
    {
        throw ('Runtime installation failed: ' + $result)
    }

    if (-not (Test-DesktopRuntime))
    {
        throw 'The required desktop runtime is still unavailable.'
    }

    if ($result -in @(3010, 1641))
    {
        exit 3010
    }

    exit 0
}
catch
{
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
finally
{
    if ($ProgressHandle -and $script:BarVisible -eq $false)
    {
        $null = [Voltura.SetupProgress]::ShowWindowAsync([IntPtr]$ProgressHandle, 5)
    }

    if (Test-Path -LiteralPath $download)
    {
        Remove-Item -LiteralPath $download -Force
    }
}
