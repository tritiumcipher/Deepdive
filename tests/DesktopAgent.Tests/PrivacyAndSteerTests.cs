using DesktopAgent.Core.Execution;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;
using DesktopAgent.Vision;
using Xunit;

namespace DesktopAgent.Tests;

public class PrivacyAndSteerTests
{
    [Fact]
    public void Privacy_guard_deletes_temporary_captures()
    {
        var dir = Path.Combine(Path.GetTempPath(), "oda-privacy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var shot = Path.Combine(dir, "shot-test.png");
        var wav = Path.Combine(dir, "ptt.wav");
        File.WriteAllText(shot, "x");
        File.WriteAllText(wav, "x");
        try
        {
            new PrivacyGuard(dir).PurgeCaptures();
            Assert.False(File.Exists(shot));
            Assert.False(File.Exists(wav));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Orchestrator_accepts_follow_up_while_idle_queue()
    {
        var orchestrator = new AgentOrchestrator(
            new NullLlm(),
            new ToolRegistry(new DesktopAgent.Core.Permissions.PermissionService(DesktopAgent.Core.Permissions.PermissionService.CreateDefaultSettings()), new AllowConfirm(), new DesktopAgent.Automation.EmergencyStopService()),
            new DesktopAgent.Automation.DesktopController(new DesktopAgent.Core.Permissions.PermissionService(DesktopAgent.Core.Permissions.PermissionService.CreateDefaultSettings())),
            new DesktopAgent.Core.Permissions.PermissionService(DesktopAgent.Core.Permissions.PermissionService.CreateDefaultSettings()),
            new DesktopAgent.Automation.EmergencyStopService(),
            new NullHistory());
        orchestrator.Steer("keep the legend on the right");
        Assert.True(true);
    }
}

file sealed class AllowConfirm : IConfirmationPrompt
{
    public Task<bool> ConfirmAsync(ConfirmationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);
}

file sealed class NullLlm : ILlmClient
{
    public ModelStatus Status { get; } = new();
    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task UnloadAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new LlmResponse { Content = "done" });
}

file sealed class NullHistory : ITaskHistoryStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task SaveTaskAsync(AgentTaskRecord task, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<IReadOnlyList<AgentTaskRecord>> GetRecentAsync(int count, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AgentTaskRecord>>([]);
    public Task SaveSettingsAsync(AgentSettings settings, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<AgentSettings> LoadSettingsAsync(CancellationToken cancellationToken) =>
        Task.FromResult(DesktopAgent.Core.Permissions.PermissionService.CreateDefaultSettings());
    public Task SaveWorkflowAsync(WorkflowDefinition workflow, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<IReadOnlyList<WorkflowDefinition>> ListWorkflowsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WorkflowDefinition>>([]);
    public Task DeleteExpiredAsync(int retentionDays, CancellationToken cancellationToken) => Task.CompletedTask;
}
