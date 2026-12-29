<#
.SYNOPSIS
    Samples RAM, CPU delta, handles, GDI/USER objects, and best-effort GPU utilization
    for Offline Desktop Agent processes.
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 60)]
    [int]$SampleSeconds = 2,
    [switch]$Json,
    [switch]$RequireZeroGpu,
    [ValidateRange(0, 1048576)]
    [int]$ExpectedMaxWorkingSetMB = 0
)

$ErrorActionPreference = 'Stop'

function Get-GuiObjectCounts {
    param([int]$ProcessId)

    $result = @{ GdiObjects = $null; UserObjects = $null }
    if ($env:OS -ne 'Windows_NT') {
        return $result
    }

    try {
        if (-not ([System.Management.Automation.PSTypeName]'NativeGuiMetrics').Type) {
            Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class NativeGuiMetrics {
    [DllImport("user32.dll")]
    public static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);
}
"@ -ErrorAction Stop
        }

        $proc = Get-Process -Id $ProcessId -ErrorAction Stop
        $handle = $proc.Handle
        if ($handle -ne [IntPtr]::Zero) {
            $result.GdiObjects = [int][NativeGuiMetrics]::GetGuiResources($handle, 0)
            $result.UserObjects = [int][NativeGuiMetrics]::GetGuiResources($handle, 1)
        }
    }
    catch {
        # Access denied or process exited.
    }

    return $result
}

function Get-PrivateWorkingSetMap {
    $map = @{}
    try {
        $perfRows = @(Get-CimInstance Win32_PerfRawData_PerfProc_Process -ErrorAction Stop)
        foreach ($row in $perfRows) {
            if ($null -ne $row.IDProcess -and $null -ne $row.WorkingSetPrivate) {
                $map[[int]$row.IDProcess] = [double]$row.WorkingSetPrivate
            }
        }
    }
    catch {
        # Perf counter class unavailable on non-Windows or restricted environments.
    }
    return $map
}

function Get-GpuUtilizationPercent {
    param([int]$ProcessId)

    $status = [pscustomobject]@{ Percent = $null; Status = 'unavailable' }
    if ($env:OS -ne 'Windows_NT') {
        return $status
    }

    try {
        $samples = Get-Counter "\GPU Engine(*pid_${ProcessId}_*)\Utilization Percentage" -ErrorAction Stop
        $sum = 0.0
        foreach ($sample in @($samples.CounterSamples)) {
            $sum += [double]$sample.CookedValue
        }
        $rounded = [math]::Round($sum, 2)
        $state = if ($rounded -gt 0.0) { 'nonzero' } else { 'ok' }
        return [pscustomobject]@{ Percent = $rounded; Status = $state }
    }
    catch {
        return $status
    }
}

$targetNames = @('OfflineDesktopAgent', 'llama-server', 'whisper-cli', 'piper')
$logicalCores = [math]::Max(1, [Environment]::ProcessorCount)

$initialProcs = @(Get-Process -Name $targetNames -ErrorAction SilentlyContinue)
$baseline = @{}
$startUtc = [DateTime]::UtcNow
foreach ($proc in $initialProcs) {
    try {
        $proc.Refresh()
        $baseline[[int]$proc.Id] = [double]$proc.TotalProcessorTime.TotalSeconds
    }
    catch {
        # Process exited before baseline read.
    }
}

if ($initialProcs.Count -gt 0) {
    Start-Sleep -Seconds $SampleSeconds
}

$endUtc = [DateTime]::UtcNow
$elapsedSeconds = [math]::Max(0.1, ($endUtc - $startUtc).TotalSeconds)

