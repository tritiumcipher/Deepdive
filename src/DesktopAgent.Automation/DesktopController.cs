using System.Diagnostics;
using System.Text.Json;
using DesktopAgent.Automation.Keyboard;
using DesktopAgent.Automation.Mouse;
using DesktopAgent.Automation.UIAutomation;
using DesktopAgent.Automation.Windows;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Automation;

public sealed class DesktopController : IDesktopController
{
    private readonly WindowEnumerator _windows = new();
    private readonly UiAutomationService _uia = new();
    private readonly KeyboardController _keyboard = new();
    private readonly MouseController _mouse = new();
    private readonly IPermissionService _permissions;
    private IAgentPointer? _pointer;

    public DesktopController(IPermissionService permissions)
    {
        _permissions = permissions;
    }

    public void UsePointer(IAgentPointer pointer) => _pointer = pointer;

    public event EventHandler? AutomatedInput;

    public WindowEnumerator Windows => _windows;
    public UiAutomationService Automation => _uia;
    public KeyboardController Keyboard => _keyboard;
    public MouseController Mouse => _mouse;

    public WindowInfo? GetActiveWindow() => _windows.GetActiveWindow();

    public IReadOnlyList<WindowInfo> ListOpenWindows() => _windows.ListOpenWindows();

    public IReadOnlyList<AccessibleControlInfo> InspectWindow(long? handle, int maxControls) =>
        _uia.Inspect(ResolveHandle(handle), null, maxControls);

    public IReadOnlyList<AccessibleControlInfo> InspectAccessibleControls(long? handle, string? nameContains, int maxControls) =>
        _uia.Inspect(ResolveHandle(handle), nameContains, maxControls);

    public async Task OpenApplicationAsync(string application, string? arguments, CancellationToken cancellationToken)
    {
        if (!_permissions.IsApplicationApproved(application, out var reason))
        {
            throw new InvalidOperationException(reason);
        }

        if (!string.IsNullOrWhiteSpace(arguments))
        {
            if (arguments.Contains("powershell", StringComparison.OrdinalIgnoreCase) ||
                arguments.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase) ||
                arguments.StartsWith("/c", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Unsafe application arguments were rejected.");
            }

            if (LooksLikePath(arguments) && !_permissions.IsPathAllowed(arguments, out var pathReason))
            {
                throw new InvalidOperationException(pathReason);
            }
        }

        var start = new ProcessStartInfo
        {
            FileName = ResolveApplication(application),
            Arguments = arguments ?? string.Empty,
            UseShellExecute = true
        };
        Process.Start(start);
        await Task.Delay(800, cancellationToken).ConfigureAwait(false);
    }

    public async Task ActivateWindowAsync(long? handle, string? titleContains, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WindowInfo? target = null;
        if (handle is > 0)
        {
            target = _windows.FromHandle(new IntPtr(handle.Value));
        }
        else if (!string.IsNullOrWhiteSpace(titleContains))
        {
            target = _windows.FindByTitle(titleContains);
        }

        if (target is null)
        {
            throw new InvalidOperationException("Target window was not found.");
        }

        for (var attempt = 0; attempt < 5; attempt++)
        {
            _windows.Activate(new IntPtr(target.Handle));
            await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            var foreground = GetActiveWindow();
            if (foreground is not null && foreground.Handle == target.Handle)
            {
                return;
            }
        }

        throw new InvalidOperationException("Windows refused to activate the target window.");
    }

