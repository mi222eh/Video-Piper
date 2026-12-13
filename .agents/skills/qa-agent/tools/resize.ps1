param([int]$W, [int]$H, [string]$ProcName = 'VideoPiper')
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$ErrorActionPreference = 'Stop'
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Rz {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@
$p = Get-Process -Name $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Host 'NO APP'; exit 1 }
$h = $p.MainWindowHandle
$SWP_NOMOVE = 0x0002; $SWP_NOZORDER = 0x0004; $SWP_NOACTIVATE = 0x0010
[Rz]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, $W, $H, $SWP_NOMOVE -bor $SWP_NOZORDER -bor $SWP_NOACTIVATE) | Out-Null
Start-Sleep -Milliseconds 600
$r = New-Object Rz+RECT
[Rz]::GetWindowRect($h, [ref]$r) | Out-Null
Write-Host "resized to $($r.R - $r.L)x$($r.B - $r.T)"
