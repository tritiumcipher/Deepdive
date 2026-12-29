using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Interfaces;

public interface ILlmClient
{
    ModelStatus Status { get; }
    Task LoadAsync(CancellationToken cancellationToken);
    Task UnloadAsync(CancellationToken cancellationToken);
    Task ReloadAsync(CancellationToken cancellationToken);
    void AbortActiveRequest();
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken);
    Task<LlmResponse> StreamCompleteAsync(LlmRequest request, Action<string> onToken, CancellationToken cancellationToken);
}

public interface IDesktopController
{
    long? LastTargetWindowHandle { get; }
    void RememberTargetWindow(long handle);
    void UsePointer(IAgentPointer pointer);
    WindowInfo? GetActiveWindow();
    IReadOnlyList<WindowInfo> ListOpenWindows();
    IReadOnlyList<AccessibleControlInfo> InspectWindow(long? handle, int maxControls);
    IReadOnlyList<AccessibleControlInfo> InspectAccessibleControls(long? handle, string? nameContains, int maxControls);
    Task OpenApplicationAsync(string application, string? arguments, CancellationToken cancellationToken);
    Task ActivateWindowAsync(long? handle, string? titleContains, CancellationToken cancellationToken);
    Task ClickElementAsync(string? name, string? automationId, string? controlType, CancellationToken cancellationToken);
    Task ClickAtAsync(int x, int y, MouseButtonKind button, int clickCount, CancellationToken cancellationToken);
    Task DragAsync(int fromX, int fromY, int toX, int toY, CancellationToken cancellationToken);
    Task EnterTextAsync(string text, string? name, string? automationId, CancellationToken cancellationToken);
    Task PressKeyAsync(string key, CancellationToken cancellationToken);
    Task ScrollWindowAsync(int delta, CancellationToken cancellationToken);
    Task ScrollAtAsync(int x, int y, int delta, bool horizontal, CancellationToken cancellationToken);
    Task<bool> WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken);
    Task<AccessibleControlInfo?> WaitForElementAsync(string? name, string? automationId, string? controlType, TimeSpan timeout, CancellationToken cancellationToken);
    Task ReleaseHeldInputsAsync();
}

public interface IFileOperations
{
    ToolResult CreateDirectory(string path, CancellationToken cancellationToken = default);
    ToolResult ListDirectory(string path, CancellationToken cancellationToken = default);
    ToolResult ReadTextFile(string path, int maxChars, CancellationToken cancellationToken = default);
    ToolResult WriteTextFile(string path, string content, bool overwrite = true, CancellationToken cancellationToken = default);
    ToolResult AppendTextFile(string path, string content, CancellationToken cancellationToken = default);
    ToolResult ReplaceInFile(string path, string oldText, string newText, bool replaceAll = false, CancellationToken cancellationToken = default);
    ToolResult MoveFile(string source, string destination, CancellationToken cancellationToken = default);
    ToolResult CopyFile(string source, string destination, CancellationToken cancellationToken = default);
    ToolResult RenameFile(string path, string newName, CancellationToken cancellationToken = default);
    ToolResult SearchFiles(string directory, string pattern, int maxResults, CancellationToken cancellationToken = default);
    ToolResult VerifyFileExists(string path, CancellationToken cancellationToken = default);
    ToolResult DeleteFile(string path, CancellationToken cancellationToken = default);
    ToolResult TrashFile(string path, CancellationToken cancellationToken = default);
    ToolResult FindDuplicateFiles(string directory, int maxResults, CancellationToken cancellationToken = default);
    ToolResult ListCheckpoints(int maxResults = 20);
    ToolResult RestoreCheckpoint(string checkpointId);
    ToolResult UndoLastFileOp();
}

public interface IVisionService
{
    Task<ToolResult> CaptureScreenshotAsync(bool activeWindowOnly, CancellationToken cancellationToken);
    Task<ToolResult> ExtractScreenTextAsync(bool activeWindowOnly, CancellationToken cancellationToken);
    Task<OcrResult> ExtractOcrInMemoryAsync(bool activeWindowOnly, CancellationToken cancellationToken);
    Task<ToolResult> InterpretImageAsync(string imagePath, string question, CancellationToken cancellationToken);
    Task<ToolResult> InterpretImageAsync(ReadOnlyMemory<byte> imageBytes, string mimeType, string question, CancellationToken cancellationToken);
}

public interface ISpeechService
{
    bool RecognitionAvailable { get; }
    bool SynthesisAvailable { get; }
    bool IsMuted { get; }
    bool IsListening { get; }
    bool IsSpeaking { get; }
    event EventHandler<SpeechEvent>? SpeechActivity;
    void SetMuted(bool muted);
    Task<string> RecognizePushToTalkAsync(TimeSpan maxDuration, CancellationToken cancellationToken);
    Task<string> RecognizeWithVadAsync(TimeSpan maxDuration, TimeSpan silenceTimeout, CancellationToken cancellationToken);
    Task StartContinuousListeningAsync(CancellationToken cancellationToken);
    Task StopListeningAsync();
    Task SpeakAsync(string text, CancellationToken cancellationToken);
    Task InterruptSpeechAsync();
}

