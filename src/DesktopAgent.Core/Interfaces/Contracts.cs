using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Interfaces;

public interface ILlmClient
{
    ModelStatus Status { get; }
    Task LoadAsync(CancellationToken cancellationToken);
    Task UnloadAsync(CancellationToken cancellationToken);
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken);
}

public interface IDesktopController
{
    WindowInfo? GetActiveWindow();
    IReadOnlyList<WindowInfo> ListOpenWindows();
    IReadOnlyList<AccessibleControlInfo> InspectWindow(long? handle, int maxControls);
    IReadOnlyList<AccessibleControlInfo> InspectAccessibleControls(long? handle, string? nameContains, int maxControls);
    Task OpenApplicationAsync(string application, string? arguments, CancellationToken cancellationToken);
    Task ActivateWindowAsync(long? handle, string? titleContains, CancellationToken cancellationToken);
    Task ClickElementAsync(string? name, string? automationId, string? controlType, CancellationToken cancellationToken);
    Task EnterTextAsync(string text, string? name, string? automationId, CancellationToken cancellationToken);
    Task PressKeyAsync(string key, CancellationToken cancellationToken);
    Task ScrollWindowAsync(int delta, CancellationToken cancellationToken);
    Task ReleaseHeldInputsAsync();
}

public interface IFileOperations
{
    ToolResult CreateDirectory(string path);
    ToolResult ListDirectory(string path);
    ToolResult ReadTextFile(string path, int maxChars);
    ToolResult MoveFile(string source, string destination);
    ToolResult CopyFile(string source, string destination);
    ToolResult RenameFile(string path, string newName);
    ToolResult SearchFiles(string directory, string pattern, int maxResults);
    ToolResult VerifyFileExists(string path);
    ToolResult DeleteFile(string path);
    ToolResult FindDuplicateFiles(string directory, int maxResults);
}

public interface IVisionService
{
    Task<ToolResult> CaptureScreenshotAsync(bool activeWindowOnly, CancellationToken cancellationToken);
    Task<ToolResult> ExtractScreenTextAsync(bool activeWindowOnly, CancellationToken cancellationToken);
    Task<ToolResult> InterpretImageAsync(string imagePath, string question, CancellationToken cancellationToken);
}

public interface ISpeechService
{
    bool RecognitionAvailable { get; }
    bool SynthesisAvailable { get; }
    Task<string> RecognizePushToTalkAsync(TimeSpan maxDuration, CancellationToken cancellationToken);
    Task SpeakAsync(string text, CancellationToken cancellationToken);
    Task InterruptSpeechAsync();
}

public interface IPermissionService
{
    AgentSettings Settings { get; }
    void UpdateSettings(AgentSettings settings);
    bool IsPathAllowed(string path, out string reason);
    bool IsApplicationApproved(string application, out string reason);
    bool RequiresConfirmation(string toolName, IReadOnlyDictionary<string, string> arguments, out ConfirmationRequest? request);
    ToolResult ValidateToolCall(ToolCall call);
}

public interface IConfirmationPrompt
{
    Task<bool> ConfirmAsync(ConfirmationRequest request, CancellationToken cancellationToken);
}

public interface IResourceMonitor
{
    ResourceSnapshot Capture(bool modelLoaded, int? llamaProcessId);
    HardwareProfile DetectHardware();
    ResourceProfileKind ResolveProfile(AgentSettings settings);
}

public interface IEmergencyStop
{
    bool IsStopRequested { get; }
    CancellationToken Token { get; }
    event EventHandler? StopRequested;
    void RequestStop(string reason);
    void Reset();
}

public interface ITaskHistoryStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveTaskAsync(AgentTaskRecord task, CancellationToken cancellationToken);
    Task<IReadOnlyList<AgentTaskRecord>> GetRecentAsync(int count, CancellationToken cancellationToken);
    Task SaveSettingsAsync(AgentSettings settings, CancellationToken cancellationToken);
    Task<AgentSettings> LoadSettingsAsync(CancellationToken cancellationToken);
    Task SaveWorkflowAsync(WorkflowDefinition workflow, CancellationToken cancellationToken);
    Task<IReadOnlyList<WorkflowDefinition>> ListWorkflowsAsync(CancellationToken cancellationToken);
    Task DeleteExpiredAsync(int retentionDays, CancellationToken cancellationToken);
}

public interface ITool
{
    ToolDefinition Definition { get; }
    Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken);
}

public interface IToolRegistry
{
    IReadOnlyList<ToolDefinition> Definitions { get; }
    bool TryGet(string name, out ITool tool);
    Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken);
}

public interface IAgentOrchestrator
{
    AgentTaskRecord? CurrentTask { get; }
    event EventHandler<TaskEvent>? Activity;
    event EventHandler<TaskRunState>? StateChanged;
    Task<AgentTaskRecord> RunAsync(string prompt, CancellationToken cancellationToken);
    void Steer(string instruction);
    void Pause();
    void Resume();
}

public interface IOverlayGuide
{
    void ShowCaption(string text);
    void Annotate(OverlayAnnotation annotation);
    void ClearAnnotations();
    void ShowReview(string message);
    Task ShowCursorAsync();
    Task HideCursorAsync();
    Task MoveCursorAsync(int screenX, int screenY, int durationMs, CancellationToken cancellationToken);
    Task PulseClickAsync();
}

public interface IAgentPointer
{
    Task ShowAsync();
    Task HideAsync();
    Task MoveToAsync(int x, int y, CancellationToken cancellationToken);
    Task ClickAsync(int x, int y, CancellationToken cancellationToken);
}

public interface ISessionObserver
{
    SessionObservation? Latest { get; }
    void Start();
    void Stop();
    string DescribeLatest();
}

public interface IPrivacyGuard
{
    void PurgeCaptures();
}

public interface ITakeoverMonitor
{
    event EventHandler? UserTookOver;
    void Start();
    void Stop();
    void NotifyAutomatedInput();
}

public interface IApplicationAdapter
{
    string ApplicationId { get; }
    bool CanHandle(WindowInfo window);
    Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken);
}
