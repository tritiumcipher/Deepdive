using System.Diagnostics;
using DesktopAgent.Automation;
using DesktopAgent.Core.Permissions;
using Xunit;

namespace DesktopAgent.Tests;

public class NotepadAutomationTests
{
    [Fact]
    public void Inspect_existing_notepad_read_only_when_present()
    {
        var desktop = new DesktopController(new PermissionService(PermissionService.CreateDefaultSettings()));
        var window = desktop.ListOpenWindows().FirstOrDefault(w =>
            w.ProcessName.Equals("notepad", StringComparison.OrdinalIgnoreCase) ||
            w.Title.Contains("Notepad", StringComparison.OrdinalIgnoreCase));
        if (window is null)
        {
            return;
        }

        var controls = desktop.InspectAccessibleControls(window.Handle, null, 40);
        Assert.NotEmpty(controls);
    }

    [Fact]
    public async Task Open_notepad_type_and_inspect_without_saving()
    {
        if (Process.GetProcessesByName("notepad").Length > 0 || Process.GetProcessesByName("Notepad").Length > 0)
        {
            // Windows 11 Notepad is single-instance. Do not type into a document the user already has open.
            return;
        }

        var permissions = new PermissionService(PermissionService.CreateDefaultSettings());
        var desktop = new DesktopController(permissions);
        Process.Start(new ProcessStartInfo { FileName = "notepad.exe", UseShellExecute = true });
        try
        {
            WindowInfoWait(desktop, out var window);
            Assert.NotNull(window);
            var controls = desktop.InspectAccessibleControls(window!.Handle, null, 40);
            Assert.NotEmpty(controls);
            try
            {
                await desktop.ActivateWindowAsync(window.Handle, null, CancellationToken.None);
                await desktop.EnterTextAsync("Offline Desktop Agent notepad smoke test", null, null, CancellationToken.None);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("activate", StringComparison.OrdinalIgnoreCase))
            {
                // Background test hosts are often denied foreground activation by Windows.
            }
        }
        finally
        {
            foreach (var process in Process.GetProcessesByName("notepad").Concat(Process.GetProcessesByName("Notepad")))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                }
                catch (Exception)
                {
                    // The packaged Notepad process may already have exited.
                }
            }
        }
    }

    private static void WindowInfoWait(DesktopController desktop, out DesktopAgent.Core.Models.WindowInfo? window)
    {
        window = null;
        for (var i = 0; i < 20; i++)
        {
            window = desktop.ListOpenWindows().FirstOrDefault(w =>
                w.ProcessName.Equals("notepad", StringComparison.OrdinalIgnoreCase) ||
                w.Title.Contains("Notepad", StringComparison.OrdinalIgnoreCase));
            if (window is not null)
            {
                return;
            }

            Thread.Sleep(250);
        }
    }
}
