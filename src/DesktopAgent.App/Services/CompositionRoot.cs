using System.Text.Json;
using DesktopAgent.AI.Gemma;
using DesktopAgent.AppAdapters;
using DesktopAgent.Automation;
using DesktopAgent.Core.Execution;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;
using DesktopAgent.Core.Permissions;
using DesktopAgent.Speech;
using DesktopAgent.Storage;
using DesktopAgent.Vision;

namespace DesktopAgent.App.Services;

public sealed class CompositionRoot : IAsyncDisposable
{
    public required AgentSettings Settings { get; init; }
    public required PermissionService Permissions { get; init; }
    public required EmergencyStopService EmergencyStop { get; init; }
    public required DesktopController Desktop { get; init; }
    public required ResourceMonitor Resources { get; init; }
    public required LlamaCppClient Llm { get; init; }
    public required FileOperations Files { get; init; }
    public required VisionPipeline Vision { get; init; }
    public required OfflineSpeechService Speech { get; init; }
    public required SqliteTaskStore Store { get; init; }
    public required ToolRegistry Tools { get; init; }
    public required AgentOrchestrator Orchestrator { get; init; }
    public required AdapterRegistry Adapters { get; init; }
    public required IConfirmationPrompt Confirmation { get; init; }
    public required SessionObserver Observer { get; init; }
    public required PrivacyGuard Privacy { get; init; }
    public required TakeoverMonitor Takeover { get; init; }
    public required IOverlayGuide Overlay { get; init; }
    public required IAgentPointer Pointer { get; init; }

    public static async Task<CompositionRoot> CreateAsync(IConfirmationPrompt confirmation, IOverlayGuide overlay)
    {
        AppPaths.EnsureCreated();
        var store = new SqliteTaskStore(AppPaths.DatabaseFile);
        await store.InitializeAsync(CancellationToken.None).ConfigureAwait(false);
        var settings = await store.LoadSettingsAsync(CancellationToken.None).ConfigureAwait(false);
        ApplyFirstRunDefaults(settings);
        ApplyProfile(settings);

        var permissions = new PermissionService(settings);
        var emergency = new EmergencyStopService();
        var desktop = new DesktopController(permissions);
        var pointer = new AgentPointer(overlay, desktop.Mouse, () => permissions.Settings.ActionSpeed);
        desktop.UsePointer(pointer);
        var resources = new ResourceMonitor();
        var llm = new LlamaCppClient(resources, () => permissions.Settings);
        var files = new FileOperations(permissions);
        var vision = new VisionPipeline(desktop, permissions, AppPaths.Screenshots);
        var speech = new OfflineSpeechService(AppPaths.SpeechModels);
        var adapters = new AdapterRegistry(desktop);
        var observer = new SessionObserver(desktop, permissions);
        var privacy = new PrivacyGuard(AppPaths.Screenshots, AppPaths.SpeechModels, AppPaths.Cache);
        var takeover = new TakeoverMonitor();
        var tools = new ToolRegistry(permissions, confirmation, emergency);
        RegisterTools(tools, desktop, files, vision, adapters, observer, overlay);
        var orchestrator = new AgentOrchestrator(llm, tools, desktop, permissions, emergency, store, observer, overlay, privacy);
        await store.DeleteExpiredAsync(settings.HistoryRetentionDays, CancellationToken.None).ConfigureAwait(false);

        return new CompositionRoot
        {
            Settings = settings,
            Permissions = permissions,
            EmergencyStop = emergency,
            Desktop = desktop,
            Resources = resources,
            Llm = llm,
            Files = files,
            Vision = vision,
            Speech = speech,
            Store = store,
            Tools = tools,
            Orchestrator = orchestrator,
            Adapters = adapters,
            Confirmation = confirmation,
            Observer = observer,
            Privacy = privacy,
            Takeover = takeover,
            Overlay = overlay,
            Pointer = pointer
        };
    }

    public async Task SaveSettingsAsync(AgentSettings settings)
    {
        ApplyProfile(settings);
        Permissions.UpdateSettings(settings);
        Settings.Profile = settings.Profile;
        await Store.SaveSettingsAsync(settings, CancellationToken.None).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await Llm.DisposeAsync().ConfigureAwait(false);
    }

