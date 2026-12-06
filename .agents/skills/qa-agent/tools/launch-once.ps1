$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$ErrorActionPreference = 'Stop'
Get-Process -Name VideoPiper -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2
Get-ChildItem "$RepoRoot\video-piper\publish\*.exe" | ForEach-Object { Unblock-File -Path $_.FullName -ErrorAction SilentlyContinue }
$exe = "$RepoRoot\video-piper\publish\VideoPiper.exe"
$p = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
$deadline = (Get-Date).AddSeconds(12)
$dismissed = $false
while ((Get-Date) -lt $deadline -and -not $dismissed) {
    Start-Sleep -Milliseconds 500
    foreach ($proc in Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.Id -ne $p.Id }) {
        $title = $proc.MainWindowTitle
        if (-not $title) { continue }
        if ($title -match 'protected|Security Warning|Open File|Sakerhetsvarning') {
            Write-Host "SmartScreen dialog: '$title' - dismissing"
            Add-Type -AssemblyName System.Windows.Forms
            [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
            Start-Sleep -Milliseconds 500
            $dismissed = $true
            break
        }
    }
}
if (-not $dismissed) { Write-Host 'no dialog seen' }
$p.Refresh()
Write-Host "PID: $($p.Id) HWND: $($p.MainWindowHandle) Title: '$($p.MainWindowTitle)'"
if ($p.HasExited) { Write-Host "EXITED code $($p.ExitCode)" }
