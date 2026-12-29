namespace DesktopAgent.Core.Permissions;

public static class PathGuard
{
    public static string Canonicalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path is required.", nameof(path));
        }

        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        return Path.GetFullPath(expanded);
    }

    public static bool IsUnderRoot(string fullPath, string root)
    {
        var path = Canonicalize(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        var rootFull = Canonicalize(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
        return path.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasTraversal(string path) =>
        path.Contains("..", StringComparison.Ordinal);
}