$systemTotalMB = $null
$systemFreeMB = $null
$systemUsedPct = $null
try {
    $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
    $systemTotalMB = [math]::Round($os.TotalVisibleMemorySize / 1024.0, 1)
    $systemFreeMB = [math]::Round($os.FreePhysicalMemory / 1024.0, 1)
    if ($os.TotalVisibleMemorySize -gt 0) {
        $systemUsedPct = [math]::Round((($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / [double]$os.TotalVisibleMemorySize) * 100.0, 1)
    }
}
catch {
    Write-Warning "Unable to query Win32_OperatingSystem memory totals: $($_.Exception.Message)"
}

$privateWsMap = Get-PrivateWorkingSetMap
$currentProcs = @(Get-Process -Name $targetNames -ErrorAction SilentlyContinue | Sort-Object ProcessName, Id)

$procReports = New-Object 'System.Collections.Generic.List[object]'
$combinedWsBytes = 0.0
$combinedPrivateBytes = 0.0
$combinedPrivateWsBytes = 0.0
$hasAnyPrivateWs = $false
$combinedCpuDeltaPct = 0.0
$combinedHandles = 0
$gpuViolations = New-Object 'System.Collections.Generic.List[string]'

foreach ($proc in $currentProcs) {
    try {
        $proc.Refresh()
        $procId = [int]$proc.Id
        $cpuTotalSec = [double]$proc.TotalProcessorTime.TotalSeconds
        $cpuDeltaPct = 0.0
        if ($baseline.ContainsKey($procId)) {
            $rawDelta = $cpuTotalSec - $baseline[$procId]
            $cpuDeltaPct = [math]::Round([math]::Max(0.0, ($rawDelta / $elapsedSeconds / $logicalCores) * 100.0), 2)
        }

        $wsBytes = [double]$proc.WorkingSet64
        $privBytes = [double]$proc.PrivateMemorySize64
        $privWsMB = $null
        if ($privateWsMap.ContainsKey($procId)) {
            $privWsBytes = $privateWsMap[$procId]
            $privWsMB = [math]::Round($privWsBytes / 1MB, 1)
            $combinedPrivateWsBytes += $privWsBytes
            $hasAnyPrivateWs = $true
        }

        $gui = Get-GuiObjectCounts -ProcessId $procId
        $gpu = Get-GpuUtilizationPercent -ProcessId $procId
        if ($gpu.Status -eq 'nonzero') {
            $gpuViolations.Add("$($proc.ProcessName) (PID $procId) reported $($gpu.Percent)% GPU utilization.")
        }

        $handles = [int]$proc.HandleCount
        $combinedWsBytes += $wsBytes
        $combinedPrivateBytes += $privBytes
        $combinedCpuDeltaPct += $cpuDeltaPct
        $combinedHandles += $handles

        $procReports.Add([pscustomobject]@{
            Name = $proc.ProcessName
            Id = $procId
            WorkingSetMB = [math]::Round($wsBytes / 1MB, 1)
            PrivateMB = [math]::Round($privBytes / 1MB, 1)
            PrivateWorkingSetMB = $privWsMB
            Threads = [int]$proc.Threads.Count
            Handles = $handles
            GdiObjects = $gui.GdiObjects
            UserObjects = $gui.UserObjects
            CpuTotalSeconds = [math]::Round($cpuTotalSec, 2)
            CpuDeltaPercent = $cpuDeltaPct
            GpuPercent = $gpu.Percent
            GpuCheckStatus = $gpu.Status
        })
    }
    catch {
        # Process exited between enumeration and inspection.
    }
}

$combinedWsMB = [math]::Round($combinedWsBytes / 1MB, 1)
$combinedPrivateMB = [math]::Round($combinedPrivateBytes / 1MB, 1)
$combinedPrivateWsMB = if ($hasAnyPrivateWs) { [math]::Round($combinedPrivateWsBytes / 1MB, 1) } else { $null }

$failures = New-Object 'System.Collections.Generic.List[string]'
if ($RequireZeroGpu -and $gpuViolations.Count -gt 0) {
    foreach ($v in $gpuViolations) {
        $failures.Add($v)
    }
}
if ($ExpectedMaxWorkingSetMB -gt 0 -and $combinedWsMB -gt $ExpectedMaxWorkingSetMB) {
    $failures.Add("Combined working set $combinedWsMB MB exceeded budget $ExpectedMaxWorkingSetMB MB.")
}

$report = [pscustomobject]@{
    TimestampUtc = $endUtc.ToString('o')
    SampleSeconds = [math]::Round($elapsedSeconds, 2)
    LogicalProcessors = $logicalCores
    SystemRamTotalMB = $systemTotalMB
    SystemRamFreeMB = $systemFreeMB
    SystemRamLoadPercent = $systemUsedPct
    ProcessCount = $procReports.Count
    Processes = @($procReports)
    CombinedWorkingSetMB = $combinedWsMB
    CombinedPrivateMB = $combinedPrivateMB
    CombinedPrivateWorkingSetMB = $combinedPrivateWsMB
    CombinedCpuDeltaPercent = [math]::Round($combinedCpuDeltaPct, 2)
    CombinedHandles = $combinedHandles
    ZeroGpuCheckPassed = ($gpuViolations.Count -eq 0)
    Failures = @($failures)
}

if ($Json) {
    $report | ConvertTo-Json -Depth 5
}
else {
    Write-Host ("System RAM total MB: {0:N1} | free MB: {1:N1} | load: {2:N1}%" -f $systemTotalMB, $systemFreeMB, $systemUsedPct)
    Write-Host ("CPU delta window:    {0:N2}s across {1} logical cores" -f $elapsedSeconds, $logicalCores)
    if ($procReports.Count -eq 0) {
        Write-Host "No target agent processes are currently running."
    }
    else {
        $procReports | Format-Table Name, Id, WorkingSetMB, PrivateMB, PrivateWorkingSetMB, CpuDeltaPercent, Handles, GdiObjects, UserObjects, GpuPercent, GpuCheckStatus -AutoSize
        Write-Host ("Combined working set MB:         {0:N1}" -f $combinedWsMB)
        Write-Host ("Combined private bytes MB:       {0:N1}" -f $combinedPrivateMB)
        if ($null -ne $combinedPrivateWsMB) {
            Write-Host ("Combined private working set MB: {0:N1}" -f $combinedPrivateWsMB)
        }
        Write-Host ("Combined CPU delta %:            {0:N2}%" -f $combinedCpuDeltaPct)
        Write-Host ("Combined handles:                {0}" -f $combinedHandles)
    }

    foreach ($f in $failures) {
        Write-Error $f -ErrorAction Continue
    }
}

if ($failures.Count -gt 0) {
    exit 1
}
