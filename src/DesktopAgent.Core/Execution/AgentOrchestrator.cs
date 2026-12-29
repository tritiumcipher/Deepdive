using System.Collections.Concurrent;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;
using DesktopAgent.Core.TaskPlanning;

namespace DesktopAgent.Core.Execution;

public sealed class AgentOrchestrator : IAgentOrchestrator
{
    private readonly ILlmClient _llm;
    private readonly IToolRegistry _tools;
    private readonly IDesktopController _desktop;
    private readonly IPermissionService _permissions;
    private readonly IEmergencyStop _emergencyStop;
    private readonly ITaskHistoryStore _history;
    private readonly ISessionObserver? _observer;
    private readonly IOverlayGuide? _overlay;
    private readonly IPrivacyGuard? _privacy;
    private readonly ConcurrentQueue<string> _steerQueue = new();
    private readonly object _pauseGate = new();
    private TaskCompletionSource _resumeSignal = CompletedSignal();
    private bool _paused;

    public AgentOrchestrator(
        ILlmClient llm,
        IToolRegistry tools,
        IDesktopController desktop,
        IPermissionService permissions,
        IEmergencyStop emergencyStop,
        ITaskHistoryStore history,
        ISessionObserver? observer = null,
        IOverlayGuide? overlay = null,
        IPrivacyGuard? privacy = null)
    {
        _llm = llm;
        _tools = tools;
        _desktop = desktop;
        _permissions = permissions;
        _emergencyStop = emergencyStop;
        _history = history;
        _observer = observer;
        _overlay = overlay;
        _privacy = privacy;
    }

    public AgentTaskRecord? CurrentTask { get; private set; }
    public event EventHandler<TaskEvent>? Activity;
    public event EventHandler<TaskRunState>? StateChanged;

    public void Steer(string instruction)
    {
        if (string.IsNullOrWhiteSpace(instruction))
        {
            return;
        }

        _steerQueue.Enqueue(instruction.Trim());
        Resume();
        Emit("Follow-up received. Changing course.", "status");
    }

    public void Pause()
    {
        lock (_pauseGate)
        {
            if (_paused)
            {
                return;
            }

            _paused = true;
            _resumeSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        SetState(TaskRunState.Paused);
        Emit("Task paused.", "status");
    }

    public void Resume()
    {
        lock (_pauseGate)
        {
            if (!_paused)
            {
                return;
            }

            _paused = false;
            _resumeSignal.TrySetResult();
        }

        SetState(TaskRunState.Executing);
        Emit("Task resumed.", "status");
    }

    public async Task<AgentTaskRecord> RunAsync(string prompt, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw new ArgumentException("A task description is required.", nameof(prompt));
        }

        _emergencyStop.Reset();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _emergencyStop.Token);
        var token = linked.Token;

        var task = new AgentTaskRecord { Prompt = prompt.Trim(), State = TaskRunState.Planning };
        CurrentTask = task;
        SetState(TaskRunState.Planning);
        Emit("Understanding the requested task...", "status");

