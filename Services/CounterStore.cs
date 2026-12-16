using MedCounterRazor.Models;
using Microsoft.Data.Sqlite;

namespace MedCounterRazor.Services;

public sealed class CounterStore(IWebHostEnvironment environment)
{
    private readonly string _connectionString = BuildConnectionString(environment);

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS CountRuns (
                Id TEXT NOT NULL PRIMARY KEY,
                Target INTEGER NOT NULL CHECK (Target BETWEEN 1 AND 100000),
                StartedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                EndedAtUtc TEXT NULL,
                Category1 INTEGER NOT NULL DEFAULT 0,
                Category2 INTEGER NOT NULL DEFAULT 0,
                Category3 INTEGER NOT NULL DEFAULT 0,
                Category4 INTEGER NOT NULL DEFAULT 0,
                Category5 INTEGER NOT NULL DEFAULT 0,
                Category6 INTEGER NOT NULL DEFAULT 0,
                Category7 INTEGER NOT NULL DEFAULT 0,
                Category8 INTEGER NOT NULL DEFAULT 0,
                Category9 INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_CountRuns_StartedAtUtc ON CountRuns(StartedAtUtc DESC);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<CounterState> CreateRunAsync(int target, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var state = new CounterState
        {
            Id = Guid.NewGuid(),
            Target = target,
            StartedAtUtc = now,
            UpdatedAtUtc = now
        };

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await InsertRunAsync(connection, null, state, cancellationToken);
        return state;
    }

    public async Task<CounterState?> GetRunAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return await FindRunAsync(connection, null, id, cancellationToken);
    }

    public async Task<CounterState> IncrementAsync(Guid id, int category, CancellationToken cancellationToken = default)
    {
        if (category is < 0 or >= 9)
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            UPDATE CountRuns
            SET Category{category + 1} = Category{category + 1} + 1,
                UpdatedAtUtc = $updated
            WHERE Id = $id
              AND Category1 + Category2 + Category3 + Category4 + Category5 +
                  Category6 + Category7 + Category8 + Category9 < Target;
            """;
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        await command.ExecuteNonQueryAsync(cancellationToken);

        return await FindRunAsync(connection, null, id, cancellationToken)
            ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
    }

    public async Task<bool> TrySetTargetAsync(Guid id, int target, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE CountRuns
            SET Target = $target, UpdatedAtUtc = $updated
            WHERE Id = $id
              AND $target >= Category1 + Category2 + Category3 + Category4 + Category5 +
                             Category6 + Category7 + Category8 + Category9;
            """;
        command.Parameters.AddWithValue("$target", target);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<CounterState> ResetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();

        var previousRun = await FindRunAsync(connection, transaction, id, cancellationToken)
            ?? throw new InvalidOperationException("The active count run no longer exists in the database.");

        var now = DateTime.UtcNow;
        await using (var closeCommand = connection.CreateCommand())
        {
            closeCommand.Transaction = transaction;
            closeCommand.CommandText = "UPDATE CountRuns SET EndedAtUtc = $ended, UpdatedAtUtc = $ended WHERE Id = $id;";
            closeCommand.Parameters.AddWithValue("$ended", now.ToString("O"));
            closeCommand.Parameters.AddWithValue("$id", id.ToString("N"));
            await closeCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        var nextRun = new CounterState
        {
            Id = Guid.NewGuid(),
            Target = previousRun.Target,
            StartedAtUtc = now,
            UpdatedAtUtc = now
        };
        await InsertRunAsync(connection, transaction, nextRun, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return nextRun;
    }

    public async Task<IReadOnlyList<CounterState>> GetRecentRunsAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Target, StartedAtUtc, UpdatedAtUtc, EndedAtUtc,
                   Category1, Category2, Category3, Category4, Category5,
                   Category6, Category7, Category8, Category9
            FROM CountRuns
            ORDER BY StartedAtUtc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var runs = new List<CounterState>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            runs.Add(ReadRun(reader));
        }

        return runs;
    }

    private static async Task InsertRunAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        CounterState state,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO CountRuns (Id, Target, StartedAtUtc, UpdatedAtUtc)
            VALUES ($id, $target, $started, $updated);
            """;
        command.Parameters.AddWithValue("$id", state.Id.ToString("N"));
        command.Parameters.AddWithValue("$target", state.Target);
        command.Parameters.AddWithValue("$started", state.StartedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", state.UpdatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<CounterState?> FindRunAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT Id, Target, StartedAtUtc, UpdatedAtUtc, EndedAtUtc,
                   Category1, Category2, Category3, Category4, Category5,
                   Category6, Category7, Category8, Category9
            FROM CountRuns
            WHERE Id = $id;
            """;
        command.Parameters.AddWithValue("$id", id.ToString("N"));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadRun(reader) : null;
    }

    private static CounterState ReadRun(SqliteDataReader reader)
    {
        DateTime? endedAt = reader.IsDBNull(4)
            ? null
            : DateTime.Parse(reader.GetString(4), null, System.Globalization.DateTimeStyles.RoundtripKind);
        var state = new CounterState
        {
            Id = Guid.ParseExact(reader.GetString(0), "N"),
            Target = reader.GetInt32(1),
            StartedAtUtc = DateTime.Parse(reader.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind),
            UpdatedAtUtc = DateTime.Parse(reader.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind),
            EndedAtUtc = endedAt
        };

        for (var index = 0; index < state.Counts.Count; index++)
        {
            state.Counts[index] = reader.GetInt32(index + 5);
        }

        return state;
    }

    private static string BuildConnectionString(IWebHostEnvironment environment)
    {
        var directory = Path.Combine(environment.ContentRootPath, "App_Data");
        Directory.CreateDirectory(directory);
        return new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "medcounter.db"),
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 10
        }.ToString();
    }
}
