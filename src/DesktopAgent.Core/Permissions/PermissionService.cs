using System.Text.Json;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Permissions;

public sealed class PermissionService : IPermissionService
{
    private static readonly string[] ForbiddenToolTokens =
    [
        "powershell", "pwsh", "cmd", "bash", "wsl", "shell", "execute_code", "run_script", "eval", "terminal", "mshta", "wscript", "cscript"
    ];

    private static readonly string[] DangerousApps =
    [
        "powershell", "pwsh", "cmd", "bash", "wsl", "regedit", "mmc", "mshta", "cscript", "wscript",
        "rundll32", "certutil", "bitsadmin", "schtasks", "wt", "windowsterminal"
    ];

    private static readonly string[] DangerousExtensions =
    [
        ".exe", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".reg", ".hta", ".scr", ".com", ".dll"
    ];

    private static readonly string[] SensitiveActionKeywords =
    [
        "send", "submit", "delete", "remove", "buy", "purchase", "pay", "checkout", "transfer",
        "install", "uninstall", "format", "grant", "allow", "confirm", "publish", "deploy", "reset"
    ];

    private static readonly string[] AllowedUrlSchemes = ["http", "https"];

    private readonly object _gate = new();
    private AgentSettings _settings;

    public PermissionService(AgentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings.Clone();
        EnsureDefaults(_settings);
    }

