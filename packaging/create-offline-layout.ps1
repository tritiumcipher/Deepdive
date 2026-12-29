$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $root '.tools\dotnet-home'
$env:NUGET_PACKAGES = Join-Path $root '.tools\nuget-packages'
$env:DOTNET_NOLOGO = '1'
$dotnet = Join-Path $root '.tools\dotnet\dotnet.exe'
$out = Join-Path $root 'artifacts\offline-layout'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force -Path $out | Out-Null

& $dotnet publish (Join-Path $root 'src\DesktopAgent.App\DesktopAgent.App.csproj') `
    -c Release -r win-x64 --self-contained true -o (Join-Path $out 'app')

$runtimeSrc = Join-Path $root 'runtime\llama-cpu'
$runtimeDst = Join-Path $out 'app\runtime\llama-cpu'
New-Item -ItemType Directory -Force -Path $runtimeDst | Out-Null
Copy-Item (Join-Path $runtimeSrc '*') $runtimeDst -Recurse -Force

New-Item -ItemType Directory -Force -Path (Join-Path $out 'model-pack') | Out-Null
@"
Place gemma-4-E2B_q4_0-it.gguf in this folder or in %LOCALAPPDATA%\OfflineDesktopAgent\models.
The application never downloads model weights.
"@ | Set-Content (Join-Path $out 'model-pack\README.txt')

Write-Host "Offline layout created at $out"
Write-Host "This is a folder layout, not an MSI. No network is required to run app\OfflineDesktopAgent.exe."
