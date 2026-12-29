using System.Diagnostics;
using DesktopAgent.Core.Models;

namespace DesktopAgent.AI.LlamaRuntime;

public sealed class LlamaServerHost : IAsyncDisposable
{
    private Process? _process;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public int? ProcessId => _process is { HasExited: false } ? _process.Id : null;
    public int Port { get; private set; }
    public string Endpoint => Port == 0 ? string.Empty : $"http://127.0.0.1:{Port}";
    public bool IsRunning => _process is { HasExited: false };

    public async Task StartAsync(AgentSettings settings, ResourceProfileKind profile, CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);

        var runtimeDir = ResolveRuntime(settings);
        var serverPath = Path.Combine(runtimeDir, "llama-server.exe");
        if (!File.Exists(serverPath))
        {
            throw new FileNotFoundException("CPU llama-server.exe was not found.", serverPath);
        }

        if (string.IsNullOrWhiteSpace(settings.ModelPath) || !File.Exists(settings.ModelPath))
        {
            throw new FileNotFoundException("Gemma GGUF model file was not found. Install the offline model pack first.", settings.ModelPath);
        }

        var context = profile == ResourceProfileKind.LowMemory ? 2048 : Math.Clamp(settings.ContextLength, 1024, 4096);
        var threads = Math.Clamp(settings.CpuThreads <= 0 ? Math.Max(2, Environment.ProcessorCount / 2) : settings.CpuThreads, 1, Environment.ProcessorCount);
        var batch = Math.Clamp(settings.BatchSize <= 0 ? 128 : settings.BatchSize, 16, 128);
        Port = PortFinder.GetFreeLoopbackPort();

        var args = new List<string>
        {
            "-m", Quote(settings.ModelPath),
            "--host", "127.0.0.1",
            "--port", Port.ToString(),
            "-c", context.ToString(),
            "-b", batch.ToString(),
            "-ub", Math.Min(batch, 64).ToString(),
            "-t", threads.ToString(),
            "-ngl", "0",
            "-np", "1",
            "--cache-ram", "0",
            "--load-mode", "mmap",
            "--offline",
            "--jinja",
            "--no-webui",
            "--no-mmproj",
            "--reasoning", "on"
        };

        if (settings.EnableVisionModel &&
            profile != ResourceProfileKind.LowMemory &&
            !string.IsNullOrWhiteSpace(settings.MmprojPath) &&
            File.Exists(settings.MmprojPath))
        {
            args.Remove("--no-mmproj");
            args.Add("--mmproj");
            args.Add(Quote(settings.MmprojPath));
            args.Add("--no-mmproj-offload");
        }

        var start = new ProcessStartInfo
        {
            FileName = serverPath,
            Arguments = string.Join(' ', args),
            WorkingDirectory = runtimeDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["CUDA_VISIBLE_DEVICES"] = "";
        start.Environment["GGML_VK_DISABLE"] = "1";

        _process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start llama-server.");
        _ = Task.Run(() => DrainAsync(_process.StandardOutput), CancellationToken.None);
        _ = Task.Run(() => DrainAsync(_process.StandardError), CancellationToken.None);

        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_process.HasExited)
            {
                throw new InvalidOperationException($"llama-server exited during startup with code {_process.ExitCode}.");
            }

            try
            {
                using var response = await _http.GetAsync($"{Endpoint}/health", cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Server is still starting.
            }

            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }

        await StopAsync().ConfigureAwait(false);
        throw new TimeoutException("llama-server did not become ready on the loopback endpoint.");
    }

    public async Task StopAsync()
    {
        if (_process is null)
        {
            Port = 0;
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Process cleanup is best-effort after kill.
        }
        finally
        {
            _process.Dispose();
            _process = null;
            Port = 0;
        }
    }

    public HttpClient Http => _http;

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _http.Dispose();
    }

    private static string ResolveRuntime(AgentSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.LlamaRuntimeDirectory) && Directory.Exists(settings.LlamaRuntimeDirectory))
        {
            return settings.LlamaRuntimeDirectory;
        }

        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "runtime", "llama-cpu"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "runtime", "llama-cpu"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "runtime", "llama-cpu"))
        };
        return candidates.Select(Path.GetFullPath).FirstOrDefault(Directory.Exists)
               ?? throw new DirectoryNotFoundException("llama.cpp CPU runtime directory was not found.");
    }

    private static string Quote(string value) => $"\"{value}\"";

    private static async Task DrainAsync(StreamReader reader)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is not null)
            {
            }
        }
        catch (Exception)
        {
            // Process ended.
        }
    }
}
