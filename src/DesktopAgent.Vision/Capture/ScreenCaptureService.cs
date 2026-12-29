using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopAgent.Automation.Win32;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Vision.Capture;

public sealed class ScreenCaptureService
{
    public BitmapSource Capture(WindowInfo? window, bool activeWindowOnly, int maxWidth, int maxHeight)
    {
        int x, y, width, height;
        if (activeWindowOnly && window is not null && window.Width > 0 && window.Height > 0)
        {
            x = window.X;
            y = window.Y;
            width = window.Width;
            height = window.Height;
        }
        else
        {
            x = 0;
            y = 0;
            width = (int)SystemParameters.PrimaryScreenWidth;
            height = (int)SystemParameters.PrimaryScreenHeight;
        }

        width = Math.Max(1, width);
        height = Math.Max(1, height);

        using var bitmap = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(width, height));
        }

        var handle = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return Downscale(source, maxWidth, maxHeight);
        }
        finally
        {
            DeleteObject(handle);
        }
    }

    public string SaveTemporary(BitmapSource image, string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"shot-{DateTime.UtcNow:yyyyMMddHHmmssfff}.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path ?? throw new InvalidOperationException("Screenshot path was not created.");
    }

    public void Cleanup(string directory, TimeSpan maxAge)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(directory, "shot-*.png"))
        {
            if (DateTime.UtcNow - File.GetCreationTimeUtc(file) > maxAge)
            {
                File.Delete(file);
            }
        }
    }

    private static BitmapSource Downscale(BitmapSource source, int maxWidth, int maxHeight)
    {
        var scale = Math.Min(1.0, Math.Min(maxWidth / (double)source.PixelWidth, maxHeight / (double)source.PixelHeight));
        if (scale >= 0.999)
        {
            return source;
        }

        var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        transformed.Freeze();
        return transformed;
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
