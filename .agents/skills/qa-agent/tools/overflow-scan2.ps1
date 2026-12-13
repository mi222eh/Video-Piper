param([string]$Out = 'overflow-report.txt', [int]$MaxW = 700, [string]$ProcName = 'VideoPiper')
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Path "$PSScriptRoot\E2E.cs" -ReferencedAssemblies @('UIAutomationClient','UIAutomationTypes','PresentationCore','WindowsBase','System.Drawing')
[E2E]::Init()
$p = Get-Process -Name $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Host 'NO APP'; exit 1 }
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$all = [E2E]::DumpTree($root, 20)
$lines = @()
foreach ($e in $all) {
    try {
        $ct = $e.Current.ControlType.ProgrammaticName
        if ($ct -ne 'Text') { continue }
        $name = $e.Current.Name
        if ([string]::IsNullOrWhiteSpace($name)) { continue }
        $r = $e.Current.BoundingRectangle
        if ($r.Width -le 0) { continue }
        # A TextBlock whose rendered width exceeds its parent's available width overflows.
        # We can't get the parent here, but we CAN flag text blocks that are wider than
        # the content column (~1085px) — those definitely spill. Also flag any text whose
        # width is absurd for its length (no trimming applied).
        if ($r.Width -gt $MaxW) {
            $lines += "WIDE($($r.Width)): '$($name.Substring(0, [Math]::Min(80, $name.Length)))' at ($($r.X),$($r.Y))"
        }
    } catch {}
}
$lines | Out-File -FilePath "$RepoRoot\.local\e2e-shots\$Out" -Encoding utf8
Write-Host "scan: $($lines.Count) wide element(s) > $MaxW px"