    public async Task ClickElementAsync(string? name, string? automationId, string? controlType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var active = GetActiveWindow() ?? throw new InvalidOperationException("No active window.");
        var element = _uia.FindControl(new IntPtr(active.Handle), name, automationId, controlType)
                      ?? throw new InvalidOperationException("Accessible control was not found.");

        AutomatedInput?.Invoke(this, EventArgs.Empty);
        var point = GetSafeClickPoint(element);
        if (_pointer is not null)
        {
            await _pointer.ClickAsync(point.X, point.Y, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (element.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out _) ||
            element.TryGetCurrentPattern(System.Windows.Automation.TogglePattern.Pattern, out _) ||
            element.TryGetCurrentPattern(System.Windows.Automation.SelectionItemPattern.Pattern, out _))
        {
            _uia.InvokeOrClick(element);
            return;
        }

        _mouse.ClickAt(point.X, point.Y);
    }

    public async Task EnterTextAsync(string text, string? name, string? automationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var active = GetActiveWindow() ?? throw new InvalidOperationException("No active window.");
        AutomatedInput?.Invoke(this, EventArgs.Empty);
        if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(automationId))
        {
            var element = _uia.FindControl(new IntPtr(active.Handle), name, automationId, null)
                          ?? throw new InvalidOperationException("Target text control was not found.");
            var point = GetSafeClickPoint(element);
            if (_pointer is not null)
            {
                await _pointer.ClickAsync(point.X, point.Y, cancellationToken).ConfigureAwait(false);
            }

            if (_uia.TrySetValue(element, text))
            {
                return;
            }
        }

        _keyboard.EnterText(text);
    }

    public Task PressKeyAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AutomatedInput?.Invoke(this, EventArgs.Empty);
        _keyboard.PressShortcut(key);
        return Task.CompletedTask;
    }

    public Task ScrollWindowAsync(int delta, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AutomatedInput?.Invoke(this, EventArgs.Empty);
        _mouse.Scroll(delta);
        return Task.CompletedTask;
    }

    public Task ReleaseHeldInputsAsync()
    {
        _keyboard.ReleaseAll();
        _mouse.ReleaseAll();
        return Task.CompletedTask;
    }

    private static (int X, int Y) GetSafeClickPoint(System.Windows.Automation.AutomationElement element)
    {
        try
        {
            var point = element.GetClickablePoint();
            if (!double.IsNaN(point.X) && !double.IsNaN(point.Y))
            {
                return ((int)point.X, (int)point.Y);
            }
        }
        catch (Exception)
        {
            // Fall back to the control bounds when a clickable point is unavailable.
        }

        var rect = element.Current.BoundingRectangle;
        return ((int)(rect.X + rect.Width / 2), (int)(rect.Y + rect.Height / 2));
    }

    public AccessibleControlInfo? FindControlBounds(string? name, string? automationId)
    {
        var controls = InspectAccessibleControls(null, name, 80);
        return controls.FirstOrDefault(c =>
            (!string.IsNullOrWhiteSpace(automationId) && c.AutomationId.Equals(automationId, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(name) && c.Name.Contains(name, StringComparison.OrdinalIgnoreCase)));
    }

    public string ToJson(object value) => JsonSerializer.Serialize(value);

    private IntPtr ResolveHandle(long? handle)
    {
        if (handle is > 0)
        {
            return new IntPtr(handle.Value);
        }

        var active = GetActiveWindow();
        return active is null ? IntPtr.Zero : new IntPtr(active.Handle);
    }

    private static bool LooksLikePath(string value) =>
        value.Contains('\\') || value.Contains('/') || value.Contains(':');

    private static string ResolveApplication(string application)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(application).ToLowerInvariant();
        return name switch
        {
            "notepad" => "notepad.exe",
            "explorer" => "explorer.exe",
            "excel" => "excel.exe",
            "winword" or "word" => "winword.exe",
            "powerpnt" or "powerpoint" => "powerpnt.exe",
            "msedge" or "edge" => "msedge.exe",
            "chrome" => "chrome.exe",
            "code" or "vscode" => "code.cmd",
            "windowsterminal" or "wt" => "wt.exe",
            "calc" => "calc.exe",
            "mspaint" or "paint" => "mspaint.exe",
            _ => application.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? application : application + ".exe"
        };
    }
}
