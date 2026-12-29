$ErrorActionPreference = 'Stop'
$app = Get-Process -Name 'OfflineDesktopAgent' -ErrorAction SilentlyContinue
$llama = Get-Process -Name 'llama-server' -ErrorAction SilentlyContinue
$os = Get-CimInstance Win32_OperatingSystem

function Show-Proc($p) {
    if (-not $p) { return }
    $p.Refresh()
    [pscustomobject]@{
        Name = $p.ProcessName
        Id = $p.Id
        WorkingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1)
        PrivateMB = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
        Threads = $p.Threads.Count
        CpuSeconds = [math]::Round($p.TotalProcessorTime.TotalSeconds, 2)
    }
}

Write-Host ("System RAM total MB: {0:N1}" -f ($os.TotalVisibleMemorySize / 1024))
Write-Host ("System RAM free MB:  {0:N1}" -f ($os.FreePhysicalMemory / 1024))
Show-Proc $app | Format-List
Show-Proc $llama | Format-List
if ($app -and $llama) {
    $combined = ($app.WorkingSet64 + $llama.WorkingSet64) / 1MB
    Write-Host ("Combined working set MB: {0:N1}" -f $combined)
}
