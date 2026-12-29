using System.Security.Cryptography;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Vision;

public sealed class FrameDiffResult
{
    public string Fingerprint { get; init; } = string.Empty;
    public bool ScreenChanged { get; init; }
    public double ChangeRatio { get; init; }
    public IReadOnlyList<ScreenRect> ChangedRegions { get; init; } = [];
    public ObservationActivityState ActivityState { get; init; } = ObservationActivityState.Idle;
    public bool SpinnerDetected { get; init; }
    public bool IsSettled { get; init; } = true;
    public long IdleDurationMs { get; init; }
    public int ConsecutiveUnchangedFrames { get; init; }
    public string DeltaSummary { get; init; } = string.Empty;
}

/// <summary>
/// CPU-friendly, pure net8.0 block-SAD frame differ with ROI extraction,
/// spinner/progress/dialog/toast heuristics, and a bounded temporal event buffer.
/// </summary>
public sealed class FrameDiffAnalyzer
{
    private readonly object _gate = new();
    private readonly int _gridCols;
    private readonly int _gridRows;
    private readonly int _maxEvents;
    private readonly double _pixelDiffThreshold;
    private readonly double _frameChangedThreshold;
    private readonly TimeSpan _settleDuration;
    private readonly Queue<TemporalEvent> _events = new();
    private readonly Queue<double> _recentRatios = new();
    private readonly Queue<ScreenRect?> _recentPrimaryRegions = new();

    private byte[]? _previousLuma;
    private int _previousWidth;
    private int _previousHeight;
    private string _previousFingerprint = string.Empty;
    private int _unchangedFrames;
    private DateTimeOffset _lastChangeUtc;
    private bool _hasBaseline;

    public FrameDiffAnalyzer(
        int gridCols = 16,
        int gridRows = 9,
        double pixelDiffThreshold = 14.0,
        double frameChangedThreshold = 0.015,
        TimeSpan? settleDuration = null,
        int maxEvents = 128)
    {
        _gridCols = Math.Clamp(gridCols, 4, 64);
        _gridRows = Math.Clamp(gridRows, 4, 36);
        _pixelDiffThreshold = Math.Clamp(pixelDiffThreshold, 1.0, 128.0);
        _frameChangedThreshold = Math.Clamp(frameChangedThreshold, 0.001, 0.9);
        _settleDuration = settleDuration ?? TimeSpan.FromMilliseconds(900);
        _maxEvents = Math.Clamp(maxEvents, 16, 1024);
        _lastChangeUtc = DateTimeOffset.UtcNow;
    }

    public FrameDiffResult AnalyzeBgra(
        ReadOnlySpan<byte> bgraPixels,
        int width,
        int height,
        int stride,
        DateTimeOffset? timestampUtc = null)
    {
        if (width <= 0 || height <= 0 || stride < width * 4 || bgraPixels.Length < (long)stride * height)
        {
            return RecordFailure("Invalid frame buffer dimensions.", timestampUtc ?? DateTimeOffset.UtcNow);
        }

        var cellCount = _gridCols * _gridRows;
        var luma = new byte[cellCount];
        var cellW = Math.Max(1, width / _gridCols);
        var cellH = Math.Max(1, height / _gridRows);

        for (var gy = 0; gy < _gridRows; gy++)
        {
            var y0 = gy * cellH;
            var y1 = gy == _gridRows - 1 ? height : Math.Min(height, y0 + cellH);
            var stepY = Math.Max(1, (y1 - y0) / 4);

            for (var gx = 0; gx < _gridCols; gx++)
            {
                var x0 = gx * cellW;
                var x1 = gx == _gridCols - 1 ? width : Math.Min(width, x0 + cellW);
                var stepX = Math.Max(1, (x1 - x0) / 4);

                long sum = 0;
                var samples = 0;
                for (var y = y0; y < y1; y += stepY)
                {
                    var rowOffset = y * stride;
                    for (var x = x0; x < x1; x += stepX)
                    {
                        var p = rowOffset + (x * 4);
                        var b = bgraPixels[p];
                        var g = bgraPixels[p + 1];
                        var r = bgraPixels[p + 2];
                        sum += (r * 77 + g * 150 + b * 29) >> 8;
                        samples++;
                    }
                }

                luma[gy * _gridCols + gx] = samples > 0 ? (byte)(sum / samples) : (byte)0;
            }
        }

        return AnalyzeLumaGrid(luma, width, height, timestampUtc ?? DateTimeOffset.UtcNow);
    }

