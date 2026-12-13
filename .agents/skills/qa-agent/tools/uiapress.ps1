param([string]$Filter, [int]$Offset = 0, [string]$ProcName = 'VideoPiper')
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Path "$PSScriptRoot\E2E.cs" -ReferencedAssemblies @('UIAutomationClient','UIAutomationTypes','PresentationCore','WindowsBase','System.Drawing')
[E2E]::Init()
$p = Get-Process -Name $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Host 'NO APP'; exit 1 }
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$all = [E2E]::DumpTree($root, 20)
$hits = @()
foreach ($e in $all) {
    try {
        $d = [E2E]::Describe($e)
        if ($d -match $Filter) { $hits += ,@($e, $d) }
    } catch {}
}
if ($hits.Count -eq 0) { Write-Host 'no match'; exit 1 }
$e = $hits[$Offset][0]; $d = $hits[$Offset][1]
Write-Host "pressing: $d"
try {
    $ip = $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $ip.Invoke()
    Write-Host 'Invoke() ok'
} catch {
    Write-Host "Invoke FAIL: $($_.Exception.Message)"
    try {
        $sip = $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $sip.Select()
        Write-Host 'Select() ok'
    } catch { Write-Host "Select FAIL: $($_.Exception.Message)" }
}
Start-Sleep -Milliseconds 500
