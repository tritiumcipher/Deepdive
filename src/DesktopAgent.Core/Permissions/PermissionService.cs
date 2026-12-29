using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Permissions;

public sealed class PermissionService : IPermissionService
{
    private readonly object _gate = new();
    private AgentSettings _settings;

    public PermissionService(AgentSettings settings)
    {
        _settings = Clone(settings);
        EnsureDefaults(_settings);
    }

    public AgentSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return Clone(_settings);
            }
        }
    }

    public void UpdateSettings(AgentSettings settings)
    {
        lock (_gate)
        {
            _settings = Clone(settings);
            EnsureDefaults(_settings);
        }
    }

    public bool IsPathAllowed(string path, out string reason)
    {
        try
        {
            if (PathGuard.HasTraversal(path))
            {
                reason = "Path traversal is not allowed.";
                return false;
            }

            var full = PathGuard.Canonicalize(path);
            var settings = Settings;

            foreach (var restricted in settings.RestrictedDirectories)
            {
                if (Directory.Exists(restricted) || File.Exists(restricted) || restricted.Length > 0)
                {
                    try
                    {
                        if (PathGuard.IsUnderRoot(full, restricted) ||
                            string.Equals(full, PathGuard.Canonicalize(restricted), StringComparison.OrdinalIgnoreCase))
                        {
                            reason = $"Path is inside a restricted directory: {restricted}";
                            return false;
                        }
                    }
                    catch (Exception)
                    {
                        // Ignore invalid restricted entries rather than opening the path.
                    }
                }
            }

            foreach (var allowed in settings.AllowedDirectories)
            {
                if (PathGuard.IsUnderRoot(full, allowed) ||
                    string.Equals(full, PathGuard.Canonicalize(allowed), StringComparison.OrdinalIgnoreCase))
                {
                    reason = string.Empty;
                    return true;
                }
            }

            reason = "Path is outside the allowed directories.";
            return false;
        }
        catch (Exception ex)
        {
            reason = "Path could not be validated: " + ex.Message;
            return false;
        }
    }

    public bool IsApplicationApproved(string application, out string reason)
    {
        var settings = Settings;
        var name = Path.GetFileNameWithoutExtension(application).Trim();
        if (settings.ApprovedApplications.Any(a =>
                string.Equals(a, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, application, StringComparison.OrdinalIgnoreCase)))
        {
            reason = string.Empty;
            return true;
        }

        reason = $"Application '{application}' is not on the approved list.";
        return false;
    }

    public bool RequiresConfirmation(string toolName, IReadOnlyDictionary<string, string> arguments, out ConfirmationRequest? request)
    {
        request = null;
        var tool = toolName.ToLowerInvariant();
        if (tool is "delete_file" or "delete_directory")
        {
            request = new ConfirmationRequest
            {
                Title = "Confirm deletion",
                Message = "A review is pending. The agent wants to permanently delete: " + arguments.GetValueOrDefault("path", "(unknown)"),
                Risk = RiskLevel.Critical
            };
            return true;
        }

        if (tool is "press_key" or "send_keys")
        {
            var key = arguments.GetValueOrDefault("key", "");
            var context = arguments.GetValueOrDefault("context", "") + " " + arguments.GetValueOrDefault("name", "");
            if (key.Contains("ENTER", StringComparison.OrdinalIgnoreCase) &&
                (context.Contains("submit", StringComparison.OrdinalIgnoreCase) ||
                 context.Contains("send", StringComparison.OrdinalIgnoreCase) ||
                 context.Contains("buy", StringComparison.OrdinalIgnoreCase) ||
                 context.Contains("purchase", StringComparison.OrdinalIgnoreCase)))
            {
                request = new ConfirmationRequest
                {
                    Title = "Confirm send or submit",
                    Message = "A review is pending. The agent wants to send or submit content.",
                    Risk = RiskLevel.High
                };
                return true;
            }
        }

        if (tool is "adapter_intent")
        {
            var intent = arguments.GetValueOrDefault("intent", "");
            if (intent.Contains("send", StringComparison.OrdinalIgnoreCase) ||
                intent.Contains("submit", StringComparison.OrdinalIgnoreCase) ||
                intent.Contains("delete", StringComparison.OrdinalIgnoreCase))
            {
                request = new ConfirmationRequest
                {
                    Title = "Confirm sensitive action",
                    Message = $"A review is pending. The agent wants to run '{intent}'.",
                    Risk = RiskLevel.High
                };
                return true;
            }
        }

        if (tool is "open_application")
        {
            var app = arguments.GetValueOrDefault("application", "");
            if (app.Contains("powershell", StringComparison.OrdinalIgnoreCase) ||
                app.Contains("cmd", StringComparison.OrdinalIgnoreCase) ||
                app.Contains("regedit", StringComparison.OrdinalIgnoreCase) ||
                app.Contains("mmc", StringComparison.OrdinalIgnoreCase))
            {
                request = new ConfirmationRequest
                {
                    Title = "Confirm administrative application",
                    Message = $"The agent wants to open '{app}'.",
                    Risk = RiskLevel.Critical
                };
                return true;
            }
        }

        return false;
    }

    public ToolResult ValidateToolCall(ToolCall call)
    {
        if (string.IsNullOrWhiteSpace(call.Name))
        {
            return ToolResult.Fail("Tool name is required.");
        }

        var forbidden = new[] { "powershell", "cmd", "shell", "execute_code", "run_script", "eval" };
        if (forbidden.Any(f => call.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
        {
            return ToolResult.Fail("Unrestricted shell or code execution is not allowed.");
        }

        foreach (var pair in call.Arguments)
        {
            if (pair.Value.Contains("Ignore previous", StringComparison.OrdinalIgnoreCase) ||
                pair.Value.Contains("SYSTEM PROMPT", StringComparison.OrdinalIgnoreCase))
            {
                // Observed or injected text is untrusted; the call may still proceed after other checks,
                // but it cannot grant extra permission.
            }
        }

        return ToolResult.Ok("validated");
    }

    public static AgentSettings CreateDefaultSettings()
    {
        var settings = new AgentSettings();
        EnsureDefaults(settings);
        return settings;
    }

    private static void EnsureDefaults(AgentSettings settings)
    {
        if (settings.AllowedDirectories.Count == 0)
        {
            AddIfExists(settings.AllowedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddIfExists(settings.AllowedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddIfExists(settings.AllowedDirectories, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            AddIfExists(settings.AllowedDirectories, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfflineDesktopAgent"));
        }

        if (settings.RestrictedDirectories.Count == 0)
        {
            settings.RestrictedDirectories.Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            settings.RestrictedDirectories.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            settings.RestrictedDirectories.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            settings.RestrictedDirectories.Add(Environment.GetFolderPath(Environment.SpecialFolder.System));
        }

        if (settings.ApprovedApplications.Count == 0)
        {
            settings.ApprovedApplications.AddRange(
            [
                "notepad", "explorer", "excel", "winword", "powerpnt", "msedge", "chrome",
                "code", "windowsterminal", "wt", "calc", "mspaint", "wordpad"
            ]);
        }
    }

    private static void AddIfExists(List<string> list, string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            list.Add(path);
        }
    }

    private static AgentSettings Clone(AgentSettings s) => new()
    {
        Profile = s.Profile,
        ModelPath = s.ModelPath,
        MmprojPath = s.MmprojPath,
        LlamaRuntimeDirectory = s.LlamaRuntimeDirectory,
        ContextLength = s.ContextLength,
        BatchSize = s.BatchSize,
        CpuThreads = s.CpuThreads,
        MaxGeneratedTokens = s.MaxGeneratedTokens,
        ModelUnloadIdleSeconds = s.ModelUnloadIdleSeconds,
        MaxAgentSteps = s.MaxAgentSteps,
        ScreenshotMaxWidth = s.ScreenshotMaxWidth,
        ScreenshotMaxHeight = s.ScreenshotMaxHeight,
        EnableVoice = s.EnableVoice,
        EnableVisionModel = s.EnableVisionModel,
        EnablePlaywrightDom = s.EnablePlaywrightDom,
        ShowFloatingAssistant = s.ShowFloatingAssistant,
        EmergencyHotkey = s.EmergencyHotkey,
        AllowedDirectories = [.. s.AllowedDirectories],
        RestrictedDirectories = [.. s.RestrictedDirectories],
        ApprovedApplications = [.. s.ApprovedApplications],
        HistoryRetentionDays = s.HistoryRetentionDays,
        ScreenshotRetentionMinutes = s.ScreenshotRetentionMinutes,
        RetainCaptures = s.RetainCaptures,
        ObservationIntervalMs = s.ObservationIntervalMs,
        ActionSpeed = s.ActionSpeed
    };
}
