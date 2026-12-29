using DesktopAgent.Core.Interfaces;

namespace DesktopAgent.Automation;

public sealed class EmergencyStopService : IEmergencyStop
{
    private readonly object _gate = new();
    private CancellationTokenSource _cts = new();

    public bool IsStopRequested
    {
        get
        {
            lock (_gate)
            {
                return _cts.IsCancellationRequested;
            }
        }
    }

    public CancellationToken Token
    {
        get
        {
            lock (_gate)
            {
                return _cts.Token;
            }
        }
    }

    public event EventHandler? StopRequested;

    public string LastReason { get; private set; } = string.Empty;

    public void RequestStop(string reason)
    {
        lock (_gate)
        {
            LastReason = reason;
            if (!_cts.IsCancellationRequested)
            {
                _cts.Cancel();
            }
        }

        StopRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Reset()
    {
        lock (_gate)
        {
            if (_cts.IsCancellationRequested)
            {
                _cts.Dispose();
                _cts = new CancellationTokenSource();
            }

            LastReason = string.Empty;
        }
    }
}
