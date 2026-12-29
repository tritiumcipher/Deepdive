param(
    [Parameter(Mandatory = $true)]
    [string]$SourceGguf,
    [string]$SourceMmproj
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path $SourceGguf)) {
    throw "Model file not found: $SourceGguf"
}

$destDir = Join-Path $env:LOCALAPPDATA 'OfflineDesktopAgent\models'
New-Item -ItemType Directory -Force -Path $destDir | Out-Null
Copy-Item $SourceGguf (Join-Path $destDir 'gemma-4-E2B_q4_0-it.gguf') -Force
if ($SourceMmproj) {
    if (-not (Test-Path $SourceMmproj)) { throw "Projector file not found: $SourceMmproj" }
    Copy-Item $SourceMmproj (Join-Path $destDir 'gemma-4-E2B-it-mmproj.gguf') -Force
}

Write-Host "Installed model files into $destDir"
Write-Host "The application never downloads weights during normal execution."
