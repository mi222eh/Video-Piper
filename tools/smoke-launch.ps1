<#
.SYNOPSIS
    Launch smoke check for VideoPiper.exe or VideoPiperSimple.exe.

.DESCRIPTION
    Starts the app, waits $WaitSeconds, and fails if the process has exited -
    the failure class of the 0xC000027B stowed-XAML startup crash (#35), where
    the process died within seconds and no window ever appeared.

    Launch mechanism: the app is started through a throwaway batch file
    (cmd /c with `start /wait`) via Start-Process -NoNewWindow, and the batch
    records the app's exit code to a temp file as soon as it is available.
    This is used instead of a direct powershell Start-Process of the exe
    because some machines gate unsigned-exe launches from powershell behind a
    security prompt that never appears in a non-interactive session (the
    launch would block forever); cmd is not gated. The process is tracked by
    name, so no powershell->app process handle is needed.

    On failure the script prints the exit code (when the batch has recorded
    it) and the recent Application-log entries for the process (Application
    Error 1000 / .NET Runtime 1026 - faulting module and exception code),
    then exits non-zero. On success it terminates the app and exits zero.

    When the exe is missing, the script first builds the Release WinUI
    project, so the single command below answers "does the app build AND
    start" (#38). When the exe exists the build is skipped.

    Runnable locally with no CI dependency (from the repo root):
        powershell -NoProfile -ExecutionPolicy Bypass -File tools/smoke-launch.ps1

    Parameters (CI can override any):
        -App           which app to check: advanced (default) or simple
        -Exe           path to the built exe (default: the Release WinUI build for -App)
        -WaitSeconds   liveness window after the app appears (default 15; the
                       #35 crash hit within 2-5 s of launch)
#>
param(
    [ValidateSet('advanced', 'simple')]
    [string]$App = 'advanced',
    [string]$Exe = '',
    [int]$WaitSeconds = 15
)

if ($App -eq 'simple') {
    $csproj = 'VideoPiper.Simple/VideoPiper.Simple.csproj'
    $defaultExe = Join-Path $PSScriptRoot "..\video-piper\VideoPiper.Simple\bin\Release\net10.0-windows10.0.26100\VideoPiperSimple.exe"
} else {
    $csproj = 'VideoPiper/VideoPiper.csproj'
    $defaultExe = Join-Path $PSScriptRoot "..\video-piper\VideoPiper\bin\Release\net10.0-windows10.0.26100\VideoPiper.exe"
}
if (-not $Exe) {
    $Exe = $defaultExe
}

$ErrorActionPreference = "Stop"

function Read-RecordedExitCode([string]$File) {
    for ($i = 0; $i -lt 5; $i++) {
        if (Test-Path $File) {
            # cmd reports %ERRORLEVEL% as a signed 32-bit int, so negative
            # values occur (e.g. a 0x80070005 access-denied exit).
            $m = Select-String -Path $File -Pattern 'EXITCODE=(-?\d+)'
            if ($m) { return [int64]$m.Matches[0].Groups[1].Value }
        }
        Start-Sleep -Seconds 1
    }
    return $null
}

if (Test-Path $Exe) {
    $Exe = (Resolve-Path $Exe).Path
}
else {
    # One command answers "does the app build AND start" (#38): when the exe
    # is missing, build the Release WinUI project first. Skipped when the exe
    # exists (CI already built it in an earlier step).
    Write-Host "Exe not found: $Exe"
    Write-Host "Building Release (dotnet build $csproj -c Release)..."
    Push-Location (Join-Path $PSScriptRoot '..\video-piper')
    try { dotnet build $csproj -c Release --nologo -v q }
    finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Build failed (dotnet build exit code $LASTEXITCODE)."
        exit 1
    }
    if (-not (Test-Path $Exe)) {
        Write-Error "Build succeeded but the exe is still missing: $Exe"
        exit 1
    }
    $Exe = (Resolve-Path $Exe).Path
}
$procName = [System.IO.Path]::GetFileNameWithoutExtension($Exe)
Write-Host "Smoke check: $Exe (window: ${WaitSeconds}s)"

# -- Launch via batch file (exit code recorded when the app exits) ----------
$stamp = [Guid]::NewGuid().ToString('N')
$bat = Join-Path $env:TEMP ("vp-smoke-{0}.bat" -f $stamp)
$codeFile = Join-Path $env:TEMP ("vp-smoke-{0}.code" -f $stamp)
# Written as two single-string writes: this machine's powershell parses
# @('a' + $x, 'b' + $y) as a ONE-element array (elements joined by space),
# which would merge the two batch lines into one broken command.
$line1 = 'start /wait "" "' + $Exe + '"'
$line2 = 'echo EXITCODE=%ERRORLEVEL% > "' + $codeFile + '"'
Set-Content -Path $bat -Value $line1
Add-Content -Path $bat -Value $line2
Start-Process -FilePath 'cmd.exe' -ArgumentList '/c', $bat -NoNewWindow

function Stop-Smoke([string]$Msg) {
    Write-Host $Msg
    Write-Host "Recent Application-log entries for $procName (faulting module / exception code):"
    $since = (Get-Date).AddMinutes(-10)
    $events = Get-WinEvent -FilterHashtable @{
        LogName      = 'Application'
        ProviderName = @('Application Error', '.NET Runtime')
        StartTime    = $since
    } -MaxEvents 25 -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -match $procName }
    if ($events) {
        foreach ($e in $events) {
            Write-Host ("[{0}] {1} (EventID {2}):" -f $e.TimeCreated, $e.ProviderName, $e.Id)
            ($e.Message -split "`n") | Select-Object -First 6 | ForEach-Object { Write-Host "    $_" }
        }
    } else {
        Write-Host "    (no Application Error / .NET Runtime event in the last 10 minutes - the process exited without a crash report)"
    }
    Start-Sleep -Seconds 1
    Remove-Item $bat, $codeFile -Force -ErrorAction SilentlyContinue
    exit 1
}

# -- Wait for the process to appear (up to 15 s) ----------------------------
$procId = $null
$appliedFor = 0
for ($i = 0; $i -lt 15; $i++) {
    Start-Sleep -Seconds 1
    $found = Get-Process -Name $procName -ErrorAction SilentlyContinue
    if ($found) { $procId = $found[0].Id; $appliedFor = $i + 1; break }
}

if (-not $procId) {
    $code = Read-RecordedExitCode $codeFile
    if ($null -ne $code) {
        Stop-Smoke ("FAIL: process never appeared (exit code {0}) - it exited during startup." -f $code)
    }
    Stop-Smoke "FAIL: process never appeared and no exit code was recorded."
}

Write-Host "Launched PID $procId (appeared after ${appliedFor}s); waiting ${WaitSeconds}s"
Start-Sleep -Seconds $WaitSeconds

$aliveProc = Get-Process -Id $procId -ErrorAction SilentlyContinue
if ($aliveProc) {
    Write-Host "PASS: process still alive after ${WaitSeconds}s (PID $procId). Terminating."
    Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
    # the batch's `start /wait` returns when the process dies and only then
    # writes the code file - give it a moment, then clean up both
    Remove-Item $bat, $codeFile -Force -ErrorAction SilentlyContinue
    exit 0
}

$code = Read-RecordedExitCode $codeFile
if ($null -ne $code) {
    Stop-Smoke ("FAIL: process exited within {0}s (exit code {1})." -f $WaitSeconds, $code)
}
Stop-Smoke ("FAIL: process exited within {0}s (no exit code recorded)." -f $WaitSeconds)
