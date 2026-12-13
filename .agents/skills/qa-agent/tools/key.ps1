param([string]$Keys, [string]$ProcName = 'VideoPiper')
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$p = Get-Process -Name $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Host 'NO APP'; exit 1 }
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Fg4 {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
}
"@
[Fg4]::ShowWindow($p.MainWindowHandle, 9) | Out-Null
[Fg4]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait($Keys)
Write-Host "sent: $Keys"
