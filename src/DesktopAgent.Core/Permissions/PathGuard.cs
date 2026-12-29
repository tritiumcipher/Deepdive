namespace DesktopAgent.Core.Permissions;

public static class PathGuard
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    public static string Canonicalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path is required.", nameof(path));
        }

        var trimmed = path.Trim().Trim('"');
        if (IsDeviceOrExtendedPath(trimmed))
        {
            throw new ArgumentException("Device or extended-length paths are not allowed.", nameof(path));
        }

        var expanded = Environment.ExpandEnvironmentVariables(trimmed);
        if (IsDeviceOrExtendedPath(expanded))
        {
            throw new ArgumentException("Device or extended-length paths are not allowed.", nameof(path));
        }

        if (HasAlternateDataStream(expanded))
        {
            throw new ArgumentException("Alternate data streams are not allowed.", nameof(path));
        }

        if (HasTraversal(expanded))
        {
            throw new ArgumentException("Path traversal is not allowed.", nameof(path));
        }

        return Path.GetFullPath(expanded);
    }

    public static bool IsUnderRoot(string fullPath, string root)
    {
        var path = Canonicalize(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        var rootFull = Canonicalize(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
        return path.StartsWith(rootFull, PathComparison);
    }

    public static bool EqualsPath(string a, string b) =>
        string.Equals(
            Canonicalize(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Canonicalize(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            PathComparison);

    public static bool HasTraversal(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment == "..")
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsDeviceOrExtendedPath(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
               path.StartsWith(@"\\.\", StringComparison.Ordinal) ||
               path.StartsWith("//?/", StringComparison.Ordinal) ||
               path.StartsWith("//./", StringComparison.Ordinal);
    }

    public static bool IsUncPath(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.StartsWith(@"\\", StringComparison.Ordinal) ||
               path.StartsWith("//", StringComparison.Ordinal);
    }

    public static bool HasAlternateDataStream(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        // On Windows, index 1 may be the drive-letter colon (e.g., C:\foo). Any other colon indicates an ADS.
        var startIndex = path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' ? 2 : 0;
        return path.IndexOf(':', startIndex) >= 0;
    }

    /// <summary>
    /// Walks existing ancestors of <paramref name="fullPath"/> and detects any symlink/junction/reparse point.
    /// When a link exists, returns its final resolved target if available.
    /// </summary>
    public static bool HasReparsePointInChain(string fullPath, out string? resolvedTarget)
    {
        resolvedTarget = null;
        var current = fullPath;
        while (!string.IsNullOrEmpty(current))
        {
            try
            {
                if (File.Exists(current) || Directory.Exists(current))
                {
                    var attrs = File.GetAttributes(current);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                    {
                        FileSystemInfo info = Directory.Exists(current)
                            ? new DirectoryInfo(current)
                            : new FileInfo(current);
                        var target = info.ResolveLinkTarget(returnFinalTarget: true);
                        if (target is not null)
                        {
                            var relative = Path.GetRelativePath(current, fullPath);
                            resolvedTarget = relative == "."
                                ? Path.GetFullPath(target.FullName)
                                : Path.GetFullPath(Path.Combine(target.FullName, relative));
                        }

                        return true;
                    }
                }
            }
            catch (IOException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }

        return false;
    }
}
