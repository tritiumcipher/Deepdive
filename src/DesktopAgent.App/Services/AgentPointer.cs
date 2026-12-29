using DesktopAgent.Automation.Mouse;
using DesktopAgent.Core.Interfaces;

namespace DesktopAgent.App.Services;

public sealed class AgentPointer : IAgentPointer
{
    private readonly IOverlayGuide _overlay;
    private readonly MouseController _mouse;
    private readonly Func<string> _speed;

    public AgentPointer(IOverlayGuide overlay, MouseController mouse, Func<string> speed)
    {
        _overlay = overlay;
        _mouse = mouse;
        _speed = speed;
    }

    public Task ShowAsync() => _overlay.ShowCursorAsync();

    public Task HideAsync() => _overlay.HideCursorAsync();

    public Task MoveToAsync(int x, int y, CancellationToken cancellationToken) =>
        _overlay.MoveCursorAsync(x, y, DurationMs(), cancellationToken);

    public async Task ClickAsync(int x, int y, CancellationToken cancellationToken)
    {
        await MoveToAsync(x, y, cancellationToken).ConfigureAwait(false);
        await _overlay.PulseClickAsync().ConfigureAwait(false);
        _mouse.ClickAtPreservingUserCursor(x, y);
    }

    private int DurationMs() => _speed() switch
    {
        "Deliberate" => 520,
        "Fast" => 140,
        _ => 280
    };
}