    private static void ApplyFirstRunDefaults(AgentSettings settings)
    {
        var repo = AppPaths.FindRepoRoot();
        if (string.IsNullOrWhiteSpace(settings.LlamaRuntimeDirectory))
        {
            var runtime = Path.Combine(repo, "runtime", "llama-cpu");
            if (Directory.Exists(runtime))
            {
                settings.LlamaRuntimeDirectory = runtime;
            }
        }

        if (string.IsNullOrWhiteSpace(settings.ModelPath))
        {
            var candidates = new[]
            {
                Path.Combine(AppPaths.Models, "gemma-4-E2B_q4_0-it.gguf"),
                Path.Combine(repo, "models", "gemma-4-E2B_q4_0-it.gguf")
            };
            settings.ModelPath = candidates.FirstOrDefault(File.Exists) ?? candidates[0];
        }

        if (string.IsNullOrWhiteSpace(settings.MmprojPath))
        {
            var mmproj = Path.Combine(repo, "models", "gemma-4-E2B-it-mmproj.gguf");
            settings.MmprojPath = mmproj;
        }

        if (settings.CpuThreads <= 0)
        {
            settings.CpuThreads = Math.Max(2, Environment.ProcessorCount / 2);
        }
    }

    private static void ApplyProfile(AgentSettings settings)
    {
        var totalRam = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (settings.Profile == ResourceProfileKind.Custom)
        {
            settings.ContextLength = Math.Clamp(settings.ContextLength, 1024, 4096);
            return;
        }

        if (settings.Profile == ResourceProfileKind.Balanced && totalRam > 10L * 1024 * 1024 * 1024)
        {
            settings.ContextLength = 4096;
            settings.MaxGeneratedTokens = 768;
            settings.ModelUnloadIdleSeconds = 300;
            settings.ScreenshotMaxWidth = 1280;
            settings.ScreenshotMaxHeight = 720;
            return;
        }

        settings.Profile = ResourceProfileKind.LowMemory;
        settings.ContextLength = 2048;
        settings.BatchSize = 128;
        settings.MaxGeneratedTokens = 512;
        settings.ModelUnloadIdleSeconds = 90;
        settings.EnableVisionModel = false;
        settings.ScreenshotMaxWidth = 960;
        settings.ScreenshotMaxHeight = 540;
        settings.CpuThreads = Math.Clamp(settings.CpuThreads, 2, Math.Max(2, Environment.ProcessorCount / 2));
    }

