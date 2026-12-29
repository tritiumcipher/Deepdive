using DesktopAgent.Core.Models;

namespace DesktopAgent.Core.Execution;

/// <summary>
/// Maintains reversible local backups and a trash quarantine for mutating file operations
/// so users and the agent can inspect checkpoints, undo the last op, or restore deleted files.
/// </summary>
public sealed class FileCheckpointStore
{
    private readonly object _gate = new();
    private readonly string _rootDirectory;
    private readonly int _maxCheckpoints;
    private readonly List<FileCheckpoint> _checkpoints = [];

    public FileCheckpointStore(string? rootDirectory = null, int maxCheckpoints = 50)
    {
        _rootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
            ? Path.Combine(Path.GetTempPath(), "OfflineDesktopAgent-checkpoints")
            : rootDirectory;
        _maxCheckpoints = Math.Clamp(maxCheckpoints, 5, 500);
    }

    public string RootDirectory => _rootDirectory;

    public FileCheckpoint? CaptureFileBackup(string operation, string originalPath, string? targetPath = null, string note = "")
    {
        var existed = File.Exists(originalPath);
        string? backupPath = null;

        if (existed)
        {
            Directory.CreateDirectory(_rootDirectory);
            var id = Guid.NewGuid().ToString("N");
            var safeName = Path.GetFileName(originalPath);
            backupPath = Path.Combine(_rootDirectory, $"{id}-{safeName}.bak");
            File.Copy(originalPath, backupPath, overwrite: true);
        }

        var checkpoint = new FileCheckpoint
        {
            Operation = operation,
            OriginalPath = originalPath,
            TargetPath = targetPath,
            BackupPath = backupPath,
            ExistedBefore = existed,
            Note = note
        };

        Add(checkpoint);
        return checkpoint;
    }

    public FileCheckpoint MoveToTrash(string originalPath)
    {
        Directory.CreateDirectory(_rootDirectory);
        var id = Guid.NewGuid().ToString("N");
        var safeName = Path.GetFileName(originalPath);
        var backupPath = Path.Combine(_rootDirectory, $"{id}-{safeName}.trash");
        File.Move(originalPath, backupPath, overwrite: false);

        var checkpoint = new FileCheckpoint
        {
            Id = id,
            Operation = "trash_file",
            OriginalPath = originalPath,
            BackupPath = backupPath,
            ExistedBefore = true,
            Note = "Moved to local recoverable trash."
        };

        Add(checkpoint);
        return checkpoint;
    }

    public FileCheckpoint RecordMove(string source, string destination, string operation = "move_file")
    {
        var checkpoint = new FileCheckpoint
        {
            Operation = operation,
            OriginalPath = source,
            TargetPath = destination,
            ExistedBefore = true,
            Note = $"Moved from {source} to {destination}."
        };

        Add(checkpoint);
        return checkpoint;
    }

    public IReadOnlyList<FileCheckpoint> List(int maxResults = 20)
    {
        lock (_gate)
        {
            return _checkpoints
                .OrderByDescending(c => c.TimestampUtc)
                .Take(Math.Clamp(maxResults, 1, _maxCheckpoints))
                .ToList();
        }
    }

    public FileCheckpoint? GetLatestUnrestored()
    {
        lock (_gate)
        {
            return _checkpoints.LastOrDefault(c => !c.Restored);
        }
    }

    public FileCheckpoint? Find(string id)
    {
        lock (_gate)
        {
            return _checkpoints.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void MarkRestored(FileCheckpoint checkpoint)
    {
        lock (_gate)
        {
            checkpoint.Restored = true;
        }
    }

    private void Add(FileCheckpoint checkpoint)
    {
        lock (_gate)
        {
            _checkpoints.Add(checkpoint);
            while (_checkpoints.Count > _maxCheckpoints)
            {
                var oldest = _checkpoints[0];
                _checkpoints.RemoveAt(0);
                if (!string.IsNullOrWhiteSpace(oldest.BackupPath) && File.Exists(oldest.BackupPath))
                {
                    try
                    {
                        File.Delete(oldest.BackupPath);
                    }
                    catch (IOException)
                    {
                        // Ignore locked backup cleanup failure.
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // Ignore permission cleanup failure.
                    }
                }
            }
        }
    }
}
