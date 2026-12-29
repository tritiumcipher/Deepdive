using System.Diagnostics;
using DesktopAgent.Automation.Win32;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Automation;

public sealed class ResourceMonitor : IResourceMonitor
{
    private DateTime _lastSampleUtc = DateTime.UtcNow;
    private TimeSpan _lastAppCpu = TimeSpan.Zero;
    private TimeSpan _lastLlamaCpu = TimeSpan.Zero;

    public HardwareProfile DetectHardware()
    {
        var total = GetMemory().ullTotalPhys;
        var recommended = total <= 10UL * 1024 * 1024 * 1024
            ? ResourceProfileKind.LowMemory
            : ResourceProfileKind.Balanced;
        return new HardwareProfile
        {
            LogicalProcessors = Environment.ProcessorCount,
            TotalRamBytes = (long)total,
            RecommendedProfile = recommended
        };
    }

    public ResourceProfileKind ResolveProfile(AgentSettings settings)
    {
        var snapshot = Capture(modelLoaded: false, llamaProcessId: null);
        if (snapshot.MemoryPressure)
        {
            return ResourceProfileKind.LowMemory;
        }

        if (settings.Profile == ResourceProfileKind.Custom)
        {
            return ResourceProfileKind.Custom;
        }

        if (settings.Profile == ResourceProfileKind.LowMemory)
        {
            return ResourceProfileKind.LowMemory;
        }

        return DetectHardware().RecommendedProfile == ResourceProfileKind.LowMemory
            ? ResourceProfileKind.LowMemory
            : settings.Profile;
    }

    public ResourceSnapshot Capture(bool modelLoaded, int? llamaProcessId)
    {
        var memory = GetMemory();
        using var app = Process.GetCurrentProcess();
        app.Refresh();
        var llama = TryGetProcess(llamaProcessId);
        llama?.Refresh();

        var now = DateTime.UtcNow;
        var elapsedMs = Math.Max(1, (now - _lastSampleUtc).TotalMilliseconds);
        var appCpu = app.TotalProcessorTime;
        var llamaCpu = llama?.TotalProcessorTime ?? TimeSpan.Zero;
        var appPercent = (appCpu - _lastAppCpu).TotalMilliseconds / elapsedMs / Environment.ProcessorCount * 100.0;
        var llamaPercent = (llamaCpu - _lastLlamaCpu).TotalMilliseconds / elapsedMs / Environment.ProcessorCount * 100.0;
        _lastSampleUtc = now;
        _lastAppCpu = appCpu;
        _lastLlamaCpu = llamaCpu;

        var appPrivateWs = app.WorkingSet64;
        var llamaWs = llama?.WorkingSet64 ?? 0;
        var llamaPrivate = llama?.PrivateMemorySize64 ?? 0;
        var available = (long)memory.ullAvailPhys;
        var total = (long)memory.ullTotalPhys;
        var pressure = memory.dwMemoryLoad >= 85 || available < 1500L * 1024 * 1024;

        var snapshot = new ResourceSnapshot
        {
            SystemTotalBytes = total,
            SystemAvailableBytes = available,
            SystemMemoryLoadPercent = memory.dwMemoryLoad,
            MemoryPressure = pressure,
            AppWorkingSetBytes = app.WorkingSet64,
            AppPrivateBytes = app.PrivateMemorySize64,
            AppPrivateWorkingSetBytes = appPrivateWs,
            LlamaWorkingSetBytes = llamaWs,
            LlamaPrivateBytes = llamaPrivate,
            CombinedWorkingSetBytes = app.WorkingSet64 + llamaWs,
            CombinedPrivateBytes = app.PrivateMemorySize64 + llamaPrivate,
            AppCpuPercent = Math.Clamp(appPercent, 0, 100),
            LlamaCpuPercent = Math.Clamp(llamaPercent, 0, 100),
            AppThreadCount = app.Threads.Count,
            LlamaThreadCount = llama?.Threads.Count ?? 0,
            ModelLoaded = modelLoaded
        };

        llama?.Dispose();
        return snapshot;
    }

    private static NativeMethods.MEMORYSTATUSEX GetMemory()
    {
        var status = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        NativeMethods.GlobalMemoryStatusEx(ref status);
        return status;
    }

    private static Process? TryGetProcess(int? pid)
    {
        if (pid is null or <= 0)
        {
            return null;
        }

        try
        {
            return Process.GetProcessById(pid.Value);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