    private static void RegisterTools(
        ToolRegistry registry,
        DesktopController desktop,
        FileOperations files,
        VisionPipeline vision,
        AdapterRegistry adapters,
        SessionObserver observer,
        IOverlayGuide overlay)
    {
        foreach (var definition in ToolCatalog.All)
        {
            registry.Register(new DelegateTool(definition, async (call, token) =>
            {
                return call.Name switch
                {
                    "get_active_window" => ToolResult.Ok("Read the active window.", JsonSerializer.Serialize(desktop.GetActiveWindow()), true),
                    "list_open_windows" => ToolResult.Ok("Listed open windows.", JsonSerializer.Serialize(desktop.ListOpenWindows()), true),
                    "inspect_window" => InspectWindow(desktop, call),
                    "inspect_accessible_controls" => ToolResult.Ok(
                        "Inspected accessible controls.",
                        JsonSerializer.Serialize(desktop.InspectAccessibleControls(ParseLong(call, "handle"), Get(call, "name_contains"), ParseInt(call, "max_controls", 80))),
                        true),
                    "open_application" => await Run(async () =>
                    {
                        await desktop.OpenApplicationAsync(Get(call, "application")!, Get(call, "arguments"), token).ConfigureAwait(false);
                        var active = desktop.GetActiveWindow();
                        return ToolResult.Ok($"Opened {Get(call, "application")}. Active window: {active?.Title}", JsonSerializer.Serialize(active), active is not null);
                    }),
                    "activate_window" => await Run(async () =>
                    {
                        await desktop.ActivateWindowAsync(ParseLong(call, "handle"), Get(call, "title_contains"), token).ConfigureAwait(false);
                        return ToolResult.Ok("Activated the requested window.", JsonSerializer.Serialize(desktop.GetActiveWindow()), true);
                    }),
                    "click_element" => await Run(async () =>
                    {
                        AnnotateTarget(desktop, overlay, Get(call, "name"), Get(call, "automation_id"), "Click");
                        await desktop.ClickElementAsync(Get(call, "name"), Get(call, "automation_id"), Get(call, "control_type"), token).ConfigureAwait(false);
                        return ToolResult.Ok("Clicked the accessible control. Verify the resulting UI state.");
                    }),
                    "enter_text" => await Run(async () =>
                    {
                        await desktop.EnterTextAsync(Get(call, "text")!, Get(call, "name"), Get(call, "automation_id"), token).ConfigureAwait(false);
                        return ToolResult.Ok("Entered text. Verify the field contents.");
                    }),
                    "press_key" => await Run(async () =>
                    {
                        await desktop.PressKeyAsync(Get(call, "key")!, token).ConfigureAwait(false);
                        return ToolResult.Ok($"Pressed {Get(call, "key")}.");
                    }),
                    "scroll_window" => await Run(async () =>
                    {
                        await desktop.ScrollWindowAsync(ParseInt(call, "delta", -3), token).ConfigureAwait(false);
                        return ToolResult.Ok("Scrolled the window.");
                    }),
                    "create_directory" => files.CreateDirectory(Get(call, "path")!),
                    "list_directory" => files.ListDirectory(Get(call, "path")!),
                    "read_text_file" => files.ReadTextFile(Get(call, "path")!, ParseInt(call, "max_chars", 8000)),
                    "move_file" => files.MoveFile(Get(call, "source")!, Get(call, "destination")!),
                    "copy_file" => files.CopyFile(Get(call, "source")!, Get(call, "destination")!),
                    "rename_file" => files.RenameFile(Get(call, "path")!, Get(call, "new_name")!),
                    "search_files" => files.SearchFiles(Get(call, "directory")!, Get(call, "pattern")!, ParseInt(call, "max_results", 50)),
                    "open_file" => await OpenFile(desktop, files, call, token),
                    "capture_screenshot" => await vision.CaptureScreenshotAsync(ParseBool(call, "active_window_only", true), token),
                    "extract_screen_text" => await vision.ExtractScreenTextAsync(ParseBool(call, "active_window_only", true), token),
                    "verify_file_exists" => files.VerifyFileExists(Get(call, "path")!),
                    "verify_action_result" => VerifyAction(desktop, files, call),
                    "delete_file" => files.DeleteFile(Get(call, "path")!),
                    "find_duplicate_files" => files.FindDuplicateFiles(Get(call, "directory")!, ParseInt(call, "max_results", 20)),
                    "observe_session" => ToolResult.Ok(observer.DescribeLatest(), JsonSerializer.Serialize(observer.Latest), observer.Latest is not null),
                    "annotate_control" => AnnotateControl(desktop, overlay, call),
                    "clear_annotations" => ClearAnnotations(overlay),
                    "adapter_intent" => await RunAdapter(adapters, call, token),
                    _ => ToolResult.Fail("Unhandled tool.")
                };
            }));
        }
    }

    private static ToolResult AnnotateControl(DesktopController desktop, IOverlayGuide overlay, ToolCall call)
    {
        var target = desktop.FindControlBounds(Get(call, "name"), Get(call, "automation_id"));
        if (target is null)
        {
            return ToolResult.Fail("The control to annotate was not found.");
        }

        overlay.Annotate(new OverlayAnnotation
        {
            Kind = Get(call, "kind") ?? "circle",
            Label = Get(call, "label") ?? target.Name,
            X = target.X,
            Y = target.Y,
            Width = target.Width,
            Height = target.Height
        });
        return ToolResult.Ok($"Annotated {target.Name}.", JsonSerializer.Serialize(target), true);
    }

