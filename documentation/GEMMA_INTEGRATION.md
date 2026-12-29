# Gemma 4 integration plan

Primary model: `google/gemma-4-E2B-it-qat-q4_0-gguf`

Expected local file: `gemma-4-E2B_q4_0-it.gguf` (published size about 3.35 GB)

Optional projector: `gemma-4-E2B-it-mmproj.gguf` (about 987 MB), loaded only when vision is enabled and memory allows.

## Runtime contract

`ILlmClient` hides llama.cpp. The orchestrator never talks to HTTP directly.

Tool calling uses llama-server's OpenAI-compatible `/v1/chat/completions` with `tools` always present. Thinking stays enabled because Gemma 4 tool calls are more reliable with reasoning. Assistant turns replay `reasoning_content`.

If the server returns native `<|tool_call>call:...` text instead of `tool_calls`, the parser accepts that form as well.

## Model installation

Weights are never downloaded by the application. Copy a local GGUF with `scripts/install-model-offline.ps1`.

## Sampling

temperature 1.0, top_p 0.95, top_k 64, matching the Gemma 4 model card.
