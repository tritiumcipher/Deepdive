# Technical architecture

Offline Desktop Agent is a native Windows process. WPF owns the UI. Windows UI Automation and Win32 perform deterministic desktop work. Gemma 4 E2B runs only inside a local llama.cpp CPU child process.

## Processes

1. `OfflineDesktopAgent.exe` — WPF, orchestration, permissions, UI Automation, SQLite.
2. `llama-server.exe` — started only when a task needs the model, bound to `127.0.0.1` on a random port, killed on unload.
3. Optional `whisper-cli.exe` / `piper.exe` — started only for push-to-talk or speech, then released.

Only one AI model is loaded at a time. Speech and vision stay unloaded unless requested.

## Control loop

OBSERVE → PLAN → VALIDATE → EXECUTE → VERIFY → CONTINUE

The model emits structured tool calls. The registry validates arguments, checks permissions, asks for confirmation on irreversible actions, executes with a timeout, and returns a structured result. Success is reported only after verification tools or verified file-system results.

## Interaction priority

1. Windows UI Automation
2. Keyboard shortcuts
3. Win32 window activation and input
4. Optional browser DOM automation when explicitly enabled
5. Windows OCR
6. On-demand screenshot / Gemma vision
7. Coordinate click as last fallback

## Safety

- No unrestricted PowerShell or shell tools
- Path allowlist and restricted system directories
- Confirmation for deletion and administrative applications
- Observed document/web text is untrusted
- Emergency stop button and global hotkey
- Held keys and mouse buttons released on cancel

## Data locations

`%LOCALAPPDATA%\OfflineDesktopAgent\`

- models, settings, database, task-history, logs, cache, temporary-screenshots, speech-models
