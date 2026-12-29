using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.TaskPlanning;

public sealed class ModelSpeedPreset
{
    public required ModelSpeed Speed { get; init; }
    public required bool EnableThinking { get; init; }
    public required int? ThinkingBudgetTokens { get; init; }
    public required int MaxOutputTokens { get; init; }
    public required double Temperature { get; init; }
    public required double TopP { get; init; }
    public required int TopK { get; init; }
    public required bool CompactTools { get; init; }
}

/// <summary>
/// Keeps prompts within local llama.cpp context budgets (especially LowMemory 2048-ctx)
/// while preserving a stable prefix for --cache-ram reuse.
/// </summary>
public sealed class ContextBudgeter
{
    private static readonly HashSet<string> CoreCompactTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "get_active_window",
        "list_open_windows",
        "inspect_accessible_controls",
        "open_application",
        "activate_window",
        "click_element",
        "enter_text",
        "press_key",
        "scroll_window",
        "list_directory",
        "read_text_file",
        "write_text_file",
        "move_file",
        "copy_file",
        "verify_file_exists",
        "verify_action_result",
        "extract_screen_text",
        "observe_session",
        "annotate_control",
        "clear_annotations",
        "adapter_intent",
        "wait_for_idle",
        "delete_file"
    };

    private string? _lastObservationKey;

    public static ModelSpeedPreset ResolvePreset(AgentSettings settings)
    {
        var maxCap = Math.Clamp(settings.MaxGeneratedTokens, 64, 4096);
        return settings.ModelSpeed switch
        {
            ModelSpeed.Fastest => new ModelSpeedPreset
            {
                Speed = ModelSpeed.Fastest,
                EnableThinking = false,
                ThinkingBudgetTokens = 0,
                MaxOutputTokens = Math.Min(maxCap, 256),
                Temperature = 0.1,
                TopP = 0.85,
                TopK = 20,
                CompactTools = true
            },
            ModelSpeed.Thorough => new ModelSpeedPreset
            {
                Speed = ModelSpeed.Thorough,
                EnableThinking = true,
                ThinkingBudgetTokens = Math.Min(maxCap, 512),
                MaxOutputTokens = Math.Max(maxCap, 512),
                Temperature = 0.35,
                TopP = 0.92,
                TopK = 40,
                CompactTools = false
            },
            _ => new ModelSpeedPreset
            {
                Speed = ModelSpeed.Balanced,
                EnableThinking = settings.EnableThinking,
                ThinkingBudgetTokens = settings.EnableThinking ? 192 : 0,
                MaxOutputTokens = Math.Min(maxCap, 512),
                Temperature = 0.2,
                TopP = 0.9,
                TopK = 40,
                CompactTools = settings.ContextLength <= 2048
            }
        };
    }

    public static int EstimateTokens(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        // Conservative heuristic (~3.6 chars/token for mixed JSON + English).
        return (int)Math.Ceiling(text.Length / 3.6);
    }

    public static int EstimateTokens(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools)
    {
        var total = 0;
        foreach (var msg in messages)
        {
            total += 8 + EstimateTokens(msg.Content) + EstimateTokens(msg.ReasoningContent);
            if (msg.ToolCalls is not null)
            {
                foreach (var call in msg.ToolCalls)
                {
                    total += 12 + EstimateTokens(call.Name);
                    foreach (var pair in call.Arguments)
                    {
                        total += 4 + EstimateTokens(pair.Key) + EstimateTokens(pair.Value);
                    }
                }
            }

            if (msg.Images is not null)
            {
                total += msg.Images.Count * 256;
            }
        }

        foreach (var tool in tools)
        {
            total += 24 + EstimateTokens(tool.Name) + EstimateTokens(tool.Description);
            foreach (var p in tool.Parameters)
            {
                total += 10 + EstimateTokens(p.Name) + EstimateTokens(p.Description);
            }
        }

        return total;
    }

    public void Reset() => _lastObservationKey = null;

    public bool ShouldIncludeObservation(SessionObservation? observation)
    {
        if (observation is null)
        {
            return false;
        }

        var key = $"{observation.ActiveWindow}|{observation.ActiveProcess}|{observation.FrameFingerprint}|{observation.ActivityState}|{observation.ActiveDialogs.Count}";
        if (string.Equals(_lastObservationKey, key, StringComparison.Ordinal) && !observation.ScreenChanged)
        {
            return false;
        }

        _lastObservationKey = key;
        return true;
    }

    public static string TruncateHeadTail(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0 || text.Length <= maxChars)
        {
            return text ?? string.Empty;
        }

        if (maxChars < 64)
        {
            return text[..maxChars];
        }

        var marker = $"\n... [truncated {text.Length - maxChars} chars] ...\n";
        var budget = Math.Max(16, maxChars - marker.Length);
        var headLen = (int)(budget * 0.65);
        var tailLen = budget - headLen;
        return string.Concat(text.AsSpan(0, headLen), marker, text.AsSpan(text.Length - tailLen));
    }

    public IReadOnlyList<ToolDefinition> SelectTools(IReadOnlyList<ToolDefinition> allTools, ModelSpeedPreset preset, string? userPrompt)
    {
        if (!preset.CompactTools || allTools.Count <= 20)
        {
            return allTools;
        }

        var prompt = userPrompt ?? string.Empty;
        var selected = new List<ToolDefinition>();
        foreach (var tool in allTools)
        {
            if (CoreCompactTools.Contains(tool.Name) ||
                ShouldIncludeForPrompt(tool.Name, prompt))
            {
                selected.Add(tool);
            }
        }

        return selected.Count > 0 ? selected : allTools;
    }

    public List<ChatMessage> CompactMessages(
        IReadOnlyList<ChatMessage> history,
        int contextLength,
        int reservedOutputTokens,
        IReadOnlyList<ToolDefinition> tools)
    {
        var budget = Math.Max(512, contextLength - reservedOutputTokens - 96);
        var result = new List<ChatMessage>(history.Count);

        // Preserve stable prefix (system prompt + initial user task) for llama.cpp --cache-ram.
        for (var i = 0; i < history.Count; i++)
        {
            var msg = history[i];
            var isLatestAssistant = i >= history.Count - 2 && msg.Role == "assistant";
            result.Add(new ChatMessage
            {
                Role = msg.Role,
                Content = msg.Role == "tool" ? TruncateHeadTail(msg.Content, 1600) : msg.Content,
                ReasoningContent = isLatestAssistant ? msg.ReasoningContent : null,
                ToolCalls = msg.ToolCalls,
                Images = msg.Images,
                ToolCallId = msg.ToolCallId,
                Name = msg.Name
            });
        }

        // Drop oldest middle turns (never system[0] or initial task[1], never latest 2 messages).
        var minProtectedTail = Math.Min(4, result.Count - Math.Min(2, result.Count));
        while (EstimateTokens(result, tools) > budget && result.Count > 2 + minProtectedTail)
        {
            var dropIndex = 2;
            // Keep assistant/tool pairs consistent when trimming.
            if (result[dropIndex].Role == "assistant" && result[dropIndex].ToolCalls is { Count: > 0 })
            {
                var callsCount = result[dropIndex].ToolCalls!.Count;
                result.RemoveAt(dropIndex);
                while (callsCount > 0 && dropIndex < result.Count - minProtectedTail && result[dropIndex].Role == "tool")
                {
                    result.RemoveAt(dropIndex);
                    callsCount--;
                }
            }
            else
            {
                result.RemoveAt(dropIndex);
            }
        }

        // Final hard trim on oversized tool payloads if still over budget.
        if (EstimateTokens(result, tools) > budget)
        {
            for (var i = 2; i < result.Count - 1; i++)
            {
                if (result[i].Role == "tool" && result[i].Content.Length > 400)
                {
                    result[i] = new ChatMessage
                    {
                        Role = result[i].Role,
                        Name = result[i].Name,
                        ToolCallId = result[i].ToolCallId,
                        Content = TruncateHeadTail(result[i].Content, 400)
                    };
                }
            }
        }

        return result;
    }

    private static bool ShouldIncludeForPrompt(string toolName, string prompt)
    {
        var p = prompt.ToLowerInvariant();
        return toolName.ToLowerInvariant() switch
        {
            "find_duplicate_files" => p.Contains("duplicate"),
            "search_files" => p.Contains("search") || p.Contains("find"),
            "rename_file" => p.Contains("rename"),
            "append_text_file" or "replace_in_file" => p.Contains("append") || p.Contains("replace") || p.Contains("edit"),
            "trash_file" or "restore_checkpoint" or "undo_last_file_op" or "list_checkpoints" => p.Contains("undo") || p.Contains("restore") || p.Contains("trash") || p.Contains("checkpoint") || p.Contains("delete"),
            "interpret_image" or "capture_screenshot" => p.Contains("screenshot") || p.Contains("image") || p.Contains("look") || p.Contains("see"),
            "click_at" or "drag_and_drop" or "scroll_at" => p.Contains("drag") || p.Contains("coord") || p.Contains("pixel") || p.Contains("scroll"),
            "wait_for_element" => p.Contains("wait") || p.Contains("load") || p.Contains("appear"),
            "dismiss_annotation" => p.Contains("dismiss") || p.Contains("note") || p.Contains("overlay"),
            "save_workflow" or "list_workflows" or "run_workflow" => p.Contains("workflow") || p.Contains("macro") || p.Contains("replay"),
            _ => false
        };
    }
}