    public FrameDiffResult AnalyzeLumaGrid(
        byte[] gridLuma,
        int screenWidth,
        int screenHeight,
        DateTimeOffset? timestampUtc = null)
    {
        var now = timestampUtc ?? DateTimeOffset.UtcNow;
        var expected = _gridCols * _gridRows;
        if (gridLuma is null || gridLuma.Length != expected || screenWidth <= 0 || screenHeight <= 0)
        {
            return RecordFailure("Invalid luma grid dimensions.", now);
        }

        var fingerprint = Convert.ToHexString(SHA256.HashData(gridLuma)).AsSpan(0, 16).ToString();

        lock (_gate)
        {
            if (!_hasBaseline || _previousLuma is null || _previousWidth != screenWidth || _previousHeight != screenHeight)
            {
                _previousLuma = [.. gridLuma];
                _previousWidth = screenWidth;
                _previousHeight = screenHeight;
                _previousFingerprint = fingerprint;
                _hasBaseline = true;
                _unchangedFrames = 0;
                _lastChangeUtc = now;
                _recentRatios.Clear();
                _recentPrimaryRegions.Clear();

                AppendEvent(new TemporalEvent
                {
                    TimestampUtc = now,
                    State = ObservationActivityState.Idle,
                    ChangeRatio = 0,
                    Summary = "Initial perception baseline captured."
                });

                return new FrameDiffResult
                {
                    Fingerprint = fingerprint,
                    ScreenChanged = false,
                    ChangeRatio = 0,
                    ChangedRegions = [],
                    ActivityState = ObservationActivityState.Idle,
                    SpinnerDetected = false,
                    IsSettled = true,
                    IdleDurationMs = 0,
                    ConsecutiveUnchangedFrames = 0,
                    DeltaSummary = "Baseline frame initialized."
                };
            }

            var changedMask = new bool[expected];
            var changedCount = 0;
            double totalDiff = 0;
            var minX = _gridCols;
            var minY = _gridRows;
            var maxX = -1;
            var maxY = -1;

            for (var gy = 0; gy < _gridRows; gy++)
            {
                for (var gx = 0; gx < _gridCols; gx++)
                {
                    var idx = gy * _gridCols + gx;
                    var diff = Math.Abs(gridLuma[idx] - _previousLuma[idx]);
                    totalDiff += diff;
                    if (diff >= _pixelDiffThreshold)
                    {
                        changedMask[idx] = true;
                        changedCount++;
                        if (gx < minX) minX = gx;
                        if (gy < minY) minY = gy;
                        if (gx > maxX) maxX = gx;
                        if (gy > maxY) maxY = gy;
                    }
                }
            }

            Array.Copy(gridLuma, _previousLuma, expected);
            _previousFingerprint = fingerprint;

            var cellChangeRatio = changedCount / (double)expected;
            var screenChanged = cellChangeRatio >= _frameChangedThreshold;
            var regions = screenChanged
                ? ExtractRegions(changedMask, screenWidth, screenHeight)
                : [];
            var primaryRegion = regions.Count > 0 ? regions[0] : (ScreenRect?)null;

            _recentRatios.Enqueue(cellChangeRatio);
            _recentPrimaryRegions.Enqueue(primaryRegion);
            while (_recentRatios.Count > 6) _recentRatios.Dequeue();
            while (_recentPrimaryRegions.Count > 6) _recentPrimaryRegions.Dequeue();

            if (screenChanged)
            {
                _unchangedFrames = 0;
                _lastChangeUtc = now;
            }
            else
            {
                _unchangedFrames++;
            }

            var idleMs = (long)Math.Max(0, (now - _lastChangeUtc).TotalMilliseconds);
            var isSettled = !screenChanged && idleMs >= (long)_settleDuration.TotalMilliseconds;
            var (state, spinner, summary) = ClassifyActivity(
                screenChanged,
                isSettled,
                cellChangeRatio,
                totalDiff / expected,
                primaryRegion,
                screenWidth,
                screenHeight,
                regions.Count);

            if (screenChanged || state == ObservationActivityState.Settled && _unchangedFrames == 1)
            {
                AppendEvent(new TemporalEvent
                {
                    TimestampUtc = now,
                    State = state,
                    ChangeRatio = Math.Round(cellChangeRatio, 4),
                    Summary = summary,
                    Region = primaryRegion
                });
            }

            return new FrameDiffResult
            {
                Fingerprint = fingerprint,
                ScreenChanged = screenChanged,
                ChangeRatio = Math.Round(cellChangeRatio, 4),
                ChangedRegions = regions,
                ActivityState = state,
                SpinnerDetected = spinner,
                IsSettled = isSettled,
                IdleDurationMs = idleMs,
                ConsecutiveUnchangedFrames = _unchangedFrames,
                DeltaSummary = summary
            };
        }
    }

