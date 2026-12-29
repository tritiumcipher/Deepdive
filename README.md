# Offline Desktop Agent

Native Windows computer-use assistant powered by local Google Gemma 4 E2B. CPU-only. No cloud inference.

## What this is

The interface is a top-center control bar, like OpenAI Skydive: type or speak in **Control computer**, watch the work on the desktop, and stop from the bar. There is no dashboard. Gemma plans. Windows UI Automation and Win32 execute. The agent verifies results before reporting completion.

## Build

This workspace includes a portable .NET 8 SDK under `.tools\dotnet` so a system-wide install is not required.

```powershell
$env:DOTNET_CLI_HOME = "$PWD\.tools\dotnet-home"
$env:NUGET_PACKAGES = "$PWD\.tools\nuget-packages"
.\.tools\dotnet\dotnet.exe build OfflineDesktopAgent.sln
.\.tools\dotnet\dotnet.exe test OfflineDesktopAgent.sln
.\scripts\run.ps1
```

This machine did not have a system-wide .NET runtime. `scripts\run.ps1` points `DOTNET_ROOT` at the portable SDK in the workspace. The offline layout under `artifacts\offline-layout\app` is self-contained and does not need a system .NET install.

## Model

The application will not download weights. Copy the official GGUF locally:

```powershell
.\scripts\install-model-offline.ps1 -SourceGguf D:\offline\gemma-4-E2B_q4_0-it.gguf
```

## Safety

Emergency stop: Stop button or `Ctrl+Shift+F12`.

See `documentation\` for architecture, RAM policy, llama.cpp flags, and the network isolation test.
