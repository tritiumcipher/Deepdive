# llama.cpp CPU runtime

This folder holds the Windows x64 CPU-only llama.cpp build.

Required binary: `llama-server.exe`

GPU backends must not be present. The application always starts the server with `-ngl 0`, `--host 127.0.0.1`, `--offline`, and `--cache-ram 0`.