    public FrameDiffResult RecordFailure(string error, DateTimeOffset? timestampUtc = null)
    {
        var now = timestampUtc ?? DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var summary = string.IsNullOrWhiteSpace(error) ? "Frame capture failed." : error;
            AppendEvent(new TemporalEvent
            {
                TimestampUtc = now,
                State = ObservationActivityState.CaptureFailed,
                ChangeRatio = 0,
                Summary = summary
            });

            return new FrameDiffResult
            {
                Fingerprint = _previousFingerprint,
                ScreenChanged = false,
                ChangeRatio = 0,
                ChangedRegions = [],
                ActivityState = ObservationActivityState.CaptureFailed,
                SpinnerDetected = false,
                IsSettled = false,
                IdleDurationMs = (long)Math.Max(0, (now - _lastChangeUtc).TotalMilliseconds),
                ConsecutiveUnchangedFrames = _unchangedFrames,
                DeltaSummary = summary
            };
        }
    }

    public IReadOnlyList<TemporalEvent> GetRecentEvents(int maxCount = 50)
    {
        lock (_gate)
        {
            var limit = Math.Clamp(maxCount, 1, _maxEvents);
            return _events.TakeLast(limit).ToList();
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            if (_previousLuma is not null)
            {
                Array.Clear(_previousLuma);
            }

            _previousLuma = null;
            _previousFingerprint = string.Empty;
            _hasBaseline = false;
            _unchangedFrames = 0;
            _recentRatios.Clear();
            _recentPrimaryRegions.Clear();
            _events.Clear();
            _lastChangeUtc = DateTimeOffset.UtcNow;
        }
    }

    private (ObservationActivityState State, bool Spinner, string Summary) ClassifyActivity(
        bool screenChanged,
        bool isSettled,
        double changeRatio,
        double avgDelta,
        ScreenRect? primary,
        int width,
        int height,
        int regionCount)
    {
        if (!screenChanged)
        {
            return isSettled
                ? (ObservationActivityState.Settled, false, "Screen settled with no meaningful changes.")
                : (ObservationActivityState.Idle, false, $"Quiet ({_unchangedFrames} unchanged frames).");
        }

        if (primary is ScreenRect r)
        {
            var nearCorner = (r.X > width * 0.6 && r.Y > height * 0.65) || (r.X > width * 0.65 && r.Y < height * 0.2);
            var isSmallRepeated = _recentRatios.Count >= 3 && _recentRatios.TakeLast(3).All(x => x > 0.005 && x < 0.08);
            var isCentered = r.CenterX > width * 0.2 && r.CenterX < width * 0.8 && r.CenterY > height * 0.15 && r.CenterY < height * 0.85;
            var isWideThin = r.Width > width * 0.2 && r.Height < height * 0.18 && r.Width > r.Height * 3;

            if (changeRatio >= 0.18 && isCentered && regionCount >= 1)
            {
                return (ObservationActivityState.DialogOpened, false, $"Large centered change ({changeRatio:P0}); possible dialog or page transition.");
            }

            if (changeRatio < 0.16 && nearCorner)
            {
                return (ObservationActivityState.ToastAppeared, false, $"Corner notification/toast changed ({changeRatio:P1}).");
            }

            if (isWideThin && isSmallRepeated)
            {
                return (ObservationActivityState.ProgressBar, false, $"Horizontal progress-bar activity ({changeRatio:P1}).");
            }

            if (isSmallRepeated && r.Width <= width * 0.25 && r.Height <= height * 0.3 && RegionsOverlap(_recentPrimaryRegions))
            {
                return (ObservationActivityState.Spinner, true, $"Repeated localized activity ({changeRatio:P1}); possible spinner or loading indicator.");
            }
        }

        return (ObservationActivityState.Animating, false, $"Active UI change ({changeRatio:P1}, avg delta {avgDelta:F1}).");
    }

    private static bool RegionsOverlap(Queue<ScreenRect?> regions)
    {
        var nonNull = regions.Where(r => r.HasValue).Select(r => r!.Value).TakeLast(3).ToList();
        if (nonNull.Count < 3)
        {
            return false;
        }

        var a = nonNull[0];
        foreach (var b in nonNull.Skip(1))
        {
            var overlaps = a.X < b.X + b.Width && a.X + a.Width > b.X &&
                           a.Y < b.Y + b.Height && a.Y + a.Height > b.Y;
            if (!overlaps)
            {
                return false;
            }
        }

        return true;
    }

    private List<ScreenRect> ExtractRegions(bool[] mask, int screenWidth, int screenHeight)
    {
        var visited = new bool[mask.Length];
        var cellW = screenWidth / (double)_gridCols;
        var cellH = screenHeight / (double)_gridRows;
        var regions = new List<ScreenRect>();
        var queue = new Queue<(int X, int Y)>();

        for (var gy = 0; gy < _gridRows; gy++)
        {
            for (var gx = 0; gx < _gridCols; gx++)
            {
                var start = gy * _gridCols + gx;
                if (!mask[start] || visited[start])
                {
                    continue;
                }

                int minX = gx, maxX = gx, minY = gy, maxY = gy;
                visited[start] = true;
                queue.Enqueue((gx, gy));

                while (queue.Count > 0)
                {
                    var (cx, cy) = queue.Dequeue();
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;

                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var nx = cx + dx;
                            var ny = cy + dy;
                            if (nx < 0 || nx >= _gridCols || ny < 0 || ny >= _gridRows)
                            {
                                continue;
                            }

                            var nIdx = ny * _gridCols + nx;
                            if (mask[nIdx] && !visited[nIdx])
                            {
                                visited[nIdx] = true;
                                queue.Enqueue((nx, ny));
                            }
                        }
                    }
                }

                var rx = (int)Math.Floor(minX * cellW);
                var ry = (int)Math.Floor(minY * cellH);
                var rw = Math.Min(screenWidth - rx, (int)Math.Ceiling((maxX - minX + 1) * cellW));
                var rh = Math.Min(screenHeight - ry, (int)Math.Ceiling((maxY - minY + 1) * cellH));
                regions.Add(new ScreenRect(rx, ry, Math.Max(1, rw), Math.Max(1, rh)));
            }
        }

        return regions.OrderByDescending(r => r.Area).Take(8).ToList();
    }

    private void AppendEvent(TemporalEvent evt)
    {
        _events.Enqueue(evt);
        while (_events.Count > _maxEvents)
        {
            _events.Dequeue();
        }
    }
}
