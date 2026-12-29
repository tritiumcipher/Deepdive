namespace DesktopAgent.Core.Models;

public enum ResourceProfileKind
{
    LowMemory,
    Balanced,
    Custom
}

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

public enum RiskLevel
{
    Low,
    Medium,
    High,
    Critical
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
    public bool EnableVisionModel { get; set; }
    public bool EnablePlaywrightDom { get; set; }
    public bool ShowFloatingAssistant { get; set; }
    public string EmergencyHotkey { get; set; } = "Ctrl+Shift+F12";
    public List<string> AllowedDirectories { get; set; } = [];
    public List<string> RestrictedDirectories { get; set; } = [];
    public List<string> ApprovedApplications { get; set; } = [];
    public int HistoryRetentionDays { get; set; } = 30;
    public int ScreenshotRetentionMinutes { get; set; }
    public bool RetainCaptures { get; set; }
    public int ObservationIntervalMs { get; set; } = 1200;
    public string ActionSpeed { get; set; } = "Balanced";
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

    public static ToolResult Ok(string summary, string detailJson = "{}", bool verified = false) =>
        new() { Success = true, Summary = summary, DetailJson = detailJson, Verified = verified };

    public static ToolResult Fail(string error, string summary = "") =>
        new() { Success = false, Error = error, Summary = string.IsNullOrWhiteSpace(summary) ? error : summary };
}

public sealed class ChatMessage
{
    public required string Role { get; init; }
    public string Content { get; init; } = string.Empty;
    public string? ReasoningContent { get; init; }
    public IReadOnlyList<ToolCall>? ToolCalls { get; init; }
    public string? ToolCallId { get; init; }
    public string? Name { get; init; }
}

public sealed class LlmRequest
{
    public required IReadOnlyList<ChatMessage> Messages { get; init; }
    public IReadOnlyList<ToolDefinition> Tools { get; init; } = [];
    public int MaxTokens { get; init; } = 512;
    public double Temperature { get; init; } = 1.0;
    public double TopP { get; init; } = 0.95;
    public int TopK { get; init; } = 64;
    public bool EnableThinking { get; init; } = true;
}

public sealed class LlmResponse
{
    public string Content { get; init; } = string.Empty;
    public string ReasoningContent { get; init; } = string.Empty;
    public IReadOnlyList<ToolCall> ToolCalls { get; init; } = [];
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public TimeSpan Latency { get; init; }
    public TimeSpan TimeToFirstToken { get; init; }
}

public sealed class TaskEvent
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public required string Message { get; init; }
    public string Kind { get; init; } = "info";
}

public sealed class AgentTaskRecord
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Prompt { get; init; }
    public TaskRunState State { get; set; } = TaskRunState.Idle;
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedUtc { get; set; }
    public string Report { get; set; } = string.Empty;
    public List<TaskEvent> Events { get; } = [];
}

public sealed class ConfirmationRequest
{
    public required string Title { get; init; }
    public required string Message { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.High;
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
    public string ModelPath { get; init; } = string.Empty;
    public long ModelFileBytes { get; init; }
    public int ContextLength { get; init; }
    public int GpuLayers { get; init; }
    public string Endpoint { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
}

public sealed class WorkflowDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public List<ToolCall> Steps { get; set; } = [];
}

public sealed class OverlayAnnotation
{
    public string Kind { get; init; } = "circle";
    public string Label { get; init; } = string.Empty;
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class SessionObservation
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public string ActiveWindow { get; init; } = string.Empty;
    public string ActiveProcess { get; init; } = string.Empty;
    public IReadOnlyList<string> VisibleControls { get; init; } = [];
    public string FrameFingerprint { get; init; } = string.Empty;
    public bool ScreenChanged { get; init; }
}
