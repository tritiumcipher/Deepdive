using System.Text.RegularExpressions;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Execution;

/// <summary>
/// Records verified tool sequences into reusable workflows and replays them deterministically
/// with zero LLM tokens while still enforcing IPermissionService and confirmation prompts via IToolRegistry.
/// </summary>
public sealed partial class WorkflowReplayEngine
{
    private readonly object _gate = new();
    private WorkflowDefinition? _recording;

    public bool IsRecording
    {
        get
        {
            lock (_gate)
            {
                return _recording is not null;
            }
        }
    }

    public void StartRecording(string name, string description = "")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Workflow name is required.", nameof(name));
        }

        lock (_gate)
        {
            _recording = new WorkflowDefinition
            {
                Name = name.Trim(),
                Description = description?.Trim() ?? string.Empty,
                CreatedUtc = DateTimeOffset.UtcNow
            };
        }
    }

    public void RecordStep(ToolCall call, ToolResult result)
    {
        if (!result.Success)
        {
            return;
        }

        lock (_gate)
        {
            if (_recording is null)
            {
                return;
            }

            // Skip meta/observation-only workflow recording tools.
            if (call.Name.Equals("save_workflow", StringComparison.OrdinalIgnoreCase) ||
                call.Name.Equals("list_workflows", StringComparison.OrdinalIgnoreCase) ||
                call.Name.Equals("run_workflow", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _recording.Steps.Add(new ToolCall
            {
                Name = call.Name,
                Arguments = new Dictionary<string, string>(call.Arguments, StringComparer.OrdinalIgnoreCase)
            });
        }
    }

    public WorkflowDefinition? StopRecording()
    {
        lock (_gate)
        {
            var finished = _recording;
            _recording = null;
            if (finished is not null)
            {
                finished.Parameters = ExtractParameterNames(finished.Steps);
            }

            return finished;
        }
    }

    public static List<string> ExtractParameterNames(IEnumerable<ToolCall> steps)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in steps)
        {
            foreach (var value in step.Arguments.Values)
            {
                foreach (Match match in PlaceholderRegex().Matches(value ?? string.Empty))
                {
                    names.Add(match.Groups[1].Value);
                }
            }
        }

        return [.. names];
    }

    public static async Task<(bool Success, int CompletedSteps, string Summary)> ReplayAsync(
        WorkflowDefinition workflow,
        IToolRegistry tools,
        IReadOnlyDictionary<string, string>? parameters,
        Action<string, string>? emit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(tools);

        if (workflow.Steps.Count == 0)
        {
            return (false, 0, $"Workflow '{workflow.Name}' has no steps.");
        }

        var completed = 0;
        for (var i = 0; i < workflow.Steps.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var template = workflow.Steps[i];
            var resolvedArgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in template.Arguments)
            {
                var value = Substitute(pair.Value, parameters);
                resolvedArgs[pair.Key] = value;
            }

            var call = new ToolCall
            {
                Name = template.Name,
                Arguments = resolvedArgs
            };

            emit?.Invoke($"[Replay {i + 1}/{workflow.Steps.Count}] Running {call.Name} (0 tokens)...", "action");
            var result = await tools.ExecuteAsync(call, cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                var msg = $"Workflow '{workflow.Name}' stopped at step {i + 1} ({call.Name}): {result.Error}";
                emit?.Invoke(msg, "error");
                return (false, completed, msg);
            }

            completed++;
            emit?.Invoke($"[Replay {i + 1}/{workflow.Steps.Count}] {result.Summary}", "result");
        }

        workflow.RunCount++;
        workflow.LastRunUtc = DateTimeOffset.UtcNow;
        return (true, completed, $"Replayed workflow '{workflow.Name}' ({completed}/{workflow.Steps.Count} steps, 0 LLM tokens).");
    }

    private static string Substitute(string input, IReadOnlyDictionary<string, string>? parameters)
    {
        if (string.IsNullOrEmpty(input) || parameters is null || parameters.Count == 0)
        {
            return input ?? string.Empty;
        }

        return PlaceholderRegex().Replace(input, match =>
        {
            var key = match.Groups[1].Value;
            return parameters.TryGetValue(key, out var replacement) ? replacement : match.Value;
        });
    }

    [GeneratedRegex(@"\{\{([A-Za-z0-9_.-]+)\}\}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex PlaceholderRegex();
}
