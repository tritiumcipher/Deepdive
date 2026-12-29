using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Execution;

public sealed class DelegateTool : ITool
{
    private readonly Func<ToolCall, CancellationToken, Task<ToolResult>> _handler;

    public DelegateTool(ToolDefinition definition, Func<ToolCall, CancellationToken, Task<ToolResult>> handler)
    {
        Definition = definition;
        _handler = handler;
    }

    public ToolDefinition Definition { get; }

    public Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken) =>
        _handler(call, cancellationToken);
}

public sealed class ToolRegistry : IToolRegistry
{
    private readonly Dictionary<string, ITool> _tools = new(StringComparer.OrdinalIgnoreCase);
    private readonly IPermissionService _permissions;
    private readonly IConfirmationPrompt _confirmation;
    private readonly IEmergencyStop _emergencyStop;

    public ToolRegistry(IPermissionService permissions, IConfirmationPrompt confirmation, IEmergencyStop emergencyStop)
    {
        _permissions = permissions;
        _confirmation = confirmation;
        _emergencyStop = emergencyStop;
    }

    public IReadOnlyList<ToolDefinition> Definitions => _tools.Values.Select(t => t.Definition).ToList();

    public void Register(ITool tool) => _tools[tool.Definition.Name] = tool;

    public bool TryGet(string name, out ITool tool) => _tools.TryGetValue(name, out tool!);

    public async Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _emergencyStop.Token);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();

        var validation = _permissions.ValidateToolCall(call);
        if (!validation.Success)
        {
            return validation;
        }

        if (!_tools.TryGetValue(call.Name, out var tool))
        {
            return ToolResult.Fail($"Unknown tool '{call.Name}'.");
        }

        foreach (var parameter in tool.Definition.Parameters.Where(p => p.Required))
        {
            if (!call.Arguments.TryGetValue(parameter.Name, out var value) || string.IsNullOrWhiteSpace(value))
            {
                return ToolResult.Fail($"Missing required argument '{parameter.Name}' for tool '{call.Name}'.");
            }
        }

        if (_permissions.RequiresConfirmation(call.Name, call.Arguments, out var request) && request is not null)
        {
            var approved = await _confirmation.ConfirmAsync(request, token).ConfigureAwait(false);
            if (!approved)
            {
                return ToolResult.Fail("User denied the requested action.");
            }
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(tool.Definition.Timeout);
        try
        {
            return await tool.ExecuteAsync(call, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_emergencyStop.IsStopRequested)
        {
            return ToolResult.Fail("Emergency stop cancelled the action.");
        }
        catch (OperationCanceledException)
        {
            return ToolResult.Fail($"Tool '{call.Name}' timed out or was cancelled.");
        }
        catch (Exception ex)
        {
            return ToolResult.Fail($"Tool '{call.Name}' failed: {ex.Message}");
        }
    }
}

