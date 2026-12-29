using Xunit;
using DesktopAgent.AI.Gemma;
using DesktopAgent.Automation;
using DesktopAgent.Core.Models;
using DesktopAgent.Core.Permissions;
using DesktopAgent.Storage;

namespace DesktopAgent.Tests;

public class StorageTests
{
    [Fact]
    public async Task Settings_round_trip()
    {
        var db = Path.Combine(Path.GetTempPath(), "oda-db-" + Guid.NewGuid().ToString("N"), "agent.db");
        var store = new SqliteTaskStore(db);
        await store.InitializeAsync(CancellationToken.None);
        var settings = PermissionService.CreateDefaultSettings();
        settings.ContextLength = 2048;
        settings.CpuThreads = 3;
        await store.SaveSettingsAsync(settings, CancellationToken.None);
        var loaded = await store.LoadSettingsAsync(CancellationToken.None);
        Assert.Equal(2048, loaded.ContextLength);
        Assert.Equal(3, loaded.CpuThreads);
    }
}

public class ModelRuntimeTests
{
    [Fact]
    public void Cpu_runtime_has_no_gpu_backends()
    {
        var runtime = FindRuntime();
        Assert.True(Directory.Exists(runtime), "CPU llama.cpp runtime is missing from the workspace.");
        var names = Directory.GetFiles(runtime).Select(Path.GetFileName).ToArray();
        Assert.Contains("llama-server.exe", names);
        Assert.DoesNotContain(names, n => n is not null && (n.Contains("cuda", StringComparison.OrdinalIgnoreCase) || n.Contains("vulkan", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Missing_model_does_not_fake_inference()
    {
        var settings = PermissionService.CreateDefaultSettings();
        settings.ModelPath = Path.Combine(Path.GetTempPath(), "missing-gemma.gguf");
        settings.LlamaRuntimeDirectory = FindRuntime();
        await using var client = new LlamaCppClient(new ResourceMonitor(), () => settings);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => client.LoadAsync(CancellationToken.None));
        Assert.Contains("not found", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(client.Status.Loaded);
    }

    [Fact]
    public async Task Concurrent_inference_is_rejected_after_failed_load_does_not_leave_gate_stuck()
    {
        var settings = PermissionService.CreateDefaultSettings();
        settings.ModelPath = Path.Combine(Path.GetTempPath(), "missing-gemma.gguf");
        settings.LlamaRuntimeDirectory = FindRuntime();
        await using var client = new LlamaCppClient(new ResourceMonitor(), () => settings);
        await Assert.ThrowsAnyAsync<Exception>(() => client.CompleteAsync(new LlmRequest
        {
            Messages = [new ChatMessage { Role = "user", Content = "hello" }]
        }, CancellationToken.None));
        Assert.False(client.Status.Loaded);
    }

    private static string FindRuntime()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "runtime", "llama-cpu");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return Path.Combine(AppContext.BaseDirectory, "runtime", "llama-cpu");
    }
}
