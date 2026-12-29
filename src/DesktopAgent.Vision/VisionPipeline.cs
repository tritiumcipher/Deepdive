using System.Text.Json;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;
using DesktopAgent.Vision.Capture;
using DesktopAgent.Vision.OCR;

namespace DesktopAgent.Vision;

public sealed class VisionPipeline : IVisionService
{
    private readonly IDesktopController _desktop;
    private readonly IPermissionService _permissions;
    private readonly ScreenCaptureService _capture = new();
    private readonly WindowsOcrService _ocr = new();
    private readonly string _screenshotDirectory;

    public VisionPipeline(IDesktopController desktop, IPermissionService permissions, string screenshotDirectory)
    {
        _desktop = desktop;
        _permissions = permissions;
        _screenshotDirectory = screenshotDirectory;
    }

    public Task<ToolResult> CaptureScreenshotAsync(bool activeWindowOnly, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = _permissions.Settings;
        _capture.Cleanup(_screenshotDirectory, TimeSpan.FromMinutes(Math.Max(1, settings.ScreenshotRetentionMinutes)));
        var image = _capture.Capture(_desktop.GetActiveWindow(), activeWindowOnly, settings.ScreenshotMaxWidth, settings.ScreenshotMaxHeight);
        var path = _capture.SaveTemporary(image, _screenshotDirectory);
        if (!_permissions.Settings.RetainCaptures)
        {
            // Keep the file only long enough for an immediate OCR or tool consumer, then callers purge it.
        }

        return Task.FromResult(ToolResult.Ok(
            $"Captured a {image.PixelWidth}x{image.PixelHeight} screenshot.",
            JsonSerializer.Serialize(new { path, width = image.PixelWidth, height = image.PixelHeight }),
            verified: true));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // Temporary capture cleanup is best-effort.
        }
    }

    public async Task<ToolResult> ExtractScreenTextAsync(bool activeWindowOnly, CancellationToken cancellationToken)
    {
        var capture = await CaptureScreenshotAsync(activeWindowOnly, cancellationToken).ConfigureAwait(false);
        if (!capture.Success)
        {
            return capture;
        }

        using var doc = JsonDocument.Parse(capture.DetailJson);
        var path = doc.RootElement.GetProperty("path").GetString() ?? string.Empty;
        try
        {
            var text = await _ocr.ExtractTextAsync(path, cancellationToken).ConfigureAwait(false);
            if (!_permissions.Settings.RetainCaptures)
            {
                TryDelete(path);
                path = string.Empty;
            }

            return ToolResult.Ok(
                string.IsNullOrWhiteSpace(text) ? "OCR completed and found no text." : "OCR extracted screen text.",
                JsonSerializer.Serialize(new { path, text }),
                verified: true);
        }
        catch (Exception ex)
        {
            if (!_permissions.Settings.RetainCaptures)
            {
                TryDelete(path);
            }

            return ToolResult.Fail("OCR failed: " + ex.Message);
        }
    }

    public Task<ToolResult> InterpretImageAsync(string imagePath, string question, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = _permissions.Settings;
        if (!settings.EnableVisionModel || string.IsNullOrWhiteSpace(settings.MmprojPath) || !File.Exists(settings.MmprojPath))
        {
            return Task.FromResult(ToolResult.Fail(
                "Gemma visual interpretation is not available. Use extract_screen_text or inspect_accessible_controls instead."));
        }

        return Task.FromResult(ToolResult.Fail(
            "The current llama.cpp session was started without the multimodal projector to conserve RAM. Enable vision in Balanced/Custom profile and reload the model."));
    }
}