    private static void AnnotateTarget(DesktopController desktop, IOverlayGuide overlay, string? name, string? automationId, string label)
    {
        var target = desktop.FindControlBounds(name, automationId);
        if (target is null)
        {
            return;
        }

        overlay.Annotate(new OverlayAnnotation
        {
            Kind = "circle",
            Label = label,
            X = target.X,
            Y = target.Y,
            Width = target.Width,
            Height = target.Height
        });
    }

    private static ToolResult ClearAnnotations(IOverlayGuide overlay)
    {
        overlay.ClearAnnotations();
        return ToolResult.Ok("Cleared overlay annotations.", verified: true);
    }

    private static ToolResult InspectWindow(DesktopController desktop, ToolCall call)
    {
        var handle = ParseLong(call, "handle");
        var window = handle is > 0
            ? desktop.Windows.FromHandle(new IntPtr(handle.Value))
            : desktop.GetActiveWindow();
        return window is null
            ? ToolResult.Fail("No window is available to inspect.")
            : ToolResult.Ok($"Inspected {window.Title}.", JsonSerializer.Serialize(window), true);
    }

    private static async Task<ToolResult> OpenFile(DesktopController desktop, FileOperations files, ToolCall call, CancellationToken token)
    {
        var path = Get(call, "path")!;
        var verify = files.VerifyFileExists(path);
        if (!verify.Success)
        {
            return verify;
        }

        await desktop.OpenApplicationAsync("explorer", path, token).ConfigureAwait(false);
        return ToolResult.Ok($"Opened {path}.");
    }

    private static ToolResult VerifyAction(DesktopController desktop, FileOperations files, ToolCall call)
    {
        if (!string.IsNullOrWhiteSpace(Get(call, "path")))
        {
            return files.VerifyFileExists(Get(call, "path")!);
        }

        var active = desktop.GetActiveWindow();
        if (!string.IsNullOrWhiteSpace(Get(call, "window_title_contains")))
        {
            var expected = Get(call, "window_title_contains")!;
            return active is not null && active.Title.Contains(expected, StringComparison.OrdinalIgnoreCase)
                ? ToolResult.Ok($"Verified window title contains '{expected}'.", JsonSerializer.Serialize(active), true)
                : ToolResult.Fail($"Active window title does not contain '{expected}'.");
        }

        if (!string.IsNullOrWhiteSpace(Get(call, "control_name")))
        {
            var name = Get(call, "control_name")!;
            var controls = desktop.InspectAccessibleControls(null, name, 20);
            return controls.Count > 0
                ? ToolResult.Ok($"Verified control '{name}'.", JsonSerializer.Serialize(controls), true)
                : ToolResult.Fail($"Control '{name}' was not found.");
        }

        return ToolResult.Fail("verify_action_result needs a path, window title, or control name.");
    }

    private static async Task<ToolResult> RunAdapter(AdapterRegistry adapters, ToolCall call, CancellationToken token)
    {
        var adapter = adapters.Find(Get(call, "application")!);
        if (adapter is null)
        {
            return ToolResult.Fail("No adapter is registered for that application.");
        }

        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var json = Get(call, "arguments_json");
        if (!string.IsNullOrWhiteSpace(json))
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (parsed is not null)
            {
                foreach (var pair in parsed)
                {
                    args[pair.Key] = pair.Value;
                }
            }
        }

        return await adapter.ExecuteIntentAsync(Get(call, "intent")!, args, token).ConfigureAwait(false);
    }

    private static async Task<ToolResult> Run(Func<Task<ToolResult>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return ToolResult.Fail(ex.Message);
        }
    }

    private static string? Get(ToolCall call, string name) =>
        call.Arguments.TryGetValue(name, out var value) ? value : null;

    private static int ParseInt(ToolCall call, string name, int fallback) =>
        int.TryParse(Get(call, name), out var value) ? value : fallback;

    private static long? ParseLong(ToolCall call, string name) =>
        long.TryParse(Get(call, name), out var value) ? value : null;

    private static bool ParseBool(ToolCall call, string name, bool fallback) =>
        bool.TryParse(Get(call, name), out var value) ? value : fallback;
}
