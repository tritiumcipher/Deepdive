# Dependency list

## Required to build

- .NET 8 SDK (this workspace uses a portable 8.0.428 copy under `.tools\dotnet`)
- Windows 10/11 x64

## Required to run the agent

- .NET 8 Desktop Runtime, or the SDK used for development
- llama.cpp Windows x64 CPU build (`runtime\llama-cpu`)
- Official Gemma 4 E2B QAT Q4_0 GGUF, installed deliberately from a local file

## NuGet packages

- Microsoft.Data.Sqlite 8.0.11
- Microsoft.NET.Test.Sdk, xunit, xunit.runner.visualstudio (tests only)

## Not used

- Electron, Chromium bundling, Docker
- OpenAI, Gemini API, Claude, or any cloud inference API
- CUDA, Vulkan, DirectML, OpenCL, SYCL
- Telemetry or analytics SDKs

## Optional offline packs

- whisper.cpp + Whisper Tiny for push-to-talk
- Piper + a local voice model for TTS
- Gemma multimodal projector GGUF for on-demand vision
