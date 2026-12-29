# Phase-by-phase implementation plan

## Phase 1 — Native Windows foundation
WPF shell, UI Automation, Win32 input, window enumeration, emergency stop, resource monitor.

## Phase 2 — Gemma 4 CPU inference
llama.cpp child process, loopback-only server, load/unload, structured tool calling, no GPU.

## Phase 3 — Task planning and execution
Observe/plan/validate/execute/verify loop, cancellation, recovery, no fake success.

## Phase 4 — Visual understanding
Targeted capture, downscale, Windows OCR, vision only on demand.

## Phase 5 — Voice
Optional whisper.cpp push-to-talk and Piper TTS. Application remains usable without them.

## Phase 6 — Advanced automation
Adapters for Explorer, browsers, Notepad, Office, VS Code, Terminal. Task history and recorded workflows.

## Phase 7 — Optimization and production
Measure RAM/CPU, keep GPU disabled, offline installer notes, network isolation test.

Work proceeds sequentially, but later-phase modules are present so the application is a single coherent system rather than a UI prototype.