public static class ToolCatalog
{
    public static IReadOnlyList<ToolDefinition> All { get; } =
    [
        Def("get_active_window", "Return the currently focused window.", RiskLevel.Low),
        Def("list_open_windows", "List visible top-level windows.", RiskLevel.Low),
        Def("inspect_window", "Inspect a window title, process, and bounds.", RiskLevel.Low,
            Opt("handle", "integer", "Window handle. Defaults to the active window.")),
        Def("inspect_accessible_controls", "List accessible UI controls in a window.", RiskLevel.Low,
            Opt("handle", "integer", "Window handle. Defaults to the active window."),
            Opt("name_contains", "string", "Optional name filter."),
            Opt("max_controls", "integer", "Maximum controls to return.")),
        Def("open_application", "Open an approved application.", RiskLevel.Medium,
            Req("application", "string", "Approved application name such as notepad or excel."),
            Opt("arguments", "string", "Optional document path or safe argument.")),
        Def("activate_window", "Bring a window to the foreground.", RiskLevel.Low,
            Opt("handle", "integer", "Window handle."),
            Opt("title_contains", "string", "Partial window title.")),
        Def("click_element", "Click an accessible control by name or automation id.", RiskLevel.Medium,
            Opt("name", "string", "Control name."),
            Opt("automation_id", "string", "Control automation id."),
            Opt("control_type", "string", "Optional control type such as Button.")),
        Def("enter_text", "Enter text into a named field or the focused control.", RiskLevel.Medium,
            Req("text", "string", "Text to enter."),
            Opt("name", "string", "Target control name."),
            Opt("automation_id", "string", "Target automation id.")),
        Def("press_key", "Press a key or shortcut such as CTRL+S or ENTER.", RiskLevel.Medium,
            Req("key", "string", "Key or shortcut.")),
        Def("scroll_window", "Scroll the active window.", RiskLevel.Low,
            Req("delta", "integer", "Scroll amount. Positive is up, negative is down.")),
        Def("create_directory", "Create a directory inside an allowed location.", RiskLevel.Medium,
            Req("path", "string", "Directory path.")),
        Def("list_directory", "List files in an allowed directory.", RiskLevel.Low,
            Req("path", "string", "Directory path.")),
        Def("read_text_file", "Read a text file from an allowed directory.", RiskLevel.Medium,
            Req("path", "string", "File path."),
            Opt("max_chars", "integer", "Maximum characters to read.")),
        Def("move_file", "Move a file within allowed directories.", RiskLevel.High,
            Req("source", "string", "Source path."),
            Req("destination", "string", "Destination path.")),
        Def("copy_file", "Copy a file within allowed directories.", RiskLevel.Medium,
            Req("source", "string", "Source path."),
            Req("destination", "string", "Destination path.")),
        Def("rename_file", "Rename a file in an allowed directory.", RiskLevel.Medium,
            Req("path", "string", "Existing file path."),
            Req("new_name", "string", "New file name.")),
        Def("search_files", "Search for files in an allowed directory.", RiskLevel.Low,
            Req("directory", "string", "Directory to search."),
            Req("pattern", "string", "Search pattern such as *.pdf."),
            Opt("max_results", "integer", "Maximum results.")),
        Def("open_file", "Open a file with its associated approved application.", RiskLevel.Medium,
            Req("path", "string", "File path.")),
        Def("capture_screenshot", "Capture a downscaled screenshot on demand.", RiskLevel.Medium,
            Opt("active_window_only", "boolean", "Capture only the active window when true.")),
        Def("extract_screen_text", "Run Windows OCR on a targeted screenshot.", RiskLevel.Medium,
            Opt("active_window_only", "boolean", "OCR only the active window when true.")),
        Def("verify_file_exists", "Verify that a file or directory exists.", RiskLevel.Low,
            Req("path", "string", "Path to verify.")),
        Def("verify_action_result", "Verify a window title, control, or file after an action.", RiskLevel.Low,
            Opt("window_title_contains", "string", "Expected window title fragment."),
            Opt("control_name", "string", "Expected control name."),
            Opt("path", "string", "Expected file or directory path.")),
        Def("delete_file", "Permanently delete a file after confirmation.", RiskLevel.Critical,
            Req("path", "string", "File path.")),
        Def("find_duplicate_files", "Find duplicate files and report them without deleting.", RiskLevel.Low,
            Req("directory", "string", "Directory to scan."),
            Opt("max_results", "integer", "Maximum duplicate groups.")),
        Def("observe_session", "Read the latest live desktop observation from the current session.", RiskLevel.Low),
        Def("annotate_control", "Circle or label a control on the screen overlay.", RiskLevel.Low,
            Opt("name", "string", "Control name to annotate."),
            Opt("label", "string", "Short guidance text."),
            Opt("kind", "string", "circle, arrow, or label.")),
        Def("clear_annotations", "Remove overlay drawings and notes.", RiskLevel.Low),
        Def("adapter_intent", "Run an application adapter intent such as notepad.save.", RiskLevel.Medium,
            Req("application", "string", "Adapter id."),
            Req("intent", "string", "Intent name."),
            Opt("arguments_json", "string", "JSON object of intent arguments."))
    ];

    private static ToolDefinition Def(string name, string description, RiskLevel risk, params ToolParameter[] parameters) =>
        new()
        {
            Name = name,
            Description = description,
            Risk = risk,
            RequiresConfirmation = risk >= RiskLevel.Critical,
            Timeout = TimeSpan.FromSeconds(risk >= RiskLevel.High ? 30 : 20),
            Parameters = parameters
        };

    private static ToolParameter Req(string name, string type, string description) =>
        new() { Name = name, Type = type, Description = description, Required = true };

    private static ToolParameter Opt(string name, string type, string description) =>
        new() { Name = name, Type = type, Description = description, Required = false };
}
