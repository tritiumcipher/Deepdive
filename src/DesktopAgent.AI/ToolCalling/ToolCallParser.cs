using System.Text.Json;
using System.Text.RegularExpressions;
using DesktopAgent.Core.Models;

namespace DesktopAgent.AI.ToolCalling;

public static class ToolCallParser
{
    private static readonly Regex NativeCall = new(
        @"<\|tool_call>call:(?<name>[A-Za-z0-9_]+)\{(?<args>.*?)\}<tool_call\|>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    public static IReadOnlyList<ToolCall> ParseOpenAiToolCalls(JsonElement message)
    {
        if (!message.TryGetProperty("tool_calls", out var toolCalls) || toolCalls.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<ToolCall>();
        foreach (var item in toolCalls.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
            if (!item.TryGetProperty("function", out var function))
            {
                continue;
            }

            var name = function.GetProperty("name").GetString() ?? string.Empty;
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (function.TryGetProperty("arguments", out var arguments))
            {
                ParseArguments(arguments, args);
            }

            results.Add(new ToolCall { Id = id, Name = name, Arguments = args });
        }

        return results;
    }

    public static IReadOnlyList<ToolCall> ParseNative(string content)
    {
        var results = new List<ToolCall>();
        foreach (Match match in NativeCall.Matches(content ?? string.Empty))
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            ParseNativeArgs(match.Groups["args"].Value, args);
            results.Add(new ToolCall { Name = match.Groups["name"].Value, Arguments = args });
        }

        return results;
    }

    private static void ParseArguments(JsonElement arguments, Dictionary<string, string> args)
    {
        if (arguments.ValueKind == JsonValueKind.String)
        {
            var raw = arguments.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            using var doc = JsonDocument.Parse(raw);
            ParseObject(doc.RootElement, args);
            return;
        }

        if (arguments.ValueKind == JsonValueKind.Object)
        {
            ParseObject(arguments, args);
        }
    }

    private static void ParseObject(JsonElement obj, Dictionary<string, string> args)
    {
        foreach (var property in obj.EnumerateObject())
        {
            args[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                JsonValueKind.Number => property.Value.ToString(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => property.Value.GetRawText()
            };
        }
    }

    private static void ParseNativeArgs(string raw, Dictionary<string, string> args)
    {
        var matches = Regex.Matches(raw, @"(?<key>[A-Za-z0-9_]+):(?:<\|""\|>(?<s>.*?)<\|""\|>|(?<v>[^,]*))");
        foreach (Match match in matches)
        {
            var value = match.Groups["s"].Success ? match.Groups["s"].Value : match.Groups["v"].Value.Trim();
            args[match.Groups["key"].Value] = value;
        }
    }
}
