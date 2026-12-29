# Offline packaging

Production packaging is an offline Windows x64 layout:

1. Self-contained or framework-dependent publish of `OfflineDesktopAgent.exe`
2. `runtime\llama-cpu` CPU binaries
3. Separate optional model pack containing the official GGUF files
4. First-run hardware detection selects Low Memory on machines with 10 GB RAM or less

The application must not download .NET, llama.cpp, or model weights at runtime.

A full MSI/EXE installer can be produced after the runtime and model pack layout are frozen. This repository currently documents the layout and provides the runnable Debug build.

## .NET runtime strategy

Development uses a portable .NET 8 SDK inside the workspace so the system-wide machine is left unchanged. A production installer should either:

- ship a self-contained win-x64 publish, or
- require the .NET 8 Desktop Runtime to be installed beforehand from an offline redistributable.
