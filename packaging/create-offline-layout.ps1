<#
.SYNOPSIS
    Creates a self-contained (or framework-dependent) offline deployment layout with
    CPU-only runtime checks, GPU DLL ban checks, and a SHA256SUMS.txt manifest.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$RuntimeId = 'win-x64',
    [string]$OutputDir,
    [switch]$FrameworkDependent,
    [switch]$AllowMissingRuntime,
    [switch]$IncludeGpu
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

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

$out = if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    Join-Path $root 'artifacts/offline-layout'
}
else {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
}

$runtimeSrc = Join-Path $root 'runtime/llama-cpu'
$serverExe = Join-Path $runtimeSrc 'llama-server.exe'
if (-not (Test-Path -LiteralPath $serverExe -PathType Leaf)) {
    if (-not $AllowMissingRuntime) {
        throw "Required CPU runtime binary not found: '$serverExe'. Place the CPU-only llama.cpp build in runtime/llama-cpu, or pass -AllowMissingRuntime to stage app binaries only."
    }
    Write-Warning "llama-server.exe is missing from '$runtimeSrc'. Layout will be incomplete for inference until the CPU-only llama.cpp runtime is copied into app/runtime/llama-cpu."
}

$gpuDllPatterns = @(
    'ggml-cuda*.dll',
    'ggml-vulkan*.dll',
    'ggml-opencl*.dll',
    'ggml-sycl*.dll',
    'ggml-hip*.dll',
    'ggml-rocm*.dll',
    'cublas*.dll',
    'cudart*.dll',
    'vulkan-*.dll',
    'opencl*.dll',
    'sycl*.dll',
    'amdhip*.dll'
)

function Assert-NoGpuDlls {
    param([string]$SearchDir)
    if (-not (Test-Path -LiteralPath $SearchDir)) {
        return
    }
    $found = New-Object 'System.Collections.Generic.List[string]'
    foreach ($file in @(Get-ChildItem -LiteralPath $SearchDir -Recurse -File)) {
        $lower = $file.Name.ToLowerInvariant()
        foreach ($pattern in $gpuDllPatterns) {
            if ($lower -like $pattern) {
                $found.Add($file.FullName)
                break
            }
        }
    }
    if ($found.Count -gt 0) {
        throw "Detected banned GPU backend DLL(s) in CPU-only offline layout:`n - $($found -join "`n - ")`nRemove them or pass -IncludeGpu explicitly."
    }
}

if (-not $IncludeGpu) {
    Assert-NoGpuDlls -SearchDir $runtimeSrc
}

if (Test-Path -LiteralPath $out) {
    Remove-Item -LiteralPath $out -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $out | Out-Null

$appOut = Join-Path $out 'app'
$selfContainedValue = if ($FrameworkDependent) { 'false' } else { 'true' }
$publishArgs = @(
    'publish',
    (Join-Path $root 'src/DesktopAgent.App/DesktopAgent.App.csproj'),
    '-c', $Configuration,
    '-r', $RuntimeId,
    '--self-contained', $selfContainedValue,
    '-o', $appOut
)

Write-Host "Using dotnet: $dotnet"
Write-Host "Publishing ($Configuration, $RuntimeId, self-contained=$selfContainedValue)..."
& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$runtimeDst = Join-Path $appOut 'runtime/llama-cpu'
New-Item -ItemType Directory -Force -Path $runtimeDst | Out-Null
if (Test-Path -LiteralPath $runtimeSrc) {
    Copy-Item -Path (Join-Path $runtimeSrc '*') -Destination $runtimeDst -Recurse -Force
}

if (-not $IncludeGpu) {
    Assert-NoGpuDlls -SearchDir $appOut
}

$modelPackDir = Join-Path $out 'model-pack'
New-Item -ItemType Directory -Force -Path $modelPackDir | Out-Null
@"
Offline Desktop Agent - Local Model & Speech Pack Instructions
==============================================================

The application never downloads model weights or speech packs at runtime.

1. Primary Gemma 4 model (required for AI planning):
   Place gemma-4-E2B_q4_0-it.gguf in this folder or install it into
   %LOCALAPPDATA%\OfflineDesktopAgent\models\ using:
     scripts\install-model-offline.ps1 -SourceGguf <path> [-ExpectedSha256 <hash>]

2. Optional Gemma 4 multimodal vision projector (higher RAM):
   Place gemma-4-E2B-it-mmproj.gguf alongside the primary model, or pass:
     scripts\install-model-offline.ps1 -SourceGguf <model> -MmprojSource <mmproj>

3. Optional offline speech models (push-to-talk / TTS):
   Place inside %LOCALAPPDATA%\OfflineDesktopAgent\speech-models\:
     - whisper-cli.exe and a ggml-*.bin model (e.g. ggml-tiny.bin) for STT
     - piper.exe and a *.onnx voice model (plus matching .json config) for TTS

4. CPU-only runtime:
   Verify app\runtime\llama-cpu\llama-server.exe is present with zero GPU DLLs.
"@ | Set-Content -LiteralPath (Join-Path $modelPackDir 'README.txt') -Encoding UTF8

$manifestPath = Join-Path $out 'SHA256SUMS.txt'
$outPrefix = ([System.IO.Path]::GetFullPath($out).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)) + [System.IO.Path]::DirectorySeparatorChar
$files = @(Get-ChildItem -LiteralPath $out -Recurse -File | Where-Object { $_.FullName -ne $manifestPath })
$entries = foreach ($file in $files) {
    $full = [System.IO.Path]::GetFullPath($file.FullName)
    $rel = $full.Substring($outPrefix.Length).Replace('\', '/')
    $hash = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash.ToLowerInvariant()
    [pscustomobject]@{ Rel = $rel; Line = "$hash  $rel" }
}
$sortedLines = @($entries | Sort-Object { $_.Rel } | ForEach-Object { $_.Line })
$manifestContent = if ($sortedLines.Count -gt 0) { ($sortedLines -join "`n") + "`n" } else { '' }
[System.IO.File]::WriteAllText($manifestPath, $manifestContent, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Offline layout created at $out"
Write-Host "Generated SHA-256 manifest at $manifestPath ($($sortedLines.Count) files)."
Write-Host "This is a folder layout, not an MSI. No network is required to run app/OfflineDesktopAgent.exe."
