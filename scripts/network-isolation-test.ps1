<#
.SYNOPSIS
    Verifies that Offline Desktop Agent processes have no non-loopback network endpoints.
.DESCRIPTION
    Audits both TCP and UDP endpoints owned by the agent, llama-server, speech tools, and
    any child processes spawned by them. Fails non-vacuously if llama-server is not
    running and listening on loopback unless -AllowStopped is supplied.
#>
[CmdletBinding()]
param(
    [switch]$AllowStopped,
    [switch]$VerifyFirewall,
    [switch]$StrictChildren,
    [string[]]$AdditionalProcessNames = @(),
    [switch]$Json
)

$ErrorActionPreference = 'Stop'

function Test-IsLoopbackAddress {
    param([string]$Address)
    if ([string]::IsNullOrWhiteSpace($Address)) {
        return $false
    }

    $normalized = $Address.Trim().ToLowerInvariant()
    if ($normalized.StartsWith('::ffff:')) {
        $normalized = $normalized.Substring(7)
    }

    return ($normalized -eq '::1') -or ($normalized -eq '127.0.0.1') -or ($normalized -like '127.*')
}

function Test-IsUnspecifiedAddress {
    param([string]$Address)
    if ([string]::IsNullOrWhiteSpace($Address)) {
        return $true
    }

    $normalized = $Address.Trim().ToLowerInvariant()
    return ($normalized -eq '0.0.0.0') -or ($normalized -eq '::') -or ($normalized -eq '*')
}

function Get-ProcessTreeIds {
    param([int[]]$RootPids)

    $result = New-Object 'System.Collections.Generic.HashSet[int]'
    foreach ($rootPid in $RootPids) {
        [void]$result.Add($rootPid)
    }

    if ($RootPids.Count -eq 0) {
        return $result
    }

    $allProcs = @()
    try {
        $allProcs = @(Get-CimInstance Win32_Process -ErrorAction Stop)
    }
    catch {
        return $result
    }

    $childrenByParent = @{}
    foreach ($proc in $allProcs) {
        $parentId = [int]$proc.ParentProcessId
        if (-not $childrenByParent.ContainsKey($parentId)) {
            $childrenByParent[$parentId] = New-Object 'System.Collections.Generic.List[int]'
        }
        $childrenByParent[$parentId].Add([int]$proc.ProcessId)
    }

    $queue = New-Object 'System.Collections.Generic.Queue[int]'
    foreach ($rootPid in $RootPids) {
        $queue.Enqueue($rootPid)
    }

    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        if (-not $childrenByParent.ContainsKey($current)) {
            continue
        }
        foreach ($childPid in $childrenByParent[$current]) {
            if ($result.Add($childPid)) {
                $queue.Enqueue($childPid)
            }
        }
    }

    return $result
}

