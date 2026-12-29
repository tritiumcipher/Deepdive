using System.Security.Cryptography;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;
using DesktopAgent.Vision.Capture;

namespace DesktopAgent.Vision;

public sealed class SessionObserver : ISessionObserver
{
    private readonly IDesktopController _desktop;
    private readonly IPermissionService _permissions;
    private readonly ScreenCaptureService _capture = new();
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private string _lastFingerprint = string.Empty;

    public SessionObserver(IDesktopController desktop, IPermissionService permissions)
    {
        _desktop = desktop;
        _permissions = permissions;
    }

    public SessionObservation? Latest { get; private set; }

    public void Start()
    {
        Stop();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
            _loop?.Wait(500);
        }
        catch (Exception)
        {
            // Observation shutdown is best-effort.
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _loop = null;
        }
    }

    public string DescribeLatest()
    {
        var latest = Latest;
        if (latest is null)
        {
            return "No live observation yet.";
        }

        return
            $"""
            Active window: {latest.ActiveWindow} [{latest.ActiveProcess}]
            Screen changed: {latest.ScreenChanged}
            Visible controls: {string.Join(", ", latest.VisibleControls.Take(16))}
            """;
    }

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                CaptureOnce();
            }
            catch (Exception)
            {
                // Keep the session alive if a single observation fails.
            }

            var delay = Math.Clamp(_permissions.Settings.ObservationIntervalMs, 600, 3000);
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void CaptureOnce()
    {
        var settings = _permissions.Settings;
        var active = _desktop.GetActiveWindow();
        var controls = _desktop.InspectAccessibleControls(active?.Handle, null, 24)
            .Select(c => string.IsNullOrWhiteSpace(c.Name) ? c.ControlType : c.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .Take(16)
            .ToList();

        var fingerprint = string.Empty;
        try
        {
            var frame = _capture.Capture(active, activeWindowOnly: true, Math.Min(settings.ScreenshotMaxWidth, 640), Math.Min(settings.ScreenshotMaxHeight, 360));
            fingerprint = Fingerprint(frame);
        }
        catch (Exception)
        {
            fingerprint = _lastFingerprint;
        }

        var observation = new SessionObservation
        {
            ActiveWindow = active?.Title ?? string.Empty,
            ActiveProcess = active?.ProcessName ?? string.Empty,
            VisibleControls = controls,
            FrameFingerprint = fingerprint,
            ScreenChanged = !string.Equals(fingerprint, _lastFingerprint, StringComparison.Ordinal)
        };
        _lastFingerprint = fingerprint;
        lock (_gate)
        {
            Latest = observation;
        }
    }

    private static string Fingerprint(System.Windows.Media.Imaging.BitmapSource frame)
    {
        var stride = (frame.PixelWidth * frame.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * frame.PixelHeight];
        frame.CopyPixels(pixels, stride, 0);
        var hash = SHA256.HashData(pixels);
        Array.Clear(pixels);
        return Convert.ToHexString(hash.AsSpan(0, 8));
    }
}
