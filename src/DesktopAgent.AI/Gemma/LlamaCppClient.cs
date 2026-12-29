using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DesktopAgent.AI.LlamaRuntime;
using DesktopAgent.AI.ToolCalling;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.AI.Gemma;

public sealed class LlamaCppClient : ILlmClient, IAsyncDisposable
{
    private readonly LlamaServerHost _host = new();
    private readonly SemaphoreSlim _inferenceGate = new(1, 1);
    private readonly IResourceMonitor _resources;
    private readonly Func<AgentSettings> _settings;
    private DateTimeOffset _lastUseUtc = DateTimeOffset.MinValue;
    private readonly Timer _idleTimer;

    public LlamaCppClient(IResourceMonitor resources, Func<AgentSettings> settings)
    {
        _resources = resources;
        _settings = settings;
        _idleTimer = new Timer(OnIdle, null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
    }

    public int? ProcessId => _host.ProcessId;

    public ModelStatus Status
    {
        get
        {
            var settings = _settings();
            var modelPresent = !string.IsNullOrWhiteSpace(settings.ModelPath) && File.Exists(settings.ModelPath);
            return new ModelStatus
            {
                RuntimePresent = File.Exists(Path.Combine(ResolveRuntimeHint(settings), "llama-server.exe")),
                ModelPresent = modelPresent,
                Loaded = _host.IsRunning,
                ModelPath = settings.ModelPath,
                ModelFileBytes = modelPresent ? new FileInfo(settings.ModelPath).Length : 0,
                ContextLength = settings.ContextLength,
                GpuLayers = 0,
                Endpoint = _host.Endpoint,
                Detail = _host.IsRunning ? "Gemma is loaded on CPU via llama.cpp." : "Model is unloaded."
            };
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (_host.IsRunning)
        {
            _lastUseUtc = DateTimeOffset.UtcNow;
            return;
        }

        var settings = _settings();
        var profile = _resources.ResolveProfile(settings);
        await _host.StartAsync(settings, profile, cancellationToken).ConfigureAwait(false);
        _lastUseUtc = DateTimeOffset.UtcNow;
    }

    public async Task UnloadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _host.StopAsync().ConfigureAwait(false);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: false, compacting: false);
    }

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        if (!await _inferenceGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("A local inference request is already running. Concurrent requests are rejected.");
        }

        try
        {
            await LoadAsync(cancellationToken).ConfigureAwait(false);
            var started = Stopwatch.StartNew();
            var payload = BuildPayload(request);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var httpResponse = await _host.Http.PostAsync($"{_host.Endpoint}/v1/chat/completions", content, cancellationToken).ConfigureAwait(false);
            var body = await httpResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!httpResponse.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Local inference failed: {(int)httpResponse.StatusCode} {body}");
            }

            _lastUseUtc = DateTimeOffset.UtcNow;
            return ParseResponse(body, started.Elapsed);
        }
        finally
        {
            _inferenceGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _idleTimer.DisposeAsync().ConfigureAwait(false);
        await _host.DisposeAsync().ConfigureAwait(false);
        _inferenceGate.Dispose();
    }

    private void OnIdle(object? state)
    {
        var settings = _settings();
        if (!_host.IsRunning || settings.ModelUnloadIdleSeconds <= 0)
        {
            return;
        }

        if (DateTimeOffset.UtcNow - _lastUseUtc < TimeSpan.FromSeconds(settings.ModelUnloadIdleSeconds))
        {
            return;
        }

        _ = UnloadAsync(CancellationToken.None);
    }

    private static string BuildPayload(LlmRequest request)
    {
        var messages = request.Messages.Select(ToOpenAiMessage).ToList();
        var tools = request.Tools.Select(t => new
        {
            type = "function",
            function = new
            {
                name = t.Name,
                description = t.Description,
                parameters = new
                {
                    type = "object",
                    properties = t.Parameters.ToDictionary(
                        p => p.Name,
                        p => (object)new { type = MapType(p.Type), description = p.Description }),
                    required = t.Parameters.Where(p => p.Required).Select(p => p.Name).ToArray()
                }
            }
        }).ToList();

        var payload = new Dictionary<string, object?>
        {
            ["messages"] = messages,
            ["tools"] = tools,
            ["tool_choice"] = "auto",
            ["temperature"] = request.Temperature,
            ["top_p"] = request.TopP,
            ["top_k"] = request.TopK,
            ["max_tokens"] = request.MaxTokens,
            ["stream"] = false,
            ["chat_template_kwargs"] = new Dictionary<string, object?>
            {
                ["enable_thinking"] = request.EnableThinking
            }
        };
        return JsonSerializer.Serialize(payload);
    }

    private static object ToOpenAiMessage(ChatMessage message)
    {
        if (message.Role == "tool")
        {
            return new
            {
                role = "tool",
                tool_call_id = message.ToolCallId,
                name = message.Name,
                content = message.Content
            };
        }

        if (message.ToolCalls is { Count: > 0 })
        {
            return new
            {
                role = "assistant",
                content = message.Content,
                reasoning_content = message.ReasoningContent,
                tool_calls = message.ToolCalls.Select(c => new
                {
                    id = c.Id,
                    type = "function",
                    function = new
                    {
                        name = c.Name,
                        arguments = JsonSerializer.Serialize(c.Arguments)
                    }
                }).ToArray()
            };
        }

        return new
        {
            role = message.Role,
            content = message.Content,
            reasoning_content = message.ReasoningContent
        };
    }

    private static LlmResponse ParseResponse(string body, TimeSpan latency)
    {
        using var doc = JsonDocument.Parse(body);
        var choice = doc.RootElement.GetProperty("choices")[0];
        var message = choice.GetProperty("message");
        var content = message.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String
            ? contentEl.GetString() ?? string.Empty
            : string.Empty;
        var reasoning = message.TryGetProperty("reasoning_content", out var reasoningEl) && reasoningEl.ValueKind == JsonValueKind.String
            ? reasoningEl.GetString() ?? string.Empty
            : string.Empty;
        var toolCalls = ToolCallParser.ParseOpenAiToolCalls(message);
        if (toolCalls.Count == 0)
        {
            toolCalls = ToolCallParser.ParseNative(content);
        }

        var usage = doc.RootElement.TryGetProperty("usage", out var usageEl) ? usageEl : default;
        return new LlmResponse
        {
            Content = content,
            ReasoningContent = reasoning,
            ToolCalls = toolCalls,
            PromptTokens = usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("prompt_tokens", out var p) ? p.GetInt32() : 0,
            CompletionTokens = usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("completion_tokens", out var c) ? c.GetInt32() : 0,
            Latency = latency,
            TimeToFirstToken = latency
        };
    }

    private static string MapType(string type) => type.ToLowerInvariant() switch
    {
        "integer" => "integer",
        "boolean" => "boolean",
        "number" => "number",
        _ => "string"
    };

    private static string ResolveRuntimeHint(AgentSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.LlamaRuntimeDirectory))
        {
            return settings.LlamaRuntimeDirectory;
        }

        return Path.Combine(AppContext.BaseDirectory, "runtime", "llama-cpu");
    }
}