$coreNames = @('OfflineDesktopAgent', 'llama-server', 'whisper-cli', 'piper') + @($AdditionalProcessNames | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$browserNames = @('msedge', 'chrome', 'firefox', 'brave', 'iexplore')

$coreProcs = @(Get-Process -Name $coreNames -ErrorAction SilentlyContinue)
$agentProcs = @($coreProcs | Where-Object { $_.ProcessName -eq 'OfflineDesktopAgent' })
$llamaProcs = @($coreProcs | Where-Object { $_.ProcessName -eq 'llama-server' })

$failures = New-Object 'System.Collections.Generic.List[string]'
$warnings = New-Object 'System.Collections.Generic.List[string]'

if ($coreProcs.Count -eq 0) {
    if (-not $AllowStopped) {
        throw "No OfflineDesktopAgent or llama-server processes are running. Start the app first (or pass -AllowStopped for firewall-only checks)."
    }
    $warnings.Add("No target processes are running (-AllowStopped was supplied).")
}

$rootPids = @($coreProcs | Select-Object -ExpandProperty Id)
$treePidSet = Get-ProcessTreeIds -RootPids $rootPids
$monitoredPids = @($treePidSet)

$procByPid = @{}
foreach ($procId in $monitoredPids) {
    try {
        $proc = Get-Process -Id $procId -ErrorAction Stop
        $procByPid[$procId] = $proc
    }
    catch {
        # Process exited during snapshot.
    }
}

$tcpRecords = @()
$udpRecords = @()
$badTcp = New-Object 'System.Collections.Generic.List[object]'
$badUdp = New-Object 'System.Collections.Generic.List[object]'
$browserTraffic = New-Object 'System.Collections.Generic.List[object]'
$llamaLoopbackListeners = New-Object 'System.Collections.Generic.List[object]'

if ($monitoredPids.Count -gt 0) {
    $tcpConnections = @(Get-NetTCPConnection -ErrorAction SilentlyContinue | Where-Object { $monitoredPids -contains [int]$_.OwningProcess })
    foreach ($conn in $tcpConnections) {
        $ownerPid = [int]$conn.OwningProcess
        $procName = if ($procByPid.ContainsKey($ownerPid)) { $procByPid[$ownerPid].ProcessName } else { 'unknown' }
        $isBrowserChild = ($browserNames -contains $procName.ToLowerInvariant()) -and -not ($coreNames -contains $procName)
        $state = [string]$conn.State
        $localAddr = [string]$conn.LocalAddress
        $remoteAddr = [string]$conn.RemoteAddress

        $record = [pscustomobject]@{
            Protocol = 'TCP'
            ProcessName = $procName
            Pid = $ownerPid
            State = $state
            LocalAddress = $localAddr
            LocalPort = [int]$conn.LocalPort
            RemoteAddress = $remoteAddr
            RemotePort = [int]$conn.RemotePort
            IsBrowserChild = $isBrowserChild
        }
        $tcpRecords += $record

        $violation = $false
        if ($state -eq 'Listen') {
            if (-not (Test-IsLoopbackAddress $localAddr)) {
                $violation = $true
            }
            elseif ($procName -eq 'llama-server') {
                $llamaLoopbackListeners.Add($record)
            }
        }
        elseif ($state -eq 'Bound') {
            if ((-not (Test-IsLoopbackAddress $localAddr)) -and (-not (Test-IsUnspecifiedAddress $localAddr))) {
                $violation = $true
            }
            if ((-not (Test-IsLoopbackAddress $remoteAddr)) -and (-not (Test-IsUnspecifiedAddress $remoteAddr))) {
                $violation = $true
            }
        }
        else {
            if (-not (Test-IsLoopbackAddress $remoteAddr)) {
                $violation = $true
            }
        }

        if ($violation) {
            if ($isBrowserChild -and -not $StrictChildren) {
                $browserTraffic.Add($record)
            }
            else {
                $badTcp.Add($record)
            }
        }
    }

    $udpEndpoints = @(Get-NetUDPEndpoint -ErrorAction SilentlyContinue | Where-Object { $monitoredPids -contains [int]$_.OwningProcess })
    foreach ($ep in $udpEndpoints) {
        $ownerPid = [int]$ep.OwningProcess
        $procName = if ($procByPid.ContainsKey($ownerPid)) { $procByPid[$ownerPid].ProcessName } else { 'unknown' }
        $isBrowserChild = ($browserNames -contains $procName.ToLowerInvariant()) -and -not ($coreNames -contains $procName)
        $localAddr = [string]$ep.LocalAddress

        $record = [pscustomobject]@{
            Protocol = 'UDP'
            ProcessName = $procName
            Pid = $ownerPid
            LocalAddress = $localAddr
            LocalPort = [int]$ep.LocalPort
            IsBrowserChild = $isBrowserChild
        }
        $udpRecords += $record

        if (-not (Test-IsLoopbackAddress $localAddr)) {
            if ($isBrowserChild -and -not $StrictChildren) {
                $browserTraffic.Add($record)
            }
            else {
                $badUdp.Add($record)
            }
        }
    }
}

if (-not $AllowStopped) {
    if ($llamaProcs.Count -eq 0) {
        $failures.Add("llama-server is not running; load a local model first or pass -AllowStopped.")
    }
    elseif ($llamaLoopbackListeners.Count -eq 0) {
        $failures.Add("llama-server is running but no loopback (127.0.0.1/::1) TCP listener was observed.")
    }
}
elseif ($llamaProcs.Count -gt 0 -and $llamaLoopbackListeners.Count -eq 0) {
    $failures.Add("llama-server is running without a verified loopback TCP listener.")
}

if ($badTcp.Count -gt 0) {
    $failures.Add("Detected $($badTcp.Count) non-loopback TCP endpoint(s) owned by agent/inference processes.")
}
if ($badUdp.Count -gt 0) {
    $failures.Add("Detected $($badUdp.Count) non-loopback UDP endpoint(s) owned by agent/inference processes.")
}
if ($browserTraffic.Count -gt 0) {
    $warnings.Add("Detected $($browserTraffic.Count) non-loopback endpoint(s) in browser child processes. Re-run with -StrictChildren to fail on browser traffic.")
}

$firewallResults = @()
if ($VerifyFirewall) {
    $requiredExes = @('OfflineDesktopAgent.exe', 'llama-server.exe')
    try {
        $blockRules = @(Get-NetFirewallRule -Direction Outbound -Enabled True -Action Block -ErrorAction Stop)
        $matchedByExe = @{}
        foreach ($exe in $requiredExes) {
            $matchedByExe[$exe] = New-Object 'System.Collections.Generic.List[string]'
        }

        foreach ($rule in $blockRules) {
            $appFilters = @(Get-NetFirewallApplicationFilter -AssociatedNetFirewallRule $rule -ErrorAction SilentlyContinue)
            foreach ($appFilter in $appFilters) {
                $program = [string]$appFilter.Program
                if ([string]::IsNullOrWhiteSpace($program)) {
                    continue
                }

                foreach ($exe in $requiredExes) {
                    if ($program.ToLowerInvariant().EndsWith("\$($exe.ToLowerInvariant())") -or $program.ToLowerInvariant() -eq $exe.ToLowerInvariant()) {
                        $matchedByExe[$exe].Add([string]$rule.DisplayName)
                    }
                }
            }
        }

        foreach ($exe in $requiredExes) {
            $ruleNames = @($matchedByExe[$exe])
            $hasRule = $ruleNames.Count -gt 0
            $firewallResults += [pscustomobject]@{
                Executable = $exe
                OutboundBlockRulePresent = $hasRule
                RuleNames = $ruleNames
            }
            if (-not $hasRule) {
                $failures.Add("No enabled outbound Windows Firewall Block rule found for $exe.")
            }
        }
    }
    catch {
        $failures.Add("Failed to query Windows Firewall rules: $($_.Exception.Message)")
    }
}

$passed = ($failures.Count -eq 0)
$report = [pscustomobject]@{
    TimestampUtc = [DateTime]::UtcNow.ToString('o')
    Passed = $passed
    MonitoredProcesses = @($procByPid.Values | Sort-Object ProcessName, Id | ForEach-Object {
        [pscustomobject]@{ Name = $_.ProcessName; Pid = $_.Id }
    })
    LlamaLoopbackListeners = @($llamaLoopbackListeners)
    TcpConnections = @($tcpRecords)
    UdpEndpoints = @($udpRecords)
    NonLoopbackTcpViolations = @($badTcp)
    NonLoopbackUdpViolations = @($badUdp)
    BrowserChildEndpoints = @($browserTraffic)
    FirewallChecks = @($firewallResults)
    Warnings = @($warnings)
    Failures = @($failures)
}

if ($Json) {
    $report | ConvertTo-Json -Depth 6
}
else {
    Write-Host "Network isolation audit (TCP + UDP + child process tree):"
    if ($report.MonitoredProcesses.Count -gt 0) {
        $report.MonitoredProcesses | Format-Table -AutoSize
    }
    if ($tcpRecords.Count -gt 0) {
        Write-Host "TCP endpoints:"
        $tcpRecords | Format-Table Protocol, ProcessName, Pid, State, LocalAddress, LocalPort, RemoteAddress, RemotePort, IsBrowserChild -AutoSize
    }
    if ($udpRecords.Count -gt 0) {
        Write-Host "UDP endpoints:"
        $udpRecords | Format-Table Protocol, ProcessName, Pid, LocalAddress, LocalPort, IsBrowserChild -AutoSize
    }
    if ($firewallResults.Count -gt 0) {
        Write-Host "Windows Firewall outbound block rules:"
        $firewallResults | Format-Table -AutoSize
    }
    foreach ($w in $warnings) {
        Write-Warning $w
    }
    foreach ($f in $failures) {
        Write-Error $f -ErrorAction Continue
    }
}

if (-not $passed) {
    exit 1
}

if (-not $Json) {
    Write-Host "Network isolation check passed."
}