public interface IPermissionService
{
    AgentSettings Settings { get; }
    void UpdateSettings(AgentSettings settings);
    bool IsPathAllowed(string path, out string reason);
    bool IsApplicationApproved(string application, out string reason);
    bool IsUrlAllowed(string url, out string reason);
    RiskAssessment ClassifyRisk(ToolCall call, bool untrustedContextFlagged = false);
    bool RequiresConfirmation(string toolName, IReadOnlyDictionary<string, string> arguments, out ConfirmationRequest? request);
    ToolResult ValidateToolCall(ToolCall call);
    void AddAlwaysPauseRule(SafetyRule rule);
    bool RemoveAlwaysPauseRule(string ruleId);
}

public interface IConfirmationPrompt
{
    Task<bool> ConfirmAsync(ConfirmationRequest request, CancellationToken cancellationToken);
    Task<ConfirmationResponse> ConfirmWithResponseAsync(ConfirmationRequest request, CancellationToken cancellationToken) =>
        ConfirmAsync(request, cancellationToken).ContinueWith(
            t => ConfirmationResponse.FromBool(t.GetAwaiter().GetResult()),
            cancellationToken,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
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
    string Reason { get; }
    long Generation { get; }
    CancellationToken Token { get; }
    event EventHandler? StopRequested;
    void RequestStop(string reason);
    void Reset();
}

public interface ITaskHistoryStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveTaskAsync(AgentTaskRecord task, CancellationToken cancellationToken);
    Task<AgentTaskRecord?> GetTaskAsync(string id, CancellationToken cancellationToken);
    Task<IReadOnlyList<AgentTaskRecord>> GetRecentAsync(int count, CancellationToken cancellationToken);
    Task DeleteTaskAsync(string id, CancellationToken cancellationToken);
    Task DeleteAllHistoryAsync(CancellationToken cancellationToken);
    Task SaveSettingsAsync(AgentSettings settings, CancellationToken cancellationToken);
    Task<AgentSettings> LoadSettingsAsync(CancellationToken cancellationToken);
    Task SaveWorkflowAsync(WorkflowDefinition workflow, CancellationToken cancellationToken);
    Task<IReadOnlyList<WorkflowDefinition>> ListWorkflowsAsync(CancellationToken cancellationToken);
    Task DeleteWorkflowAsync(string id, CancellationToken cancellationToken);
    Task<EfficiencyMetrics> GetEfficiencyMetricsAsync(CancellationToken cancellationToken);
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
    event EventHandler<ConfirmationEventArgs>? ConfirmationStateChanged;
    bool TryGet(string name, out ITool tool);
    Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken);
}

public interface IAgentOrchestrator
{
    AgentTaskRecord? CurrentTask { get; }
    TaskRunState CurrentState { get; }
    bool IsRecordingWorkflow { get; }
    event EventHandler<TaskEvent>? Activity;
    event EventHandler<TaskRunState>? StateChanged;
    Task<AgentTaskRecord> RunAsync(string prompt, CancellationToken cancellationToken);
    Task<AgentTaskRecord> ReplayWorkflowAsync(WorkflowDefinition workflow, IReadOnlyDictionary<string, string>? parameters, CancellationToken cancellationToken);
    void Steer(string instruction);
    void Steer(string instruction, bool resumeIfPaused);
    void Pause();
    void Resume();
    void StartWorkflowRecording(string name, string description = "");
    WorkflowDefinition? StopWorkflowRecording();
}

public interface IOverlayGuide
{
    event EventHandler<string>? AnnotationDismissed;
    void ShowCaption(string text);
    void Annotate(OverlayAnnotation annotation);
    void ShowNote(string id, string text, int x, int y, string? colorHex = null, bool dismissible = true, int ttlSeconds = 0);
    void UpdateNote(string id, string text);
    void DismissAnnotation(string id);
    void ClearAnnotations();
    void SetAccentColor(string hexColor);
    void SetCaptureExcluded(bool excluded);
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
    Task PulseClickAsync(CancellationToken cancellationToken = default);
}

public interface ISessionObserver
{
    SessionObservation? Latest { get; }
    event EventHandler<SessionObservation>? ObservationUpdated;
    void Start();
    void Stop();
    string DescribeLatest();
    IReadOnlyList<TemporalEvent> GetRecentEvents(int maxCount = 50);
    Task<SessionObservation?> WaitForChangeAsync(TimeSpan timeout, CancellationToken cancellationToken);
    Task<SessionObservation?> WaitForSettledAsync(TimeSpan stableFor, TimeSpan timeout, CancellationToken cancellationToken);
}

public interface IPrivacyGuard
{
    void PurgeCaptures();
    PurgeReport PurgeCapturesWithReport();
    bool IsWindowSensitive(WindowInfo window);
    RedactionResult RedactSecrets(string text);
}

public interface ITakeoverMonitor
{
    bool IsRunning { get; }
    event EventHandler<TakeoverEventArgs>? UserTookOver;
    event EventHandler? EscapeTwice;
    void Start();
    void Stop();
    void NotifyAutomatedInput();
    IDisposable SuppressAutomatedInputScope();
}

public interface IApplicationAdapter
{
    string ApplicationId { get; }
    string Description { get; }
    IReadOnlyList<string> Aliases { get; }
    IReadOnlyList<string> SupportedIntents { get; }
    bool CanHandle(WindowInfo window);
    Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken);
}
