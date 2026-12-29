<#
.SYNOPSIS
    Launches OfflineDesktopAgent.exe using a validated portable or system .NET runtime.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string]$TargetFramework = 'net8.0-windows10.0.19041.0',
    [switch]$Wait,
    [string[]]$Arguments = @()
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$portableRoot = Join-Path $root '.tools/dotnet'

if (Test-Path $portableRoot) {
    $env:DOTNET_ROOT = $portableRoot
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
}

$exe = Join-Path $root "src/DesktopAgent.App/bin/$Configuration/$TargetFramework/OfflineDesktopAgent.exe"
if (-not (Test-Path $exe)) {
    throw "Executable not found at '$exe'. Build first with: scripts/build.ps1 -Configuration $Configuration"
}

$startParams = @{ FilePath = $exe }
if ($Arguments.Count -gt 0) {
    $startParams['ArgumentList'] = $Arguments
}
if ($Wait) {
    $startParams['Wait'] = $true
}

Start-Process @startParams
