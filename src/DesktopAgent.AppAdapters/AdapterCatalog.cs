using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.AppAdapters;

public abstract class WindowAdapterBase : IApplicationAdapter
{
    protected readonly IDesktopController Desktop;

    protected WindowAdapterBase(IDesktopController desktop)
    {
        Desktop = desktop;
    }

    public abstract string ApplicationId { get; }
    protected abstract string[] ProcessNames { get; }

    public bool CanHandle(WindowInfo window) =>
        ProcessNames.Any(p => window.ProcessName.Equals(p, StringComparison.OrdinalIgnoreCase));

    public abstract Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken);

    protected async Task EnsureActiveAsync(CancellationToken cancellationToken)
    {
        var match = Desktop.ListOpenWindows().FirstOrDefault(CanHandle);
        if (match is null)
        {
            throw new InvalidOperationException($"{ApplicationId} is not open.");
        }

        await Desktop.ActivateWindowAsync(match.Handle, null, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class NotepadAdapter : WindowAdapterBase
{
    public NotepadAdapter(IDesktopController desktop) : base(desktop) { }
    public override string ApplicationId => "notepad";
    protected override string[] ProcessNames => ["notepad"];

    public override async Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
    {
        await EnsureActiveAsync(cancellationToken).ConfigureAwait(false);
        switch (intent.ToLowerInvariant())
        {
            case "new":
                await Desktop.PressKeyAsync("CTRL+N", cancellationToken).ConfigureAwait(false);
                return ToolResult.Ok("Requested a new Notepad document.");
            case "type":
                await Desktop.EnterTextAsync(arguments.GetValueOrDefault("text", ""), null, null, cancellationToken).ConfigureAwait(false);
                return ToolResult.Ok("Typed text into Notepad.");
            case "save":
                await Desktop.PressKeyAsync("CTRL+S", cancellationToken).ConfigureAwait(false);
                await Task.Delay(400, cancellationToken).ConfigureAwait(false);
                if (arguments.TryGetValue("path", out var path) && !string.IsNullOrWhiteSpace(path))
                {
                    await Desktop.EnterTextAsync(path, null, null, cancellationToken).ConfigureAwait(false);
                    await Desktop.PressKeyAsync("ENTER", cancellationToken).ConfigureAwait(false);
                }
                return ToolResult.Ok("Issued Notepad save. Verify the file exists before reporting success.");
            default:
                return ToolResult.Fail($"Unknown Notepad intent '{intent}'.");
        }
    }
}

public sealed class ExplorerAdapter : WindowAdapterBase
{
    public ExplorerAdapter(IDesktopController desktop) : base(desktop) { }
    public override string ApplicationId => "explorer";
    protected override string[] ProcessNames => ["explorer"];

    public override async Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
    {
        if (intent.Equals("open_folder", StringComparison.OrdinalIgnoreCase))
        {
            var path = arguments.GetValueOrDefault("path", "");
            await Desktop.OpenApplicationAsync("explorer", path, cancellationToken).ConfigureAwait(false);
            return ToolResult.Ok($"Opened File Explorer at {path}.");
        }

        return ToolResult.Fail($"Unknown Explorer intent '{intent}'.");
    }
}

public sealed class BrowserAdapter : WindowAdapterBase
{
    public BrowserAdapter(IDesktopController desktop) : base(desktop) { }
    public override string ApplicationId => "browser";
    protected override string[] ProcessNames => ["msedge", "chrome"];

    public override async Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
    {
        var existing = Desktop.ListOpenWindows().FirstOrDefault(CanHandle);
        if (existing is null)
        {
            await Desktop.OpenApplicationAsync("msedge", arguments.GetValueOrDefault("url", ""), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await Desktop.ActivateWindowAsync(existing.Handle, null, cancellationToken).ConfigureAwait(false);
        }

        switch (intent.ToLowerInvariant())
        {
            case "navigate":
                await Desktop.PressKeyAsync("CTRL+L", cancellationToken).ConfigureAwait(false);
                await Desktop.EnterTextAsync(arguments.GetValueOrDefault("url", ""), null, null, cancellationToken).ConfigureAwait(false);
                await Desktop.PressKeyAsync("ENTER", cancellationToken).ConfigureAwait(false);
                return ToolResult.Ok("Navigated the existing browser. CAPTCHA and login protections are not bypassed.");
            case "fill":
                await Desktop.EnterTextAsync(arguments.GetValueOrDefault("text", ""), arguments.GetValueOrDefault("name"), null, cancellationToken).ConfigureAwait(false);
                return ToolResult.Ok("Filled a browser field without submitting.");
            default:
                return ToolResult.Fail($"Unknown browser intent '{intent}'.");
        }
    }
}

public sealed class OfficeAdapter : WindowAdapterBase
{
    private readonly string _id;
    public OfficeAdapter(IDesktopController desktop, string id) : base(desktop) => _id = id;
    public override string ApplicationId => _id;
    protected override string[] ProcessNames => _id switch
    {
        "excel" => ["excel"],
        "word" => ["winword"],
        "powerpoint" => ["powerpnt"],
        _ => [_id]
    };

    public override async Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
    {
        if (Desktop.ListOpenWindows().All(w => !CanHandle(w)))
        {
            await Desktop.OpenApplicationAsync(_id == "word" ? "winword" : _id == "powerpoint" ? "powerpnt" : "excel", null, cancellationToken).ConfigureAwait(false);
        }

        await EnsureActiveAsync(cancellationToken).ConfigureAwait(false);
        switch (intent.ToLowerInvariant())
        {
            case "new":
                await Desktop.PressKeyAsync("CTRL+N", cancellationToken).ConfigureAwait(false);
                return ToolResult.Ok($"Created a new {_id} document request.");
            case "type":
                await Desktop.EnterTextAsync(arguments.GetValueOrDefault("text", ""), null, null, cancellationToken).ConfigureAwait(false);
                return ToolResult.Ok($"Typed into {_id}.");
            case "save":
                await Desktop.PressKeyAsync("CTRL+S", cancellationToken).ConfigureAwait(false);
                return ToolResult.Ok($"Issued {_id} save. Verify the file before reporting success.");
            default:
                return ToolResult.Fail($"Unknown {_id} intent '{intent}'.");
        }
    }
}

public sealed class VsCodeAdapter : WindowAdapterBase
{
    public VsCodeAdapter(IDesktopController desktop) : base(desktop) { }
    public override string ApplicationId => "code";
    protected override string[] ProcessNames => ["code"];

    public override async Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
    {
        if (intent.Equals("open_folder", StringComparison.OrdinalIgnoreCase))
        {
            await Desktop.OpenApplicationAsync("code", arguments.GetValueOrDefault("path", ""), cancellationToken).ConfigureAwait(false);
            return ToolResult.Ok("Opened the folder in VS Code.");
        }

        await EnsureActiveAsync(cancellationToken).ConfigureAwait(false);
        if (intent.Equals("problems", StringComparison.OrdinalIgnoreCase))
        {
            await Desktop.PressKeyAsync("CTRL+SHIFT+M", cancellationToken).ConfigureAwait(false);
            var text = Desktop.InspectAccessibleControls(null, null, 80);
            return ToolResult.Ok("Opened the VS Code Problems view.", System.Text.Json.JsonSerializer.Serialize(text), verified: true);
        }

        return ToolResult.Fail($"Unknown VS Code intent '{intent}'.");
    }
}

public sealed class TerminalAdapter : WindowAdapterBase
{
    public TerminalAdapter(IDesktopController desktop) : base(desktop) { }
    public override string ApplicationId => "terminal";
    protected override string[] ProcessNames => ["windowsterminal", "wt"];

    public override async Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
    {
        await Desktop.OpenApplicationAsync("wt", null, cancellationToken).ConfigureAwait(false);
        return ToolResult.Ok("Opened Windows Terminal. The agent will not type unrestricted shell commands.");
    }
}

public sealed class SettingsAdapter : WindowAdapterBase
{
    public SettingsAdapter(IDesktopController desktop) : base(desktop) { }
    public override string ApplicationId => "settings";
    protected override string[] ProcessNames => ["systemsettings"];

    public override async Task<ToolResult> ExecuteIntentAsync(string intent, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
    {
        await Desktop.OpenApplicationAsync("ms-settings:", null, cancellationToken).ConfigureAwait(false);
        return ToolResult.Fail("Changing Windows security settings requires explicit confirmation and is blocked by default.");
    }
}

public sealed class AdapterRegistry
{
    private readonly List<IApplicationAdapter> _adapters;

    public AdapterRegistry(IDesktopController desktop)
    {
        _adapters =
        [
            new NotepadAdapter(desktop),
            new ExplorerAdapter(desktop),
            new BrowserAdapter(desktop),
            new OfficeAdapter(desktop, "excel"),
            new OfficeAdapter(desktop, "word"),
            new OfficeAdapter(desktop, "powerpoint"),
            new VsCodeAdapter(desktop),
            new TerminalAdapter(desktop),
            new SettingsAdapter(desktop)
        ];
    }

    public IApplicationAdapter? Find(string applicationId) =>
        _adapters.FirstOrDefault(a => a.ApplicationId.Equals(applicationId, StringComparison.OrdinalIgnoreCase));
}
