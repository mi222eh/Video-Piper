param(
    [string]$Action = 'dump',
    [string]$Arg1 = '',
    [string]$Arg2 = '',
    [string]$Out = '',
    [string]$ProcName = 'VideoPiper'
)
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -Path "$PSScriptRoot\E2E.cs" -ReferencedAssemblies @('UIAutomationClient','UIAutomationTypes','PresentationCore','WindowsBase','System.Drawing')
[E2E]::Init()
$dir = "$RepoRoot\.local\e2e-shots"
$p = Get-Process -Name $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Host 'NO APP RUNNING'; exit 1 }
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)

switch ($Action) {
    'dump' {
        $all = [E2E]::DumpTree($root, 20)
        $lines = @()
        foreach ($e in $all) { try { $lines += [E2E]::Describe($e) } catch {} }
        $lines | Out-File -FilePath "$dir\$Out" -Encoding utf8
        Write-Host "wrote $($lines.Count) to $Out"
    }
    'click' {
        $all = [E2E]::DumpTree($root, 20)
        $hits = @()
        foreach ($e in $all) {
            try {
                $d = [E2E]::Describe($e)
                if ($d -match $Arg1) { $hits += ,@($e, $d) }
            } catch {}
        }
        Write-Host "matches: $($hits.Count)"
        if ($hits.Count -eq 0) { exit 1 }
        $idx = [int]$Arg2
        if ($idx -ge $hits.Count) { $idx = $hits.Count - 1 }
        $e = $hits[$idx][0]; $d = $hits[$idx][1]
        Write-Host "click: $d"
        $r = $e.Current.BoundingRectangle
        [E2E]::Click([int]($r.X + $r.Width/2), [int]($r.Y + $r.Height/2))
    }
    'shot' {
        [E2E]::ScreenshotWindow($p.MainWindowHandle, "$dir\$Out.png")
        Write-Host "shot $Out"
    }
    'region' {
        # Arg1 = x,y,w,h ; Arg2 = name
        $parts = $Arg1.Split(',')
        $rect = New-Object System.Drawing.Rectangle([int]$parts[0], [int]$parts[1], [int]$parts[2], [int]$parts[3])
        [E2E]::Screenshot($rect, "$dir\$Arg2.png")
        Write-Host "region shot $Arg2"
    }
    'key' {
        # Arg1 = key combo e.g. ^q (ctrl+q), ~q (alt+q)
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.SendKeys]::SendWait($Arg1)
        Write-Host "sent key $Arg1"
    }
    'text' {
        # type into focused control: Arg1 = text
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.SendKeys]::SendWait($Arg1)
        Write-Host "typed"
    }
}
