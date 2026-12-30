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
                PatientType TEXT NULL,
                CounterMode TEXT NOT NULL DEFAULT 'Custom',
                CategoryNames TEXT NULL,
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

        await using var schemaCommand = connection.CreateCommand();
        schemaCommand.CommandText = "PRAGMA table_info(CountRuns);";
        var hasPatientType = false;
        var hasCounterMode = false;
        var hasCategoryNames = false;
        await using (var reader = await schemaCommand.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                switch (reader.GetString(1))
                {
                    case "PatientType":
                        hasPatientType = true;
                        break;
                    case "CounterMode":
                        hasCounterMode = true;
                        break;
                    case "CategoryNames":
                        hasCategoryNames = true;
                        break;
                }
            }
        }

        if (!hasPatientType)
        {
            await using var patientTypeMigration = connection.CreateCommand();
            patientTypeMigration.CommandText = "ALTER TABLE CountRuns ADD COLUMN PatientType TEXT NULL;";
            await patientTypeMigration.ExecuteNonQueryAsync(cancellationToken);
        }

        if (!hasCounterMode)
        {
            await using var modeMigration = connection.CreateCommand();
            modeMigration.CommandText = "ALTER TABLE CountRuns ADD COLUMN CounterMode TEXT NOT NULL DEFAULT 'Custom';";
            await modeMigration.ExecuteNonQueryAsync(cancellationToken);
        }

        if (!hasCategoryNames)
        {
            await using var categoryNamesMigration = connection.CreateCommand();
            categoryNamesMigration.CommandText = "ALTER TABLE CountRuns ADD COLUMN CategoryNames TEXT NULL;";
            await categoryNamesMigration.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var migrateLegacyPatientRuns = connection.CreateCommand();
        migrateLegacyPatientRuns.CommandText = """
            UPDATE CountRuns
            SET CounterMode = 'BloodSmear',
                Target = CASE WHEN EndedAtUtc IS NULL THEN 100 ELSE Target END
            WHERE PatientType IS NOT NULL;
            """;
        await migrateLegacyPatientRuns.ExecuteNonQueryAsync(cancellationToken);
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
                  Category6 + Category7 + Category8 + Category9 < Target
              AND (CounterMode = 'Custom' OR (PatientType IS NOT NULL AND
                   Category1 + Category2 + Category3 + Category4 + Category5 +
                   Category6 + Category7 + Category8 + Category9 < 100));
            """;
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        await command.ExecuteNonQueryAsync(cancellationToken);

        return await FindRunAsync(connection, null, id, cancellationToken)
            ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
    }

    public async Task<bool> SetCounterModeAsync(Guid id, CounterMode mode, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE CountRuns
            SET CounterMode = $mode,
                PatientType = CASE WHEN CounterMode = $mode THEN PatientType ELSE NULL END,
                Target = CASE WHEN $mode = 'BloodSmear' THEN 100 ELSE Target END,
                UpdatedAtUtc = $updated
            WHERE Id = $id
              AND EndedAtUtc IS NULL
              AND (CounterMode = $mode OR Category1 + Category2 + Category3 + Category4 +
                   Category5 + Category6 + Category7 + Category8 + Category9 = 0);
            """;
        command.Parameters.AddWithValue("$mode", mode.ToString());
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<bool> SetCategoryNamesAsync(Guid id, IReadOnlyList<string> categoryNames, CancellationToken cancellationToken = default)
    {
        var sanitizedNames = categoryNames.Select(CategoryNameSanitizer.Sanitize).ToArray();
        if (sanitizedNames.Length != 9 || sanitizedNames.Any(name => string.IsNullOrWhiteSpace(name) || name.Length > 40))
        {
            throw new ArgumentException("Provide nine non-empty, sanitized category names, each no longer than 40 characters.", nameof(categoryNames));
        }

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE CountRuns
            SET CategoryNames = $categoryNames, UpdatedAtUtc = $updated
            WHERE Id = $id AND CounterMode = 'Custom' AND EndedAtUtc IS NULL;
            """;
        command.Parameters.AddWithValue("$categoryNames", System.Text.Json.JsonSerializer.Serialize(sanitizedNames));
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<bool> SetPatientTypeAsync(Guid id, PatientType? patientType, CancellationToken cancellationToken = default)
    {
        if (patientType is not null && !Enum.IsDefined(patientType.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(patientType));
        }

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE CountRuns
            SET PatientType = $patientType,
                Target = CASE WHEN $patientType IS NULL THEN Target ELSE 100 END,
                UpdatedAtUtc = $updated
            WHERE Id = $id
              AND EndedAtUtc IS NULL
              AND CounterMode = 'BloodSmear'
              AND (Category1 + Category2 + Category3 + Category4 + Category5 +
                   Category6 + Category7 + Category8 + Category9 = 0 OR PatientType IS $patientType);
            """;
        command.Parameters.AddWithValue("$patientType", patientType is null ? DBNull.Value : patientType.Value.ToString());
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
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
              AND CounterMode = 'Custom'
              AND $target >= Category1 + Category2 + Category3 + Category4 + Category5 +
                             Category6 + Category7 + Category8 + Category9;
            """;
        command.Parameters.AddWithValue("$target", target);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<bool> DiscardUnfinishedRunAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM CountRuns
            WHERE Id = $id
              AND EndedAtUtc IS NULL
              AND Category1 + Category2 + Category3 + Category4 + Category5 +
                  Category6 + Category7 + Category8 + Category9 < Target;
            """;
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
            Target = 100,
            StartedAtUtc = now,
            UpdatedAtUtc = now
        };
        await InsertRunAsync(connection, transaction, nextRun, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return nextRun;
    }

    public async Task<IReadOnlyList<CounterState>> GetSavedRunsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Target, StartedAtUtc, UpdatedAtUtc, EndedAtUtc,
                   Category1, Category2, Category3, Category4, Category5,
                   Category6, Category7, Category8, Category9, PatientType, CounterMode, CategoryNames
            FROM CountRuns
            WHERE EndedAtUtc IS NOT NULL
            ORDER BY EndedAtUtc DESC;
            """;

        var runs = new List<CounterState>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            runs.Add(ReadRun(reader));
        }

        return runs;
    }

    public async Task<int> DeleteSavedRunsAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM CountRuns WHERE Id = $id AND EndedAtUtc IS NOT NULL;";
        var idParameter = command.Parameters.Add("$id", SqliteType.Text);

        var deletedCount = 0;
        foreach (var runId in runIds.Distinct())
        {
            idParameter.Value = runId.ToString("N");
            deletedCount += await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return deletedCount;
    }

    public async Task<int> DeleteAllSavedRunsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM CountRuns WHERE EndedAtUtc IS NOT NULL;";
        return await command.ExecuteNonQueryAsync(cancellationToken);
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
            INSERT INTO CountRuns (Id, Target, StartedAtUtc, UpdatedAtUtc, PatientType, CounterMode, CategoryNames)
            VALUES ($id, $target, $started, $updated, $patientType, $mode, $categoryNames);
            """;
        command.Parameters.AddWithValue("$id", state.Id.ToString("N"));
        command.Parameters.AddWithValue("$target", state.Target);
        command.Parameters.AddWithValue("$started", state.StartedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", state.UpdatedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$patientType", state.PatientType is null ? DBNull.Value : state.PatientType.Value.ToString());
        command.Parameters.AddWithValue("$mode", state.Mode.ToString());
        command.Parameters.AddWithValue("$categoryNames", System.Text.Json.JsonSerializer.Serialize(state.CategoryNames));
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
                   Category6, Category7, Category8, Category9, PatientType, CounterMode, CategoryNames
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
            EndedAtUtc = endedAt,
            PatientType = ReadPatientType(reader),
            Mode = ReadMode(reader),
            CategoryNames = ReadCategoryNames(reader)
        };

        for (var index = 0; index < state.Counts.Count; index++)
        {
            state.Counts[index] = reader.GetInt32(index + 5);
        }

        return state;
    }

    private static CounterMode ReadMode(SqliteDataReader reader)
    {
        var value = reader.GetString(15);
        if (Enum.TryParse<CounterMode>(value, ignoreCase: false, out var mode) && Enum.IsDefined(mode))
        {
            return mode;
        }

        throw new InvalidOperationException($"The saved counter mode '{value}' is not recognized.");
    }

    private static List<string> ReadCategoryNames(SqliteDataReader reader)
    {
        if (reader.IsDBNull(16))
        {
            return Enumerable.Range(1, 9).Select(index => $"Category {index}").ToList();
        }

        var names = System.Text.Json.JsonSerializer.Deserialize<List<string>>(reader.GetString(16));
        if (names is null || names.Count != 9 || names.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidOperationException("The saved custom category names are invalid.");
        }

        return names;
    }

    private static PatientType? ReadPatientType(SqliteDataReader reader)
    {
        if (reader.IsDBNull(14))
        {
            return null;
        }

        var value = reader.GetString(14);
        if (Enum.TryParse<PatientType>(value, ignoreCase: false, out var patientType)
            && Enum.IsDefined(patientType))
        {
            return patientType;
        }

        throw new InvalidOperationException($"The saved patient type '{value}' is not recognized.");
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
