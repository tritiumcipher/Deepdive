<#
.SYNOPSIS
    Builds OfflineDesktopAgent.sln and optionally runs tests with portable-SDK fallback.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$NoTest,
    [switch]$NoRestore,
    [string]$Runtime = '',
    [switch]$EnableWindowsTargeting
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$sln = Join-Path $root 'OfflineDesktopAgent.sln'

$portableRoot = Join-Path $root '.tools/dotnet'
$portableCliHome = Join-Path $root '.tools/dotnet-home'
$portableNuget = Join-Path $root '.tools/nuget-packages'

if (Test-Path $portableRoot) {
    $env:DOTNET_ROOT = $portableRoot
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
}
if (Test-Path $portableCliHome) {
    $env:DOTNET_CLI_HOME = $portableCliHome
}
if (Test-Path $portableNuget) {
    $env:NUGET_PACKAGES = $portableNuget
}

$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_NOLOGO = '1'

$dotnetCandidates = @(
    (Join-Path $portableRoot 'dotnet.exe'),
    (Join-Path $portableRoot 'dotnet')
)
$dotnet = $null
foreach ($candidate in $dotnetCandidates) {
    if (Test-Path $candidate) {
        $dotnet = $candidate
        break
    }
}
if (-not $dotnet) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) {
        $dotnet = $cmd.Source
    }
}
if (-not $dotnet) {
    throw "Neither portable .tools/dotnet nor a system 'dotnet' executable on PATH was found."
}

$buildArgs = @('build', $sln, '-c', $Configuration)
if ($NoRestore) {
    $buildArgs += '--no-restore'
}
if (-not [string]::IsNullOrWhiteSpace($Runtime)) {
    $buildArgs += @('-r', $Runtime)
}
if ($EnableWindowsTargeting) {
    $buildArgs += '-p:EnableWindowsTargeting=true'
}

Write-Host "Using dotnet: $dotnet"
Write-Host "Building $Configuration..."
& $dotnet @buildArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE."
}

if (-not $NoTest) {
    $testArgs = @('test', $sln, '-c', $Configuration, '--no-build')
    if ($EnableWindowsTargeting) {
        $testArgs += '-p:EnableWindowsTargeting=true'
    }
    Write-Host "Testing $Configuration..."
    & $dotnet @testArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet test failed with exit code $LASTEXITCODE."
    }
}
