# RAM budget

These figures are planning limits, not measured guarantees. Actual working set must be measured with the WPF process and `llama-server` together.

## Development machine at project start

- CPU: AMD Ryzen 7 8845HS, 8 cores / 16 threads
- Installed RAM: 13.81 GB
- Free RAM during inspection: about 0.6–1.1 GB
- Dedicated GPU: not required; Radeon 780M is ignored
- .NET SDK: not installed system-wide; portable SDK used inside the workspace

Because free memory was already low, Gemma was not loaded during the first implementation pass. Loading a 3.35 GB mapped model on a machine with ~1 GB free would page heavily and would not produce an honest baseline.

## Measured baseline on this machine, model unloaded

Measured after launching `OfflineDesktopAgent.exe` with the portable .NET 8 runtime:

- Working set: about 133–170 MB
- Private bytes: about 76–95 MB
- `llama-server` was not running
- Combined working set reported by the UI: about 142–162 MB
- GPU layers: 0
- Model file: missing, so inference was not attempted

These are idle WPF measurements only. They are not a loaded-model baseline.

## Planned budgets

| Component | Low-memory target | Notes |
| --- | --- | --- |
| WPF + automation, model unloaded | measure | Baseline without llama.cpp |
| llama.cpp + Gemma E2B Q4_0, 2048 ctx, cache-ram 0 | measure | Include mapped weights, KV, runtime |
| OCR / screenshot | transient | Released after use |
| Whisper Tiny / Piper | transient | Never loaded with Gemma under pressure |

The official 2.9 GB weight estimate is not the process RAM requirement. The published GGUF file is about 3.35 GB. Measure private bytes and working set after load and after unload.

## Policy

- Never consume all available RAM
- Enter low-memory mode when Windows memory load is high or free RAM is under 1.5 GB
- Unload the model after the configured idle timeout
- Do not terminate unrelated user applications
