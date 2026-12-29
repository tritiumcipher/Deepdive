# Network isolation test

1. Disconnect the machine from the internet, or disable the adapter.
2. Start Offline Desktop Agent.
3. Run a local task that loads Gemma from disk.
4. Run `scripts/network-isolation-test.ps1`.

Pass criteria:

- `llama-server` listens only on `127.0.0.1`
- The WPF process has no telemetry or update endpoints
- No model download occurs

The browser being controlled may access a site only when the user explicitly asks for that task. The AI engine itself must not depend on the network.
