using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;
using DesktopAgent.Core.Permissions;

namespace DesktopAgent.Core.Execution;

public sealed class FileOperations : IFileOperations
{
    private readonly IPermissionService _permissions;

    public FileOperations(IPermissionService permissions)
    {
        _permissions = permissions;
    }

    public ToolResult CreateDirectory(string path)
    {
        if (!Allow(path, out var full, out var error))
        {
            return error;
        }

        Directory.CreateDirectory(full);
        return Directory.Exists(full)
            ? ToolResult.Ok($"Created directory {full}.", Json(new { path = full }), verified: true)
            : ToolResult.Fail("Directory was not created.");
    }

    public ToolResult ListDirectory(string path)
    {
        if (!Allow(path, out var full, out var error))
        {
            return error;
        }

        if (!Directory.Exists(full))
        {
            return ToolResult.Fail($"Directory not found: {full}");
        }

        var entries = Directory.EnumerateFileSystemEntries(full)
            .Take(200)
            .Select(p => new
            {
                name = Path.GetFileName(p),
                path = p,
                directory = Directory.Exists(p),
                size = File.Exists(p) ? new FileInfo(p).Length : 0,
                modifiedUtc = Directory.Exists(p) ? Directory.GetLastWriteTimeUtc(p) : File.GetLastWriteTimeUtc(p)
            })
            .ToList();
        return ToolResult.Ok($"Listed {entries.Count} items in {full}.", Json(entries), verified: true);
    }

    public ToolResult ReadTextFile(string path, int maxChars)
    {
        if (!Allow(path, out var full, out var error))
        {
            return error;
        }

        if (!File.Exists(full))
        {
            return ToolResult.Fail($"File not found: {full}");
        }

        maxChars = Math.Clamp(maxChars <= 0 ? 8000 : maxChars, 256, 20000);
        using var stream = File.OpenRead(full);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[maxChars];
        var read = reader.Read(buffer, 0, buffer.Length);
        var text = new string(buffer, 0, read);
        return ToolResult.Ok($"Read {read} characters from {full}.", Json(new { path = full, text, truncated = !reader.EndOfStream }), verified: true);
    }

    public ToolResult MoveFile(string source, string destination)
    {
        if (!Allow(source, out var src, out var error) || !Allow(destination, out var dst, out error))
        {
            return error;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        File.Move(src, dst, overwrite: false);
        return File.Exists(dst) && !File.Exists(src)
            ? ToolResult.Ok($"Moved file to {dst}.", Json(new { source = src, destination = dst }), verified: true)
            : ToolResult.Fail("Move could not be verified.");
    }

    public ToolResult CopyFile(string source, string destination)
    {
        if (!Allow(source, out var src, out var error) || !Allow(destination, out var dst, out error))
        {
            return error;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        File.Copy(src, dst, overwrite: false);
        return File.Exists(dst)
            ? ToolResult.Ok($"Copied file to {dst}.", Json(new { source = src, destination = dst }), verified: true)
            : ToolResult.Fail("Copy could not be verified.");
    }

    public ToolResult RenameFile(string path, string newName)
    {
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || newName.Contains(Path.DirectorySeparatorChar) || newName.Contains(Path.AltDirectorySeparatorChar))
        {
            return ToolResult.Fail("New name must be a file name, not a path.");
        }

        if (!Allow(path, out var full, out var error))
        {
            return error;
        }

        var destination = Path.Combine(Path.GetDirectoryName(full)!, newName);
        if (!Allow(destination, out destination, out error))
        {
            return error;
        }

        File.Move(full, destination);
        return File.Exists(destination)
            ? ToolResult.Ok($"Renamed to {destination}.", Json(new { path = destination }), verified: true)
            : ToolResult.Fail("Rename could not be verified.");
    }

    public ToolResult SearchFiles(string directory, string pattern, int maxResults)
    {
        if (!Allow(directory, out var full, out var error))
        {
            return error;
        }

        if (!Directory.Exists(full))
        {
            return ToolResult.Fail($"Directory not found: {full}");
        }

        maxResults = Math.Clamp(maxResults <= 0 ? 50 : maxResults, 1, 200);
        var matches = Directory.EnumerateFiles(full, pattern, SearchOption.AllDirectories)
            .Take(maxResults)
            .ToList();
        return ToolResult.Ok($"Found {matches.Count} files matching {pattern}.", Json(matches), verified: true);
    }

    public ToolResult VerifyFileExists(string path)
    {
        if (!Allow(path, out var full, out var error))
        {
            return error;
        }

        var exists = File.Exists(full) || Directory.Exists(full);
        return exists
            ? ToolResult.Ok($"Verified existence of {full}.", Json(new { path = full, exists = true }), verified: true)
            : ToolResult.Fail($"Path does not exist: {full}");
    }

    public ToolResult DeleteFile(string path)
    {
        if (!Allow(path, out var full, out var error))
        {
            return error;
        }

        if (!File.Exists(full))
        {
            return ToolResult.Fail($"File not found: {full}");
        }

        File.Delete(full);
        return !File.Exists(full)
            ? ToolResult.Ok($"Deleted {full}.", Json(new { path = full }), verified: true)
            : ToolResult.Fail("Delete could not be verified.");
    }

    public ToolResult FindDuplicateFiles(string directory, int maxResults)
    {
        if (!Allow(directory, out var full, out var error))
        {
            return error;
        }

        if (!Directory.Exists(full))
        {
            return ToolResult.Fail($"Directory not found: {full}");
        }

        maxResults = Math.Clamp(maxResults <= 0 ? 20 : maxResults, 1, 50);
        var groups = Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
            .Select(p => new FileInfo(p))
            .Where(f => f.Length > 0)
            .GroupBy(f => f.Length)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.GroupBy(f => HashFile(f.FullName)))
            .Where(g => g.Count() > 1)
            .Take(maxResults)
            .Select(g => g.Select(f => f.FullName).ToList())
            .ToList();

        return ToolResult.Ok($"Found {groups.Count} duplicate groups. Nothing was deleted.", Json(groups), verified: true);
    }

    private bool Allow(string path, out string full, out ToolResult error)
    {
        full = string.Empty;
        error = ToolResult.Fail("Path rejected.");
        if (!_permissions.IsPathAllowed(path, out var reason))
        {
            error = ToolResult.Fail(reason);
            return false;
        }

        full = PathGuard.Canonicalize(path);
        return true;
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash);
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
