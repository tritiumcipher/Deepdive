using Xunit;
using DesktopAgent.Core.Execution;
using DesktopAgent.Core.Models;
using DesktopAgent.Core.Permissions;

namespace DesktopAgent.Tests;

public class PermissionAndPathTests
{
    [Fact]
    public void Canonicalize_rejects_empty_path()
    {
        Assert.Throws<ArgumentException>(() => PathGuard.Canonicalize(" "));
    }

    [Fact]
    public void Path_outside_allowlist_is_rejected()
    {
        var settings = PermissionService.CreateDefaultSettings();
        settings.AllowedDirectories = [Path.Combine(Path.GetTempPath(), "oda-allow")];
        Directory.CreateDirectory(settings.AllowedDirectories[0]);
        var permissions = new PermissionService(settings);

        Assert.False(permissions.IsPathAllowed(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"), out _));
        Assert.True(permissions.IsPathAllowed(Path.Combine(settings.AllowedDirectories[0], "file.txt"), out _));
    }

    [Fact]
    public void Traversal_is_rejected()
    {
        var permissions = new PermissionService(PermissionService.CreateDefaultSettings());
        Assert.False(permissions.IsPathAllowed(@"C:\Users\Public\..\Windows\notepad.exe", out var reason));
        Assert.Contains("traversal", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Shell_tools_are_rejected()
    {
        var permissions = new PermissionService(PermissionService.CreateDefaultSettings());
        var result = permissions.ValidateToolCall(new ToolCall { Name = "run_powershell", Arguments = [] });
        Assert.False(result.Success);
    }

    [Fact]
    public void Delete_requires_confirmation()
    {
        var permissions = new PermissionService(PermissionService.CreateDefaultSettings());
        Assert.True(permissions.RequiresConfirmation("delete_file", new Dictionary<string, string> { ["path"] = "a.txt" }, out var request));
        Assert.NotNull(request);
    }

    [Fact]
    public void Send_requires_confirmation()
    {
        var permissions = new PermissionService(PermissionService.CreateDefaultSettings());
        Assert.True(permissions.RequiresConfirmation(
            "press_key",
            new Dictionary<string, string> { ["key"] = "ENTER", ["context"] = "send message" },
            out var request));
        Assert.NotNull(request);
    }
}

public class FileOperationTests
{
    [Fact]
    public void Create_list_and_verify_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), "oda-files-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = PermissionService.CreateDefaultSettings();
            settings.AllowedDirectories = [root];
            settings.RestrictedDirectories = [];
            var files = new FileOperations(new PermissionService(settings));
            var created = files.CreateDirectory(Path.Combine(root, "Client Reports"));
            Assert.True(created.Success);
            Assert.True(created.Verified);
            var listed = files.ListDirectory(root);
            Assert.True(listed.Success);
            Assert.Contains("Client Reports", listed.DetailJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Duplicate_finder_does_not_delete()
    {
        var root = Path.Combine(Path.GetTempPath(), "oda-dup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "a.txt"), "same");
            File.WriteAllText(Path.Combine(root, "b.txt"), "same");
            var settings = PermissionService.CreateDefaultSettings();
            settings.AllowedDirectories = [root];
            settings.RestrictedDirectories = [];
            var files = new FileOperations(new PermissionService(settings));
            var result = files.FindDuplicateFiles(root, 10);
            Assert.True(result.Success);
            Assert.True(File.Exists(Path.Combine(root, "a.txt")));
            Assert.True(File.Exists(Path.Combine(root, "b.txt")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
