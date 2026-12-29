$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_ROOT = Join-Path $root '.tools\dotnet'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$exe = Join-Path $root 'src\DesktopAgent.App\bin\Debug\net8.0-windows10.0.19041.0\OfflineDesktopAgent.exe'
if (-not (Test-Path $exe)) {
    throw "Build the application first with scripts\build.ps1"
}
Start-Process -FilePath $exe
