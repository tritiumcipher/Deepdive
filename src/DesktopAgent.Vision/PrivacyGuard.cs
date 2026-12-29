using DesktopAgent.Core.Interfaces;

namespace DesktopAgent.Vision;

public sealed class PrivacyGuard : IPrivacyGuard
{
    private readonly string[] _directories;

    public PrivacyGuard(params string[] directories)
    {
        _directories = directories;
    }

    public void PurgeCaptures()
    {
        foreach (var directory in _directories)
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith("shot-", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(file);
                }
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
            // Capture cleanup is best-effort and never uploaded.
        }
    }
}
