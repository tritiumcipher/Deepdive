using System.Text.Json;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Execution;

public sealed class LoopCheckResult
{
    public bool IsLooping { get; init; }
    public bool ShouldAbort { get; init; }
    public string Guidance { get; init; } = string.Empty;
    public int RepeatCount { get; init; }
}

/// <summary>
/// Detects repeated identical or oscillating (A-B-A-B) tool calls so the agent recovers
/// early instead of burning all MaxAgentSteps on a stall.
/// </summary>
public sealed class LoopDetector
{
    private readonly List<(string Signature, bool Success)> _history = [];
    private readonly int _warnThreshold;
    private readonly int _abortThreshold;

    public LoopDetector(int warnThreshold = 2, int abortThreshold = 4)
    {
        _warnThreshold = Math.Max(2, warnThreshold);
        _abortThreshold = Math.Max(_warnThreshold + 1, abortThreshold);
    }

    public LoopCheckResult Record(ToolCall call, ToolResult result)
    {
        var signature = BuildSignature(call);
        _history.Add((signature, result.Success));

        var tailRepeats = CountTrailingIdentical(signature);
        if (tailRepeats >= _abortThreshold)
        {
            return new LoopCheckResult
            {
                IsLooping = true,
                ShouldAbort = true,
                RepeatCount = tailRepeats,
                Guidance = $"Aborting loop: '{call.Name}' repeated {tailRepeats} times with identical arguments."
            };
        }

        if (tailRepeats >= _warnThreshold)
        {
            var reason = result.Success ? "without making new progress" : "and kept failing";
            return new LoopCheckResult
            {
                IsLooping = true,
                ShouldAbort = false,
                RepeatCount = tailRepeats,
                Guidance = $"Loop warning: '{call.Name}' was called {tailRepeats} times with identical arguments {reason}. Inspect the current state and try a different approach."
            };
        }

        var oscillationCycles = CountTrailingAlternation();
        if (oscillationCycles >= 3)
        {
            return new LoopCheckResult
            {
                IsLooping = true,
                ShouldAbort = true,
                RepeatCount = oscillationCycles,
                Guidance = $"Aborting oscillating loop: the last {oscillationCycles * 2} tool calls alternated between the same two actions."
            };
        }

        if (oscillationCycles == 2)
        {
            return new LoopCheckResult
            {
                IsLooping = true,
                ShouldAbort = false,
                RepeatCount = oscillationCycles,
                Guidance = "Loop warning: your last actions alternated back and forth (A-B-A-B). Choose a different tool or report what is blocking progress."
            };
        }

        return new LoopCheckResult { IsLooping = false, ShouldAbort = false, RepeatCount = tailRepeats };
    }

    public void Reset() => _history.Clear();

    private int CountTrailingIdentical(string signature)
    {
        var count = 0;
        for (var i = _history.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_history[i].Signature, signature, StringComparison.Ordinal))
            {
                count++;
            }
            else
            {
                break;
            }
        }

        return count;
    }

    private int CountTrailingAlternation()
    {
        if (_history.Count < 4)
        {
            return 0;
        }

        var a = _history[^2].Signature;
        var b = _history[^1].Signature;
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return 0;
        }

        var cycles = 0;
        for (var i = _history.Count - 2; i >= 0; i -= 2)
        {
            if (string.Equals(_history[i].Signature, a, StringComparison.Ordinal) &&
                string.Equals(_history[i + 1].Signature, b, StringComparison.Ordinal))
            {
                cycles++;
            }
            else
            {
                break;
            }
        }

        return cycles;
    }

    private static string BuildSignature(ToolCall call)
    {
        var ordered = call.Arguments
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(kv => kv.Key.ToLowerInvariant(), kv => kv.Value ?? string.Empty);
        return $"{call.Name.ToLowerInvariant()}:{JsonSerializer.Serialize(ordered)}";
    }
}
