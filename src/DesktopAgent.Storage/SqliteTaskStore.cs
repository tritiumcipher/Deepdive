using System.Text.Json;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;
using DesktopAgent.Core.Permissions;
using Microsoft.Data.Sqlite;

namespace DesktopAgent.Storage;

public sealed class SqliteTaskStore : ITaskHistoryStore
{
    private readonly string _databasePath;

    public SqliteTaskStore(string databasePath)
    {
        _databasePath = databasePath;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var sql =
            """
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS tasks (
                id TEXT PRIMARY KEY,
                prompt TEXT NOT NULL,
                state TEXT NOT NULL,
                created_utc TEXT NOT NULL,
                completed_utc TEXT,
                report TEXT
            );
            CREATE TABLE IF NOT EXISTS task_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                task_id TEXT NOT NULL,
                ts_utc TEXT NOT NULL,
                kind TEXT NOT NULL,
                message TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS workflows (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                definition TEXT NOT NULL
            );
            """;
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveTaskAsync(AgentTaskRecord task, CancellationToken cancellationToken)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var upsert = connection.CreateCommand())
        {
            upsert.Transaction = (SqliteTransaction)tx;
            upsert.CommandText =
                """
                INSERT INTO tasks(id, prompt, state, created_utc, completed_utc, report)
                VALUES ($id, $prompt, $state, $created, $completed, $report)
                ON CONFLICT(id) DO UPDATE SET state=$state, completed_utc=$completed, report=$report;
                """;
            upsert.Parameters.AddWithValue("$id", task.Id);
            upsert.Parameters.AddWithValue("$prompt", task.Prompt);
            upsert.Parameters.AddWithValue("$state", task.State.ToString());
            upsert.Parameters.AddWithValue("$created", task.CreatedUtc.ToString("O"));
            upsert.Parameters.AddWithValue("$completed", (object?)task.CompletedUtc?.ToString("O") ?? DBNull.Value);
            upsert.Parameters.AddWithValue("$report", task.Report);
            await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var clear = connection.CreateCommand())
        {
            clear.Transaction = (SqliteTransaction)tx;
            clear.CommandText = "DELETE FROM task_events WHERE task_id=$id;";
            clear.Parameters.AddWithValue("$id", task.Id);
            await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var evt in task.Events)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)tx;
            insert.CommandText = "INSERT INTO task_events(task_id, ts_utc, kind, message) VALUES ($id, $ts, $kind, $message);";
            insert.Parameters.AddWithValue("$id", task.Id);
            insert.Parameters.AddWithValue("$ts", evt.TimestampUtc.ToString("O"));
            insert.Parameters.AddWithValue("$kind", evt.Kind);
            insert.Parameters.AddWithValue("$message", evt.Message);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AgentTaskRecord>> GetRecentAsync(int count, CancellationToken cancellationToken)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, prompt, state, created_utc, completed_utc, report FROM tasks ORDER BY created_utc DESC LIMIT $count;";
        command.Parameters.AddWithValue("$count", Math.Clamp(count, 1, 100));
        var results = new List<AgentTaskRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new AgentTaskRecord
            {
                Id = reader.GetString(0),
                Prompt = reader.GetString(1),
                State = Enum.Parse<TaskRunState>(reader.GetString(2)),
                CreatedUtc = DateTimeOffset.Parse(reader.GetString(3)),
                CompletedUtc = reader.IsDBNull(4) ? null : DateTimeOffset.Parse(reader.GetString(4)),
                Report = reader.IsDBNull(5) ? string.Empty : reader.GetString(5)
            });
        }

        return results;
    }

    public async Task SaveSettingsAsync(AgentSettings settings, CancellationToken cancellationToken)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO settings(key, value) VALUES ('app', $value) ON CONFLICT(key) DO UPDATE SET value=$value;";
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(settings));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AgentSettings> LoadSettingsAsync(CancellationToken cancellationToken)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM settings WHERE key='app';";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        if (string.IsNullOrWhiteSpace(value))
        {
            return PermissionService.CreateDefaultSettings();
        }

        return JsonSerializer.Deserialize<AgentSettings>(value) ?? PermissionService.CreateDefaultSettings();
    }

    public async Task SaveWorkflowAsync(WorkflowDefinition workflow, CancellationToken cancellationToken)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO workflows(id, name, definition) VALUES ($id, $name, $definition) ON CONFLICT(id) DO UPDATE SET name=$name, definition=$definition;";
        command.Parameters.AddWithValue("$id", workflow.Id);
        command.Parameters.AddWithValue("$name", workflow.Name);
        command.Parameters.AddWithValue("$definition", JsonSerializer.Serialize(workflow));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WorkflowDefinition>> ListWorkflowsAsync(CancellationToken cancellationToken)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT definition FROM workflows ORDER BY name;";
        var results = new List<WorkflowDefinition>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var workflow = JsonSerializer.Deserialize<WorkflowDefinition>(reader.GetString(0));
            if (workflow is not null)
            {
                results.Add(workflow);
            }
        }

        return results;
    }

    public async Task DeleteExpiredAsync(int retentionDays, CancellationToken cancellationToken)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, retentionDays)).ToString("O");
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            DELETE FROM task_events WHERE task_id IN (SELECT id FROM tasks WHERE created_utc < $cutoff);
            DELETE FROM tasks WHERE created_utc < $cutoff;
            """;
        command.Parameters.AddWithValue("$cutoff", cutoff);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private SqliteConnection Open() => new($"Data Source={_databasePath}");
}