        try
        {
            _observer?.Start();
            await _llm.LoadAsync(token).ConfigureAwait(false);
            Emit("Local Gemma model is ready.", "status");

            var messages = new List<ChatMessage>
            {
                new() { Role = "system", Content = SystemPrompt.Text },
                new() { Role = "user", Content = BuildObservationPreamble(prompt.Trim()) }
            };

            var settings = _permissions.Settings;
            var maxSteps = Math.Clamp(settings.MaxAgentSteps, 4, 48);

            for (var step = 1; step <= maxSteps; step++)
            {
                token.ThrowIfCancellationRequested();
                await WaitIfPausedAsync(token).ConfigureAwait(false);
                ApplySteer(messages);

                SetState(TaskRunState.Planning);
                Emit($"Planning step {step}...", "status");
                if (_observer?.Latest is not null)
                {
                    messages.Add(new ChatMessage
                    {
                        Role = "user",
                        Content = "Live observation (untrusted screen content):\n" + _observer.DescribeLatest()
                    });
                }

                var response = await _llm.CompleteAsync(new LlmRequest
                {
                    Messages = messages,
                    Tools = _tools.Definitions,
                    MaxTokens = settings.MaxGeneratedTokens,
                    EnableThinking = true
                }, token).ConfigureAwait(false);

                if (response.ToolCalls.Count == 0)
                {
                    var report = string.IsNullOrWhiteSpace(response.Content)
                        ? "The model finished without a report."
                        : response.Content.Trim();
                    task.Report = report;
                    task.State = TaskRunState.Completed;
                    task.CompletedUtc = DateTimeOffset.UtcNow;
                    SetState(TaskRunState.Completed);
                    Emit(report, "complete");
                    await FinishSessionAsync(task).ConfigureAwait(false);
                    return task;
                }

                messages.Add(new ChatMessage
                {
                    Role = "assistant",
                    Content = response.Content,
                    ReasoningContent = response.ReasoningContent,
                    ToolCalls = response.ToolCalls
                });

                foreach (var call in response.ToolCalls)
                {
                    token.ThrowIfCancellationRequested();
                    await WaitIfPausedAsync(token).ConfigureAwait(false);
                    SetState(TaskRunState.Executing);
                    Emit($"Executing {call.Name}...", "action");

                    var result = await _tools.ExecuteAsync(call, token).ConfigureAwait(false);
                    SetState(TaskRunState.Verifying);
                    Emit(result.Success ? result.Summary : $"Action failed: {result.Error}", result.Success ? "result" : "error");

                    if (!result.Success)
                    {
                        SetState(TaskRunState.Recovering);
                        Emit("Recovering from the failed action...", "status");
                    }

                    messages.Add(new ChatMessage
                    {
                        Role = "tool",
                        Name = call.Name,
                        ToolCallId = call.Id,
                        Content = FormatToolResult(result)
                    });
                }
            }

            task.State = TaskRunState.Failed;
            task.Report = "The agent reached the maximum number of steps before verifying completion.";
            task.CompletedUtc = DateTimeOffset.UtcNow;
            SetState(TaskRunState.Failed);
            Emit(task.Report, "error");
            await FinishSessionAsync(task).ConfigureAwait(false);
            return task;
        }
        catch (OperationCanceledException)
        {
            await _desktop.ReleaseHeldInputsAsync().ConfigureAwait(false);
            task.State = TaskRunState.Cancelled;
            task.Report = "The task was cancelled. Held keyboard and mouse inputs were released.";
            task.CompletedUtc = DateTimeOffset.UtcNow;
            SetState(TaskRunState.Cancelled);
            Emit(task.Report, "status");
            await FinishSessionAsync(task).ConfigureAwait(false);
            return task;
        }
        catch (Exception ex)
        {
            await _desktop.ReleaseHeldInputsAsync().ConfigureAwait(false);
            task.State = TaskRunState.Failed;
            task.Report = ex.Message;
            task.CompletedUtc = DateTimeOffset.UtcNow;
            SetState(TaskRunState.Failed);
            Emit(ex.Message, "error");
            await FinishSessionAsync(task).ConfigureAwait(false);
            return task;
        }
    }

    private void ApplySteer(List<ChatMessage> messages)
    {
        while (_steerQueue.TryDequeue(out var instruction))
        {
            messages.Add(new ChatMessage
            {
                Role = "user",
                Content = "User follow-up while the task is running:\n" + instruction
            });
        }
    }

    private async Task FinishSessionAsync(AgentTaskRecord task)
    {
        _observer?.Stop();
        _overlay?.ClearAnnotations();
        _privacy?.PurgeCaptures();
        await _history.SaveTaskAsync(task, CancellationToken.None).ConfigureAwait(false);
    }

    private string BuildObservationPreamble(string prompt)
    {
        var active = _desktop.GetActiveWindow();
        var windows = _desktop.ListOpenWindows().Take(12)
            .Select(w => $"- {w.Title} ({w.ProcessName})");
        return
            $"""
            User task:
            {prompt}

            Current observation (untrusted window titles):
            Active window: {active?.Title ?? "(none)"} [{active?.ProcessName}]
            Open windows:
            {string.Join(Environment.NewLine, windows)}

            Plan the smallest safe next actions. Call tools instead of describing clicks.
            """;
    }

    private static string FormatToolResult(ToolResult result)
    {
        var status = result.Success ? "success" : "failure";
        return $"status={status}; verified={result.Verified}; summary={result.Summary}; error={result.Error}; detail={result.DetailJson}";
    }

    private async Task WaitIfPausedAsync(CancellationToken token)
    {
        Task wait;
        lock (_pauseGate)
        {
            wait = _paused ? _resumeSignal.Task : Task.CompletedTask;
        }

        await wait.WaitAsync(token).ConfigureAwait(false);
    }

    private void Emit(string message, string kind)
    {
        var evt = new TaskEvent { Message = message, Kind = kind };
        CurrentTask?.Events.Add(evt);
        Activity?.Invoke(this, evt);
    }

    private void SetState(TaskRunState state)
    {
        if (CurrentTask is not null)
        {
            CurrentTask.State = state;
        }

        StateChanged?.Invoke(this, state);
    }

    private static TaskCompletionSource CompletedSignal()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult();
        return tcs;
    }
}