    public AgentSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return _settings.Clone();
            }
        }
    }

    public void UpdateSettings(AgentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            _settings = settings.Clone();
            EnsureDefaults(_settings);
        }
    }

    public void AddAlwaysPauseRule(SafetyRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        lock (_gate)
        {
            var copy = rule.Clone();
            copy.Id = string.IsNullOrWhiteSpace(copy.Id) ? Guid.NewGuid().ToString("N") : copy.Id.Trim();
            copy.ToolName = string.IsNullOrWhiteSpace(copy.ToolName) ? "*" : copy.ToolName.Trim();
            copy.Pattern = copy.Pattern?.Trim() ?? string.Empty;
            var existing = _settings.AlwaysPauseRules.FindIndex(r =>
                string.Equals(r.ToolName, copy.ToolName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.Pattern, copy.Pattern, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0)
            {
                _settings.AlwaysPauseRules[existing] = copy;
            }
            else
            {
                _settings.AlwaysPauseRules.Add(copy);
            }
        }
    }

    public bool RemoveAlwaysPauseRule(string ruleId)
    {
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return false;
        }

        lock (_gate)
        {
            return _settings.AlwaysPauseRules.RemoveAll(r =>
                string.Equals(r.Id, ruleId.Trim(), StringComparison.OrdinalIgnoreCase)) > 0;
        }
    }

    public bool IsPathAllowed(string path, out string reason)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            reason = "Path is required.";
            return false;
        }

        try
        {
            var trimmed = path.Trim().Trim('"');
            if (PathGuard.IsDeviceOrExtendedPath(trimmed) || PathGuard.HasAlternateDataStream(trimmed))
            {
                reason = "Device paths and alternate data streams are not allowed.";
                return false;
            }

            if (PathGuard.IsUncPath(trimmed))
            {
                reason = "UNC network paths are not allowed.";
                return false;
            }

            var expanded = Environment.ExpandEnvironmentVariables(trimmed);
            if (PathGuard.IsDeviceOrExtendedPath(expanded) || PathGuard.HasAlternateDataStream(expanded) || PathGuard.IsUncPath(expanded))
            {
                reason = "Expanded path resolved to a disallowed prefix or stream.";
                return false;
            }

            if (PathGuard.HasTraversal(expanded))
            {
                reason = "Path traversal is not allowed.";
                return false;
            }

            var full = Path.GetFullPath(expanded);
            var settings = Settings;

            if (!CheckDirectoryPolicy(full, settings, out reason))
            {
                return false;
            }

            if (PathGuard.HasReparsePointInChain(full, out var resolvedTarget))
            {
                if (string.IsNullOrWhiteSpace(resolvedTarget))
                {
                    reason = "Symbolic links and reparse points cannot be verified safely.";
                    return false;
                }

                if (!CheckDirectoryPolicy(resolvedTarget, settings, out var targetReason))
                {
                    reason = $"Symlink target rejected: {targetReason}";
                    return false;
                }
            }

            reason = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            reason = "Path could not be validated: " + ex.Message;
            return false;
        }
    }

    public bool IsApplicationApproved(string application, out string reason)
    {
        if (string.IsNullOrWhiteSpace(application))
        {
            reason = "Application name is required.";
            return false;
        }

        var trimmed = application.Trim().Trim('"');
        if (PathGuard.IsUncPath(trimmed) || PathGuard.IsDeviceOrExtendedPath(trimmed))
        {
            reason = "Network or device application paths are not allowed.";
            return false;
        }

        var settings = Settings;
        var hasSeparator = trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains(Path.AltDirectorySeparatorChar) || Path.IsPathRooted(trimmed);
        var baseName = Path.GetFileNameWithoutExtension(trimmed).Trim();

        if (DangerousApps.Any(d => d.Equals(baseName, StringComparison.OrdinalIgnoreCase)))
        {
            reason = $"Application '{baseName}' is restricted by shell/admin policy.";
            return false;
        }

        var approvedMatch = settings.ApprovedApplications.Any(a =>
            string.Equals(a, baseName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, trimmed, StringComparison.OrdinalIgnoreCase));

        if (!approvedMatch)
        {
            reason = $"Application '{application}' is not on the approved list.";
            return false;
        }

        if (!hasSeparator)
        {
            reason = string.Empty;
            return true;
        }

        // Full paths must live inside trusted OS/install directories (or an exact allowlist entry),
        // preventing Downloads\evil\notepad.exe spoofing by filename alone.
        try
        {
            var full = PathGuard.Canonicalize(trimmed);
            if (settings.ApprovedApplications.Any(a =>
                    (a.Contains(Path.DirectorySeparatorChar) || a.Contains(Path.AltDirectorySeparatorChar)) &&
                    PathGuard.EqualsPath(a, full)))
            {
                reason = string.Empty;
                return true;
            }

            foreach (var trustedRoot in GetTrustedInstallRoots())
            {
                if (PathGuard.IsUnderRoot(full, trustedRoot))
                {
                    if (PathGuard.HasReparsePointInChain(full, out var resolved) &&
                        (resolved is null || !GetTrustedInstallRoots().Any(r => PathGuard.IsUnderRoot(resolved, r))))
                    {
                        reason = $"Application path '{trimmed}' resolves through an untrusted symlink.";
                        return false;
                    }

                    reason = string.Empty;
                    return true;
                }
            }

            reason = $"Application path '{trimmed}' is outside trusted installation directories.";
            return false;
        }
        catch (Exception ex)
        {
            reason = "Application path could not be validated: " + ex.Message;
            return false;
        }
    }

    public bool IsUrlAllowed(string url, out string reason)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            reason = "URL is required.";
            return false;
        }

        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            reason = "URL must be a valid absolute http/https URL.";
            return false;
        }

        if (!AllowedUrlSchemes.Any(s => string.Equals(uri.Scheme, s, StringComparison.OrdinalIgnoreCase)))
        {
            reason = $"URL scheme '{uri.Scheme}' is not allowed. Only http and https are permitted.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            reason = "URLs with embedded credentials are not allowed.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public RiskAssessment ClassifyRisk(ToolCall call, bool untrustedContextFlagged = false)
    {
        ArgumentNullException.ThrowIfNull(call);
        var tool = call.Name.Trim().ToLowerInvariant();
        var args = call.Arguments ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var settings = Settings;

        // 1. Always evaluate custom persistent user safety rules first.
        var matchedRule = FindMatchingSafetyRule(settings.AlwaysPauseRules, tool, args);
        if (matchedRule is not null)
        {
            if (matchedRule.Action == SafetyRuleAction.Deny)
            {
                return new RiskAssessment
                {
                    Level = RiskLevel.Critical,
                    RequiresConfirmation = false,
                    IsDenied = true,
                    MatchedRuleKey = $"rule:{matchedRule.ToolName}:{matchedRule.Pattern}",
                    Reason = string.IsNullOrWhiteSpace(matchedRule.Note)
                        ? $"Blocked by persistent safety rule for '{matchedRule.ToolName}'."
                        : matchedRule.Note
                };
            }

            if (matchedRule.Action == SafetyRuleAction.AlwaysPause)
            {
                return new RiskAssessment
                {
                    Level = RiskLevel.High,
                    RequiresConfirmation = true,
                    MatchedRuleKey = $"rule:{matchedRule.ToolName}:{matchedRule.Pattern}",
                    Reason = string.IsNullOrWhiteSpace(matchedRule.Note)
                        ? $"Paused by your persistent rule for '{matchedRule.ToolName}' ({matchedRule.Pattern})."
                        : matchedRule.Note
                };
            }
        }

        // 2. Hard policy classification by tool and arguments.
        if (tool is "delete_file" or "delete_directory")
        {
            return new RiskAssessment
            {
                Level = RiskLevel.Critical,
                RequiresConfirmation = true,
                MatchedRuleKey = "delete_file",
                Reason = $"Permanently delete: {args.GetValueOrDefault("path", "(unknown)")}"
            };
        }

        if (tool is "trash_file")
        {
            return new RiskAssessment
            {
                Level = untrustedContextFlagged ? RiskLevel.High : RiskLevel.Medium,
                RequiresConfirmation = untrustedContextFlagged,
                MatchedRuleKey = "trash_file",
                Reason = $"Move file to recoverable trash: {args.GetValueOrDefault("path", "(unknown)")}"
            };
        }

        if (tool is "open_application")
        {
            var app = args.GetValueOrDefault("application", "");
            var appArgs = args.GetValueOrDefault("arguments", "");
            if (ContainsDangerousToken(app, DangerousApps) || ContainsDangerousShellArgs(appArgs))
            {
                return new RiskAssessment
                {
                    Level = RiskLevel.Critical,
                    RequiresConfirmation = true,
                    MatchedRuleKey = $"open_application:{Path.GetFileNameWithoutExtension(app)}",
                    Reason = $"Launch sensitive/administrative application '{app}' with arguments '{appArgs}'."
                };
            }

            return new RiskAssessment
            {
                Level = RiskLevel.Medium,
                RequiresConfirmation = untrustedContextFlagged,
                MatchedRuleKey = "open_application",
                Reason = $"Open application '{app}'."
            };
        }

        if (tool is "open_file")
        {
            var filePath = args.GetValueOrDefault("path", "");
            var ext = Path.GetExtension(filePath);
            if (DangerousExtensions.Any(d => d.Equals(ext, StringComparison.OrdinalIgnoreCase)))
            {
                return new RiskAssessment
                {
                    Level = RiskLevel.Critical,
                    RequiresConfirmation = true,
                    MatchedRuleKey = $"open_file:{ext.ToLowerInvariant()}",
                    Reason = $"Open potentially executable file '{filePath}'."
                };
            }
        }

        if (tool is "press_key" or "send_keys")
        {
            var key = args.GetValueOrDefault("key", "").Trim();
            var context = $"{args.GetValueOrDefault("context", "")} {args.GetValueOrDefault("name", "")}";
            var isEnter = key.Contains("ENTER", StringComparison.OrdinalIgnoreCase) ||
                          key.Contains("RETURN", StringComparison.OrdinalIgnoreCase);
            var isDestructiveKey = key.Contains("DELETE", StringComparison.OrdinalIgnoreCase) ||
                                   key.Contains("ALT+F4", StringComparison.OrdinalIgnoreCase) ||
                                   key.Contains("WIN+R", StringComparison.OrdinalIgnoreCase) ||
                                   key.Contains("CTRL+ALT+DEL", StringComparison.OrdinalIgnoreCase) ||
                                   key.Contains("CTRL+ENTER", StringComparison.OrdinalIgnoreCase);

            if (isDestructiveKey || (isEnter && (ContainsSensitiveKeyword(context) || untrustedContextFlagged)))
            {
                return new RiskAssessment
                {
                    Level = RiskLevel.High,
                    RequiresConfirmation = true,
                    MatchedRuleKey = $"press_key:{key.ToUpperInvariant()}",
                    Reason = string.IsNullOrWhiteSpace(context.Trim())
                        ? $"Send sensitive shortcut '{key}'."
                        : $"Send '{key}' in context '{context.Trim()}'."
                };
            }
        }

        if (tool is "click_element")
        {
            var target = $"{args.GetValueOrDefault("name", "")} {args.GetValueOrDefault("automation_id", "")}";
            if (ContainsSensitiveKeyword(target))
            {
                return new RiskAssessment
                {
                    Level = RiskLevel.High,
                    RequiresConfirmation = true,
                    MatchedRuleKey = $"click_element:{target.Trim().ToLowerInvariant()}",
                    Reason = $"Click potentially irreversible control '{target.Trim()}'."
                };
            }
        }

        if (tool is "adapter_intent")
        {
            var app = args.GetValueOrDefault("application", "");
            var intent = args.GetValueOrDefault("intent", "");
            var intentArgs = args.GetValueOrDefault("arguments_json", "");
            if (ContainsSensitiveKeyword(intent) || intent.Contains("save", StringComparison.OrdinalIgnoreCase) || intent.Contains("settings", StringComparison.OrdinalIgnoreCase))
            {
                return new RiskAssessment
                {
                    Level = RiskLevel.High,
                    RequiresConfirmation = true,
                    MatchedRuleKey = $"adapter_intent:{app.ToLowerInvariant()}.{intent.ToLowerInvariant()}",
                    Reason = $"Run adapter intent '{app}.{intent}' with args {intentArgs}."
                };
            }
        }

        if (tool is "move_file")
        {
            return new RiskAssessment
            {
                Level = RiskLevel.High,
                RequiresConfirmation = untrustedContextFlagged,
                MatchedRuleKey = "move_file",
                Reason = $"Move '{args.GetValueOrDefault("source", "")}' to '{args.GetValueOrDefault("destination", "")}'."
            };
        }

        if (tool is "write_text_file" or "append_text_file" or "replace_in_file" or "rename_file" or "restore_checkpoint" or "undo_last_file_op" or "enter_text" or "click_at" or "drag_and_drop")
        {
            return new RiskAssessment
            {
                Level = untrustedContextFlagged ? RiskLevel.High : RiskLevel.Medium,
                RequiresConfirmation = untrustedContextFlagged,
                MatchedRuleKey = tool,
                Reason = untrustedContextFlagged
                    ? $"Mutating action '{tool}' follows suspicious untrusted content."
                    : $"Mutating action '{tool}'."
            };
        }

        return new RiskAssessment
        {
            Level = RiskLevel.Low,
            RequiresConfirmation = false,
            MatchedRuleKey = tool,
            Reason = "Low-risk read or guidance action."
        };
    }

    public bool RequiresConfirmation(string toolName, IReadOnlyDictionary<string, string> arguments, out ConfirmationRequest? request)
    {
        request = null;
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in arguments)
        {
            dict[pair.Key] = pair.Value ?? string.Empty;
        }

        var assessment = ClassifyRisk(new ToolCall { Name = toolName, Arguments = dict });
        if (!assessment.RequiresConfirmation && !assessment.IsDenied)
        {
            return false;
        }

        request = BuildConfirmationRequest(toolName, dict, assessment, Settings.ReviewCountdownSeconds);
        return true;
    }

    public static ConfirmationRequest BuildConfirmationRequest(
        string toolName,
        IReadOnlyDictionary<string, string> arguments,
        RiskAssessment assessment,
        int countdownSeconds)
    {
        var detailJson = JsonSerializer.Serialize(new
        {
            tool = toolName,
            arguments,
            risk = assessment.Level.ToString(),
            ruleKey = assessment.MatchedRuleKey
        });

        return new ConfirmationRequest
        {
            Title = assessment.Level >= RiskLevel.Critical ? $"Confirm critical action: {toolName}" : $"Review action: {toolName}",
            Message = $"A review is pending. {assessment.Reason}",
            Risk = assessment.Level,
            RuleKey = assessment.MatchedRuleKey,
            CountdownSeconds = Math.Clamp(countdownSeconds, 0, 300),
            DetailJson = detailJson,
            ToolName = toolName
        };
    }

    public ToolResult ValidateToolCall(ToolCall call)
    {
        if (call is null || string.IsNullOrWhiteSpace(call.Name))
        {
            return ToolResult.Fail("Tool name is required.");
        }

        var name = call.Name.Trim();
        if (ForbiddenToolTokens.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase)))
        {
            return ToolResult.Fail("Unrestricted shell or code execution is not allowed.");
        }

        var settings = Settings;
        if (call.Arguments is not null)
        {
            if (name.Equals("open_application", StringComparison.OrdinalIgnoreCase))
            {
                var app = call.Arguments.GetValueOrDefault("application", "");
                if (!string.IsNullOrWhiteSpace(app) && ContainsDangerousToken(app, DangerousApps))
                {
                    return ToolResult.Fail($"Launching '{app}' is blocked by shell/admin execution policy.");
                }

                var appArgs = call.Arguments.GetValueOrDefault("arguments", "");
                if (!string.IsNullOrWhiteSpace(appArgs) && ContainsDangerousShellArgs(appArgs))
                {
                    return ToolResult.Fail("Shell execution flags in application arguments are not allowed.");
                }
            }

            if (settings.EnablePromptInjectionDefense)
            {
                foreach (var pair in call.Arguments)
                {
                    if (string.IsNullOrEmpty(pair.Value))
                    {
                        continue;
                    }

                    var analysis = PromptInjectionGuard.AnalyzeText(pair.Value);
                    if (analysis.MatchedSignals.Contains("untrusted_tag_breakout") ||
                        analysis.MatchedSignals.Contains("tool_call_spoof"))
                    {
                        return ToolResult.Fail($"Blocked suspicious argument '{pair.Key}': {analysis.Summary}");
                    }
                }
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

    private static bool CheckDirectoryPolicy(string full, AgentSettings settings, out string reason)
    {
        foreach (var restricted in settings.RestrictedDirectories)
        {
            if (string.IsNullOrWhiteSpace(restricted))
            {
                continue;
            }

            try
            {
                var canonicalRestricted = PathGuard.Canonicalize(restricted);
                if (PathGuard.IsUnderRoot(full, canonicalRestricted) || PathGuard.EqualsPath(full, canonicalRestricted))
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

        foreach (var allowed in settings.AllowedDirectories)
        {
            if (string.IsNullOrWhiteSpace(allowed))
            {
                continue;
            }

            try
            {
                var canonicalAllowed = PathGuard.Canonicalize(allowed);
                if (PathGuard.IsUnderRoot(full, canonicalAllowed) || PathGuard.EqualsPath(full, canonicalAllowed))
                {
                    reason = string.Empty;
                    return true;
                }
            }
            catch (Exception)
            {
                // Ignore invalid allowlist entry.
            }
        }

        reason = "Path is outside the allowed directories.";
        return false;
    }

    private static SafetyRule? FindMatchingSafetyRule(IReadOnlyList<SafetyRule> rules, string toolName, IReadOnlyDictionary<string, string> args)
    {
        var combinedArgs = string.Join(" ", args.Select(p => $"{p.Key}={p.Value}"));
        foreach (var rule in rules)
        {
            if (!rule.Enabled)
            {
                continue;
            }

            var toolMatches = rule.ToolName == "*" ||
                              string.Equals(rule.ToolName, toolName, StringComparison.OrdinalIgnoreCase);
            if (!toolMatches)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(rule.Pattern) ||
                combinedArgs.Contains(rule.Pattern, StringComparison.OrdinalIgnoreCase) ||
                toolName.Contains(rule.Pattern, StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }

        return null;
    }

    private static bool ContainsDangerousToken(string value, string[] tokens)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var baseName = Path.GetFileNameWithoutExtension(value.Trim().Trim('"'));
        return tokens.Any(t =>
            string.Equals(baseName, t, StringComparison.OrdinalIgnoreCase) ||
            value.Contains(t + ".exe", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsDangerousShellArgs(string args)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            return false;
        }

        var lower = args.ToLowerInvariant();
        return lower.Contains("powershell") ||
               lower.Contains("pwsh") ||
               lower.Contains("cmd.exe") ||
               lower.Contains("cmd /c") ||
               lower.Contains("cmd /k") ||
               lower.Contains("-enc ") ||
               lower.Contains("-encodedcommand") ||
               lower.Contains("--command") ||
               lower.Contains("--install-extension") ||
               lower.Contains("mshta") ||
               lower.Contains("wscript") ||
               lower.Contains("cscript");
    }

    private static bool ContainsSensitiveKeyword(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return SensitiveActionKeywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> GetTrustedInstallRoots()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
        };

        return roots.Where(r => !string.IsNullOrWhiteSpace(r));
    }

    private static void EnsureDefaults(AgentSettings settings)
    {
        settings.Normalize();

        if (settings.AllowedDirectories.Count == 0)
        {
            AddIfExists(settings.AllowedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddIfExists(settings.AllowedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile))
            {
                AddIfExists(settings.AllowedDirectories, Path.Combine(profile, "Downloads"));
            }
        }

        if (settings.RestrictedDirectories.Count == 0)
        {
            AddIfExists(settings.RestrictedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            AddIfExists(settings.RestrictedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            AddIfExists(settings.RestrictedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            AddIfExists(settings.RestrictedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.System));
            AddIfExists(settings.RestrictedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));
            AddIfExists(settings.RestrictedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            AddIfExists(settings.RestrictedDirectories, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                // Protect the agent's own database, settings, models, and caches from prompt injection.
                AddIfExists(settings.RestrictedDirectories, Path.Combine(localAppData, "OfflineDesktopAgent"));
            }

            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile))
            {
                AddIfExists(settings.RestrictedDirectories, Path.Combine(profile, ".ssh"));
                AddIfExists(settings.RestrictedDirectories, Path.Combine(profile, ".aws"));
                AddIfExists(settings.RestrictedDirectories, Path.Combine(profile, ".gnupg"));
            }
        }

        if (settings.ApprovedApplications.Count == 0)
        {
            settings.ApprovedApplications.AddRange(
            [
                "notepad", "explorer", "excel", "winword", "powerpnt",
                "msedge", "chrome", "code", "calc", "mspaint", "wordpad"
            ]);
        }

        if (settings.SensitiveWindowPatterns.Count == 0)
        {
            settings.SensitiveWindowPatterns.AddRange(
            [
                "1password", "bitwarden", "keepass", "lastpass", "dashlane",
                "credential", "windows security", "inprivate", "incognito", "keychain"
            ]);
        }
    }

    private static void AddIfExists(List<string> list, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && !list.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(path);
        }
    }
}
