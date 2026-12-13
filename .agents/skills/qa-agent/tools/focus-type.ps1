param([string]$Filter, [string]$Text, [string]$ProcName = 'VideoPiper')
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Path "$PSScriptRoot\E2E.cs" -ReferencedAssemblies @('UIAutomationClient','UIAutomationTypes','PresentationCore','WindowsBase','System.Drawing')
[E2E]::Init()
$p = Get-Process -Name $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Host 'NO APP'; exit 1 }
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$all = [E2E]::DumpTree($root, 20)
$target = $null
foreach ($e in $all) {
    try {
        $d = [E2E]::Describe($e)
        if ($d -match $Filter) { $target = $e; Write-Host "found: $d"; break }
    } catch {}
}
if (-not $target) { Write-Host 'not found'; exit 1 }
$target.SetFocus() | Out-Null
Start-Sleep -Milliseconds 400
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Fg7 {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@
[Fg7]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
Start-Sleep -Milliseconds 300
[System.Windows.Forms.SendKeys]::SendWait($Text)
Write-Host 'typed'
