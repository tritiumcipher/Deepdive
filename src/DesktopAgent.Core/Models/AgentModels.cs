using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace DesktopAgent.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResourceProfileKind
{
    LowMemory,
    Balanced,
    Custom
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaskRunState
{
    Idle,
    Planning,
    WaitingForConfirmation,
    Executing,
    Verifying,
    Recovering,
    Completed,
    Failed,
    Cancelled,
    Paused
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RiskLevel
{
    Low,
    Medium,
    High,
    Critical
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ActionSpeed
{
    Deliberate,
    Balanced,
    Fast
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelSpeed
{
    Fastest,
    Balanced,
    Thorough
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SafetyRuleAction
{
    AlwaysPause,
    Deny,
    AllowOnce
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConfirmationDecision
{
    Deny,
    AllowOnce,
    AlwaysPauseRule,
    Cancel
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TakeoverReason
{
    None,
    MouseMove,
    KeyboardInput,
    DoubleEscape,
    EmergencyHotkey,
    StopButton,
    VoiceStop,
    PauseButton
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObservationActivityState
{
    Idle,
    Settled,
    Spinner,
    ProgressBar,
    DialogOpened,
    ToastAppeared,
    Animating,
    CaptureFailed
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UiElementSource
{
    Uia,
    Ocr,
    Fused
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpeechEventKind
{
    ListeningStarted,
    PartialTranscript,
    FinalTranscript,
    ListeningStopped,
    SpeechStarted,
    SpeechEnded,
    SpeechInterrupted,
    BargeIn,
    MutedChanged,
    Error
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MouseButtonKind
{
    Left,
    Right,
    Middle
}

public sealed class SafetyRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ToolName { get; set; } = "*";
    public string Pattern { get; set; } = string.Empty;
    public SafetyRuleAction Action { get; set; } = SafetyRuleAction.AlwaysPause;
    public string Note { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public SafetyRule Clone() => new()
    {
        Id = Id,
        ToolName = ToolName,
        Pattern = Pattern,
        Action = Action,
        Note = Note,
        Enabled = Enabled,
        CreatedUtc = CreatedUtc
    };
}

public sealed class RiskAssessment
{
    public RiskLevel Level { get; init; } = RiskLevel.Low;
    public bool RequiresConfirmation { get; init; }
    public bool IsDenied { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string? MatchedRuleKey { get; init; }
}

public sealed class AgentSettings
{
    public ResourceProfileKind Profile { get; set; } = ResourceProfileKind.LowMemory;
    public string ModelPath { get; set; } = string.Empty;
    public string MmprojPath { get; set; } = string.Empty;
    public string LlamaRuntimeDirectory { get; set; } = string.Empty;
    public int ContextLength { get; set; } = 2048;
    public int BatchSize { get; set; } = 128;
    public int CpuThreads { get; set; } = 4;
    public int MaxGeneratedTokens { get; set; } = 512;
    public int ModelUnloadIdleSeconds { get; set; } = 120;
    public int MaxAgentSteps { get; set; } = 24;
    public int ScreenshotMaxWidth { get; set; } = 960;
    public int ScreenshotMaxHeight { get; set; } = 540;
    public bool EnableVoice { get; set; }
    public bool EnableTts { get; set; }
    public bool VoiceMuted { get; set; }
    public bool VoiceVadEnabled { get; set; } = true;
    public bool VoiceBargeInEnabled { get; set; } = true;
    public bool EnableVisionModel { get; set; }
    public bool EnablePlaywrightDom { get; set; }
    public bool ShowFloatingAssistant { get; set; }
    public bool KeepFocusInBar { get; set; } = true;
    public string EmergencyHotkey { get; set; } = "Ctrl+Shift+F12";
    public string ToggleBarHotkey { get; set; } = "Ctrl+Space";
    public string CustomInstructions { get; set; } = string.Empty;
    public string OverlayColorHex { get; set; } = "#38BDF8";
    public int ReviewCountdownSeconds { get; set; } = 15;
    public List<SafetyRule> AlwaysPauseRules { get; set; } = [];
    public List<string> AllowedDirectories { get; set; } = [];
    public List<string> RestrictedDirectories { get; set; } = [];
    public List<string> ApprovedApplications { get; set; } = [];
    public List<string> SensitiveWindowPatterns { get; set; } = [];
    public bool EnableSecretRedaction { get; set; } = true;
    public bool EnablePromptInjectionDefense { get; set; } = true;
    public bool EnableAutoCheckpoints { get; set; } = true;
    public int HistoryRetentionDays { get; set; } = 30;
    public int ScreenshotRetentionMinutes { get; set; }
    public bool RetainCaptures { get; set; }
    public int ObservationIntervalMs { get; set; } = 1200;
    public ActionSpeed ActionSpeed { get; set; } = ActionSpeed.Balanced;
    public ModelSpeed ModelSpeed { get; set; } = ModelSpeed.Balanced;
    public bool EnableThinking { get; set; }

    public AgentSettings Normalize()
    {
        ModelPath ??= string.Empty;
        MmprojPath ??= string.Empty;
        LlamaRuntimeDirectory ??= string.Empty;
        CustomInstructions ??= string.Empty;
        EmergencyHotkey = string.IsNullOrWhiteSpace(EmergencyHotkey) ? "Ctrl+Shift+F12" : EmergencyHotkey.Trim();
        ToggleBarHotkey = string.IsNullOrWhiteSpace(ToggleBarHotkey) ? "Ctrl+Space" : ToggleBarHotkey.Trim();
        OverlayColorHex = IsValidHexColor(OverlayColorHex) ? OverlayColorHex.Trim() : "#38BDF8";

        ContextLength = Math.Clamp(ContextLength <= 0 ? 2048 : ContextLength, 512, 32768);
        BatchSize = Math.Clamp(BatchSize <= 0 ? 128 : BatchSize, 16, 2048);
        CpuThreads = Math.Clamp(CpuThreads <= 0 ? 4 : CpuThreads, 1, 128);
        MaxGeneratedTokens = Math.Clamp(MaxGeneratedTokens <= 0 ? 512 : MaxGeneratedTokens, 64, 4096);
        ModelUnloadIdleSeconds = Math.Clamp(ModelUnloadIdleSeconds, 0, 3600);
        MaxAgentSteps = Math.Clamp(MaxAgentSteps <= 0 ? 24 : MaxAgentSteps, 1, 100);
        ScreenshotMaxWidth = Math.Clamp(ScreenshotMaxWidth <= 0 ? 960 : ScreenshotMaxWidth, 160, 3840);
        ScreenshotMaxHeight = Math.Clamp(ScreenshotMaxHeight <= 0 ? 540 : ScreenshotMaxHeight, 120, 2160);
        ReviewCountdownSeconds = Math.Clamp(ReviewCountdownSeconds, 0, 300);
        HistoryRetentionDays = Math.Clamp(HistoryRetentionDays, 0, 3650);
        ScreenshotRetentionMinutes = Math.Clamp(ScreenshotRetentionMinutes, 0, 1440);
        ObservationIntervalMs = Math.Clamp(ObservationIntervalMs <= 0 ? 1200 : ObservationIntervalMs, 100, 10000);

        AllowedDirectories = (AllowedDirectories ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        RestrictedDirectories = (RestrictedDirectories ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ApprovedApplications = (ApprovedApplications ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SensitiveWindowPatterns = (SensitiveWindowPatterns ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        AlwaysPauseRules = (AlwaysPauseRules ?? []).Where(r => r is not null).Select(r =>
        {
            r.Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N") : r.Id.Trim();
            r.ToolName = string.IsNullOrWhiteSpace(r.ToolName) ? "*" : r.ToolName.Trim();
            r.Pattern ??= string.Empty;
            r.Note ??= string.Empty;
            return r;
        }).ToList();

        return this;
    }

    public AgentSettings Clone()
    {
        var copy = new AgentSettings
        {
            Profile = Profile,
            ModelPath = ModelPath,
            MmprojPath = MmprojPath,
            LlamaRuntimeDirectory = LlamaRuntimeDirectory,
            ContextLength = ContextLength,
            BatchSize = BatchSize,
            CpuThreads = CpuThreads,
            MaxGeneratedTokens = MaxGeneratedTokens,
            ModelUnloadIdleSeconds = ModelUnloadIdleSeconds,
            MaxAgentSteps = MaxAgentSteps,
            ScreenshotMaxWidth = ScreenshotMaxWidth,
            ScreenshotMaxHeight = ScreenshotMaxHeight,
            EnableVoice = EnableVoice,
            EnableTts = EnableTts,
            VoiceMuted = VoiceMuted,
            VoiceVadEnabled = VoiceVadEnabled,
            VoiceBargeInEnabled = VoiceBargeInEnabled,
            EnableVisionModel = EnableVisionModel,
            EnablePlaywrightDom = EnablePlaywrightDom,
            ShowFloatingAssistant = ShowFloatingAssistant,
            KeepFocusInBar = KeepFocusInBar,
            EmergencyHotkey = EmergencyHotkey,
            ToggleBarHotkey = ToggleBarHotkey,
            CustomInstructions = CustomInstructions,
            OverlayColorHex = OverlayColorHex,
            ReviewCountdownSeconds = ReviewCountdownSeconds,
            AlwaysPauseRules = (AlwaysPauseRules ?? []).Where(r => r is not null).Select(r => r.Clone()).ToList(),
            AllowedDirectories = [.. (AllowedDirectories ?? [])],
            RestrictedDirectories = [.. (RestrictedDirectories ?? [])],
            ApprovedApplications = [.. (ApprovedApplications ?? [])],
            SensitiveWindowPatterns = [.. (SensitiveWindowPatterns ?? [])],
            EnableSecretRedaction = EnableSecretRedaction,
            EnablePromptInjectionDefense = EnablePromptInjectionDefense,
            EnableAutoCheckpoints = EnableAutoCheckpoints,
            HistoryRetentionDays = HistoryRetentionDays,
            ScreenshotRetentionMinutes = ScreenshotRetentionMinutes,
            RetainCaptures = RetainCaptures,
            ObservationIntervalMs = ObservationIntervalMs,
            ActionSpeed = ActionSpeed,
            ModelSpeed = ModelSpeed,
            EnableThinking = EnableThinking
        };
        return copy.Normalize();
    }

    private static bool IsValidHexColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var s = value.Trim();
        if (s[0] != '#' || (s.Length != 7 && s.Length != 9))
        {
            return false;
        }

        for (var i = 1; i < s.Length; i++)
        {
            if (!Uri.IsHexDigit(s[i]))
            {
                return false;
            }
        }

        return true;
    }
}

public sealed class ResourceSnapshot
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public long SystemTotalBytes { get; init; }
    public long SystemAvailableBytes { get; init; }
    public double SystemMemoryLoadPercent { get; init; }
    public bool MemoryPressure { get; init; }
    public long AppWorkingSetBytes { get; init; }
    public long AppPrivateBytes { get; init; }
    public long AppPrivateWorkingSetBytes { get; init; }
    public long LlamaWorkingSetBytes { get; init; }
    public long LlamaPrivateBytes { get; init; }
    public long CombinedWorkingSetBytes { get; init; }
    public long CombinedPrivateBytes { get; init; }
    public double AppCpuPercent { get; init; }
    public double LlamaCpuPercent { get; init; }
    public int AppThreadCount { get; init; }
    public int LlamaThreadCount { get; init; }
    public bool ModelLoaded { get; init; }
}

public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => IsEmpty ? 0 : (long)Width * Height;
    public int CenterX => X + (Width / 2);
    public int CenterY => Y + (Height / 2);
}

public sealed class WindowInfo
{
    public long Handle { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public bool IsVisible { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class AccessibleControlInfo
{
    public string AutomationId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string ControlType { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public bool IsOffscreen { get; init; }
    public bool IsPassword { get; init; }
    public string Value { get; init; } = string.Empty;
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class ToolParameter
{
    public required string Name { get; init; }
    public required string Type { get; init; }
    public required string Description { get; init; }
    public bool Required { get; init; }
}

public sealed class ToolDefinition
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required IReadOnlyList<ToolParameter> Parameters { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Low;
    public bool RequiresConfirmation { get; init; }
    public bool IsUntrustedOutput { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(20);
}

public sealed class ToolCall
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Name { get; init; }
    public Dictionary<string, string> Arguments { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ToolResult
{
    public bool Success { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string DetailJson { get; init; } = "{}";
    public string? Error { get; init; }
    public bool Verified { get; init; }
    public bool IsUntrusted { get; init; }

    public static ToolResult Ok(string summary, string detailJson = "{}", bool verified = false, bool isUntrusted = false) =>
        new() { Success = true, Summary = summary, DetailJson = detailJson, Verified = verified, IsUntrusted = isUntrusted };

    public static ToolResult Fail(string error, string summary = "") =>
        new() { Success = false, Error = error, Summary = string.IsNullOrWhiteSpace(summary) ? error : summary };
}

public sealed class ImageAttachment : IDisposable
{
    public byte[] Data { get; private set; }
    public string MimeType { get; init; } = "image/png";
    public string? Label { get; init; }

    public ImageAttachment(byte[] data, string mimeType = "image/png", string? label = null)
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        MimeType = string.IsNullOrWhiteSpace(mimeType) ? "image/png" : mimeType;
        Label = label;
    }

    public void Clear()
    {
        if (Data.Length > 0)
        {
            CryptographicOperations.ZeroMemory(Data);
            Data = [];
        }
    }

    public void Dispose() => Clear();
}

public sealed class ChatMessage
{
    public required string Role { get; init; }
    public string Content { get; init; } = string.Empty;
    public string? ReasoningContent { get; init; }
    public IReadOnlyList<ToolCall>? ToolCalls { get; init; }
    public IReadOnlyList<ImageAttachment>? Images { get; init; }
    public string? ToolCallId { get; init; }
    public string? Name { get; init; }
}

public sealed class LlmRequest
{
    public required IReadOnlyList<ChatMessage> Messages { get; init; }
    public IReadOnlyList<ToolDefinition> Tools { get; init; } = [];
    public int MaxTokens { get; init; } = 512;
    public double Temperature { get; init; } = 0.2;
    public double TopP { get; init; } = 0.9;
    public int TopK { get; init; } = 40;
    public bool EnableThinking { get; init; }
    public bool Stream { get; init; }
    public string? Grammar { get; init; }
    public string? JsonSchema { get; init; }
    public int? ThinkingBudgetTokens { get; init; }
    public string? ToolChoice { get; init; }
}

public sealed class LlmResponse
{
    public string Content { get; init; } = string.Empty;
    public string ReasoningContent { get; init; } = string.Empty;
    public IReadOnlyList<ToolCall> ToolCalls { get; init; } = [];
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public int CachedTokens { get; init; }
    public TimeSpan Latency { get; init; }
    public TimeSpan TimeToFirstToken { get; init; }
    public double TokensPerSecond { get; init; }
    public string FinishReason { get; init; } = string.Empty;
    public bool Truncated { get; init; }
}

public sealed class TaskEvent
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public required string Message { get; init; }
    public string Kind { get; init; } = "info";
}

public sealed class AgentTaskRecord
{
    private readonly object _eventsGate = new();

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Prompt { get; init; }
    public TaskRunState State { get; set; } = TaskRunState.Idle;
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedUtc { get; set; }
    public string Report { get; set; } = string.Empty;
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int CachedTokens { get; set; }
    public int ToolCallCount { get; set; }
    public int VerifiedActionCount { get; set; }
    public long TotalLatencyMs { get; set; }
    public int WorkflowReplayCount { get; set; }
    public int RedactionsApplied { get; set; }
    public int InjectionWarnings { get; set; }
    public bool IsZeroRetention { get; set; }
    public List<TaskEvent> Events { get; } = [];

    public void AddEvent(TaskEvent evt)
    {
        lock (_eventsGate)
        {
            Events.Add(evt);
        }
    }

    public IReadOnlyList<TaskEvent> SnapshotEvents()
    {
        lock (_eventsGate)
        {
            return [.. Events];
        }
    }
}

public sealed class ConfirmationRequest
{
    private RiskLevel _risk = RiskLevel.High;

    public required string Title { get; init; }
    public required string Message { get; init; }

    public RiskLevel Risk
    {
        get => _risk;
        init => _risk = value;
    }

    [JsonIgnore]
    public RiskLevel RiskLevel
    {
        get => _risk;
        init => _risk = value;
    }

    public string? RuleKey { get; init; }
    public int CountdownSeconds { get; init; } = 15;
    public string? DetailJson { get; init; }
    public string? ToolName { get; init; }
}

public sealed class ConfirmationResponse
{
    public ConfirmationDecision Decision { get; init; } = ConfirmationDecision.Deny;
    public string? RuleKey { get; init; }
    public string? Note { get; init; }

    [JsonIgnore]
    public bool Approved => Decision == ConfirmationDecision.AllowOnce;

    public static ConfirmationResponse FromBool(bool approved) =>
        new() { Decision = approved ? ConfirmationDecision.AllowOnce : ConfirmationDecision.Deny };
}

public sealed class ConfirmationEventArgs : EventArgs
{
    public required ToolCall Call { get; init; }
    public required ConfirmationRequest Request { get; init; }
    public bool Waiting { get; init; }
}

public sealed class TakeoverEventArgs : EventArgs
{
    public TakeoverReason Reason { get; init; } = TakeoverReason.None;
    public string Detail { get; init; } = string.Empty;
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class SpeechEvent
{
    public SpeechEventKind Kind { get; init; }
    public string Text { get; init; } = string.Empty;
    public bool IsFinal { get; init; }
    public bool IsMuted { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class HardwareProfile
{
    public int LogicalProcessors { get; init; }
    public long TotalRamBytes { get; init; }
    public bool HasDedicatedGpuIgnored { get; init; } = true;
    public ResourceProfileKind RecommendedProfile { get; init; }
}

public sealed class ModelStatus
{
    public bool RuntimePresent { get; init; }
    public bool ModelPresent { get; init; }
    public bool Loaded { get; init; }
    public bool VisionLoaded { get; init; }
    public string ModelPath { get; init; } = string.Empty;
    public long ModelFileBytes { get; init; }
    public int ContextLength { get; init; }
    public int ActiveContextLength { get; init; }
    public int GpuLayers { get; init; }
    public string Endpoint { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string LastErrorTail { get; init; } = string.Empty;
    public ModelSpeed ActiveSpeedPreset { get; init; } = ModelSpeed.Balanced;
}

public sealed class WorkflowDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<string> Parameters { get; set; } = [];
    public int RunCount { get; set; }
    public DateTimeOffset? LastRunUtc { get; set; }
    public List<ToolCall> Steps { get; set; } = [];
}

public sealed class EfficiencyMetrics
{
    public int TotalTasks { get; init; }
    public int CompletedTasks { get; init; }
    public long TotalPromptTokens { get; init; }
    public long TotalCompletionTokens { get; init; }
    public long TotalCachedTokens { get; init; }
    public long TotalToolCalls { get; init; }
    public long TotalVerifiedActions { get; init; }
    public long TotalLatencyMs { get; init; }
    public long TotalWorkflowReplays { get; init; }
    public long TotalRedactionsApplied { get; init; }
    public long TotalInjectionWarnings { get; init; }
    public double EstimatedCloudCostSavedUsd { get; init; }
    public double EstimatedTimeSavedSeconds { get; init; }
}

public sealed class FileCheckpoint
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Operation { get; init; }
    public required string OriginalPath { get; init; }
    public string? TargetPath { get; init; }
    public string? BackupPath { get; init; }
    public bool ExistedBefore { get; init; }
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public bool Restored { get; set; }
    public string Note { get; init; } = string.Empty;
}

public sealed class OverlayAnnotation
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Kind { get; init; } = "circle";
    public string Label { get; init; } = string.Empty;
    public string ColorHex { get; init; } = "#38BDF8";
    public bool Dismissible { get; init; } = true;
    public int TtlSeconds { get; init; }
    public string? TargetControlName { get; init; }
    public string? PointsJson { get; init; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresUtc { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class TemporalEvent
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public ObservationActivityState State { get; init; }
    public double ChangeRatio { get; init; }
    public string Summary { get; init; } = string.Empty;
    public ScreenRect? Region { get; init; }
}

public sealed class OcrWord
{
    public string Text { get; init; } = string.Empty;
    public ScreenRect Bounds { get; init; }
}

public sealed class OcrLine
{
    public string Text { get; init; } = string.Empty;
    public ScreenRect Bounds { get; init; }
    public IReadOnlyList<OcrWord> Words { get; init; } = [];
}

public sealed class OcrResult
{
    public string FullText { get; init; } = string.Empty;
    public IReadOnlyList<OcrLine> Lines { get; init; } = [];
    public string Language { get; init; } = string.Empty;
    public int RedactionsApplied { get; init; }
    public bool Truncated { get; init; }
}

public sealed class FusedUiElement
{
    public string Text { get; init; } = string.Empty;
    public string ControlType { get; init; } = string.Empty;
    public string AutomationId { get; init; } = string.Empty;
    public UiElementSource Source { get; init; } = UiElementSource.Uia;
    public bool IsPassword { get; init; }
    public bool IsEnabled { get; init; } = true;
    public ScreenRect Bounds { get; init; }
}

public sealed class PurgeReport
{
    public int DeletedFiles { get; init; }
    public int FailedFiles { get; init; }
    public long BytesFreed { get; init; }
    public int RemainingFiles { get; init; }
    public bool Verified => FailedFiles == 0 && RemainingFiles == 0;
    public string Summary { get; init; } = string.Empty;
}

public sealed class RedactionResult
{
    public string Text { get; init; } = string.Empty;
    public int RedactionCount { get; init; }
    public IReadOnlyList<string> Categories { get; init; } = [];
    public bool Modified => RedactionCount > 0;
}

public sealed class SessionObservation
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public string ActiveWindow { get; init; } = string.Empty;
    public string ActiveProcess { get; init; } = string.Empty;
    public IReadOnlyList<string> VisibleControls { get; init; } = [];
    public string FrameFingerprint { get; init; } = string.Empty;
    public bool ScreenChanged { get; init; }
    public double ChangeRatio { get; init; }
    public IReadOnlyList<ScreenRect> ChangedRegions { get; init; } = [];
    public ObservationActivityState ActivityState { get; init; } = ObservationActivityState.Idle;
    public bool SpinnerDetected { get; init; }
    public double? ProgressPercent { get; init; }
    public IReadOnlyList<string> ActiveDialogs { get; init; } = [];
    public string DeltaSummary { get; init; } = string.Empty;
    public bool IsSettled { get; init; } = true;
    public long IdleDurationMs { get; init; }
    public int ConsecutiveUnchangedFrames { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<FusedUiElement> FusedElements { get; init; } = [];
}
