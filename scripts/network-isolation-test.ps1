$ErrorActionPreference = 'Stop'
Write-Host "This test inspects the running agent processes for non-loopback TCP endpoints."
$names = @('OfflineDesktopAgent', 'llama-server')
$pids = Get-Process -Name $names -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id
if (-not $pids) {
    throw "Start OfflineDesktopAgent first, optionally with the model loaded."
}

$connections = Get-NetTCPConnection -ErrorAction SilentlyContinue | Where-Object { $pids -contains $_.OwningProcess }
$external = $connections | Where-Object {
    $_.RemoteAddress -notin @('127.0.0.1', '::1', '0.0.0.0', '::') -and $_.State -ne 'Listen'
}
$listeners = $connections | Where-Object { $_.State -eq 'Listen' }
$badListeners = $listeners | Where-Object { $_.LocalAddress -notin @('127.0.0.1', '::1') }

$connections | Format-Table -AutoSize
if ($external -or $badListeners) {
    throw "Network isolation failed: the agent or llama-server has a non-loopback endpoint."
}

Write-Host "Network isolation check passed: no non-loopback endpoints were observed."
