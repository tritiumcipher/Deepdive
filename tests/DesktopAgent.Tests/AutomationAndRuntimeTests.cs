using Xunit;
using DesktopAgent.AI.ToolCalling;
using DesktopAgent.Automation;
using DesktopAgent.Core.Execution;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;
using DesktopAgent.Core.Permissions;

namespace DesktopAgent.Tests;

public class AutomationTests
{
    [Fact]
    public void Window_enumerator_returns_visible_windows()
    {
        var desktop = new DesktopController(new PermissionService(PermissionService.CreateDefaultSettings()));
        var windows = desktop.ListOpenWindows();
        Assert.NotEmpty(windows);
        Assert.Contains(windows, w => !string.IsNullOrWhiteSpace(w.Title));
    }

    [Fact]
    public void Resource_monitor_reports_system_memory()
    {
        var monitor = new ResourceMonitor();
        var snapshot = monitor.Capture(modelLoaded: false, llamaProcessId: null);
        Assert.True(snapshot.SystemTotalBytes > 0);
        Assert.True(snapshot.AppWorkingSetBytes > 0);
        var hardware = monitor.DetectHardware();
        Assert.True(hardware.LogicalProcessors >= 1);
    }

    [Fact]
    public void Emergency_stop_cancels_token()
    {
        var stop = new EmergencyStopService();
        Assert.False(stop.IsStopRequested);
        stop.RequestStop("test");
        Assert.True(stop.IsStopRequested);
        Assert.True(stop.Token.IsCancellationRequested);
        stop.Reset();
        Assert.False(stop.IsStopRequested);
    }
}

public class ToolCallingTests
{
    [Fact]
    public void Native_gemma_tool_call_is_parsed()
    {
        var parsed = ToolCallParser.ParseNative("<|tool_call>call:create_directory{path:<|\"|>C:\\Temp\\Reports<|\"|>}<tool_call|>");
        Assert.Single(parsed);
        Assert.Equal("create_directory", parsed[0].Name);
        Assert.Equal(@"C:\Temp\Reports", parsed[0].Arguments["path"]);
    }

    [Fact]
    public async Task Unknown_tool_is_rejected()
    {
        var permissions = new PermissionService(PermissionService.CreateDefaultSettings());
        var registry = new ToolRegistry(permissions, new DenyAllConfirmations(), new EmergencyStopService());
        var result = await registry.ExecuteAsync(new ToolCall { Name = "not_a_tool" }, CancellationToken.None);
        Assert.False(result.Success);
    }

    [Fact]
    public async Task Missing_required_argument_is_rejected()
    {
        var permissions = new PermissionService(PermissionService.CreateDefaultSettings());
        var stop = new EmergencyStopService();
        var registry = new ToolRegistry(permissions, new DenyAllConfirmations(), stop);
        registry.Register(new DelegateTool(ToolCatalog.All.First(t => t.Name == "create_directory"), (_, _) => Task.FromResult(ToolResult.Ok("no"))));
        var result = await registry.ExecuteAsync(new ToolCall { Name = "create_directory" }, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("Missing required argument", result.Error);
    }

    [Fact]
    public async Task Delete_is_blocked_when_user_denies()
    {
        var permissions = new PermissionService(PermissionService.CreateDefaultSettings());
        var registry = new ToolRegistry(permissions, new DenyAllConfirmations(), new EmergencyStopService());
        registry.Register(new DelegateTool(ToolCatalog.All.First(t => t.Name == "delete_file"), (_, _) => Task.FromResult(ToolResult.Ok("deleted"))));
        var result = await registry.ExecuteAsync(new ToolCall
        {
            Name = "delete_file",
            Arguments = new Dictionary<string, string> { ["path"] = "x.txt" }
        }, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("denied", result.Error, StringComparison.OrdinalIgnoreCase);
    }
}

file sealed class DenyAllConfirmations : IConfirmationPrompt
{
    public Task<bool> ConfirmAsync(ConfirmationRequest request, CancellationToken cancellationToken) => Task.FromResult(false);
}
