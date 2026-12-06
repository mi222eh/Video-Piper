# Auto-dismiss SmartScreen / Security Warning dialogs that appear after launching an
# unsigned exe. Polled for a few seconds after launch; matches by window class #32770
# and button names (localized — wildcards, Swedish/English). Uses a real mouse click at
# the button center (UIA Invoke often fails on these Win32 dialogs).
param(
    [int]$TimeoutSec = 12,
    [int]$PollMs = 500
)

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Dlg {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindowW(string cls, string title);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@

function Set-Cursor([int]$x, [int]$y) {
    # cursor pos via WinForms
    [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point($x, $y)
}

function Click-At([int]$x, [int]$y) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Me2 {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);
}
"@
    [Me2]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 120
    [Me2]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)  # LEFTDOWN
    Start-Sleep -Milliseconds 60
    [Me2]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)  # LEFTUP
    Start-Sleep -Milliseconds 250
}

$deadline = (Get-Date).AddSeconds($TimeoutSec)
$dismissed = $false
while ((Get-Date) -lt $deadline -and -not $dismissed) {
    # Enumerate all top-level #32770 dialogs
    $procs = Get-Process | Where-Object { $_.MainWindowHandle -ne 0 }
    foreach ($p in $procs) {
        $h = $p.MainWindowHandle
        $title = $p.MainWindowTitle
        if (-not $title) { continue }
        # SmartScreen titles are localized; match broadly
        if ($title -match 'Windows protected|Security Warning|Open File|Säkerhetsvarning|protected your PC|Ok\w?k\w* din PC') {
            Write-Host "Found dialog: '$title' (pid $($p.Id))"
            [Dlg]::ShowWindow($h, 9) | Out-Null  # SW_RESTORE
            [Dlg]::SetForegroundWindow($h) | Out-Null
            Start-Sleep -Milliseconds 400

            # Find "Run anyway" / "Still run" / "Kör ändå" button via UIA
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
            $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
            $buttons = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
            foreach ($b in $buttons) {
                $bn = $b.Current.Name
                if ($bn -match 'anyway|Still run|K\w?r \w?nd\w*|\*ndra\*|Run') {
                    $r = $b.Current.BoundingRectangle
                    if ($r.Width -gt 0) {
                        Write-Host "Clicking '$bn' at ($([int]($r.X + $r.Width/2)), $([int]($r.Y + $r.Height/2)))"
                        Click-At ([int]($r.X + $r.Width/2)) ([int]($r.Y + $r.Height/2))
                        $dismissed = $true
                        break
                    }
                }
            }
            if (-not $dismissed) {
                # Fallback: press Enter on the focused button (default = Run anyway usually)
                Write-Host "No Run-anyway button found; sending Enter"
                [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
                $dismissed = $true
            }
        }
    }
    if (-not $dismissed) { Start-Sleep -Milliseconds $PollMs }
}

if ($dismissed) { Write-Host 'DISMISSED' } else { Write-Host 'NO_DIALOG_SEEN' }
