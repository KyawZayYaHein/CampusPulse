using CampusPulse.Core.Abstractions;
using CampusPulse.Core.Models;
using Microsoft.Data.Sqlite;

namespace CampusPulse.Infrastructure.Data;

/// <summary>
/// Embedded SQLite persistence layer for academic state, SHA-256 file registry,
/// encrypted token blobs, and deduplicated update history.
/// </summary>
public sealed class SqliteSyncStateRepository : ISyncStateRepository, ISecretBlobStore
{
    private readonly string _connectionString;

    public SqliteSyncStateRepository(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        string? directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS secret_blobs (
                key TEXT PRIMARY KEY,
                encrypted_base64 TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS institutions (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                base_url TEXT NOT NULL,
                auth_type TEXT NOT NULL,
                last_sync_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS courses (
                id TEXT PRIMARY KEY,
                institution_id TEXT NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                semester TEXT NOT NULL,
                start_date_utc TEXT NULL,
                end_date_utc TEXT NULL,
                FOREIGN KEY (institution_id) REFERENCES institutions(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS academic_resources (
                id TEXT PRIMARY KEY,
                course_id TEXT NOT NULL,
                section_name TEXT NOT NULL,
                title TEXT NOT NULL,
                file_name TEXT NOT NULL,
                remote_url TEXT NOT NULL,
                file_size_bytes INTEGER NULL,
                mime_type TEXT NULL,
                time_modified_utc TEXT NULL,
                server_content_hash TEXT NULL,
                FOREIGN KEY (course_id) REFERENCES courses(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS sync_file_records (
                resource_id TEXT PRIMARY KEY,
                file_hash TEXT NOT NULL,
                course_id TEXT NOT NULL,
                remote_url TEXT NOT NULL,
                local_absolute_path TEXT NOT NULL,
                file_size_bytes INTEGER NOT NULL,
                remote_modified_utc TEXT NULL,
                download_completed_utc TEXT NOT NULL,
                status TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_sync_file_hash ON sync_file_records(file_hash);

            CREATE TABLE IF NOT EXISTS grade_records (
                id TEXT PRIMARY KEY,
                course_id TEXT NOT NULL,
                course_code TEXT NOT NULL,
                source TEXT NOT NULL,
                item_name TEXT NOT NULL,
                score TEXT NULL,
                max_score TEXT NULL,
                letter_grade TEXT NULL,
                feedback TEXT NULL,
                graded_at_utc TEXT NULL,
                normalized_hash TEXT NOT NULL,
                discovered_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS update_events (
                idempotency_key TEXT PRIMARY KEY,
                institution_id TEXT NOT NULL,
                course_id TEXT NOT NULL,
                event_type TEXT NOT NULL,
                summary TEXT NOT NULL,
                occurred_utc TEXT NOT NULL,
                notified INTEGER NOT NULL DEFAULT 0
            );
            """;

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SaveAsync(string key, string encryptedBase64, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO secret_blobs (key, encrypted_base64, updated_utc)
            VALUES ($key, $val, $ts)
            ON CONFLICT(key) DO UPDATE SET
                encrypted_base64 = excluded.encrypted_base64,
                updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$val", encryptedBase64);
        cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<string?> LoadAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT encrypted_base64 FROM secret_blobs WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", key);
        object? result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result as string;
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM secret_blobs WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", key);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpsertInstitutionAsync(
        string id,
        string name,
        string baseUrl,
        string authType,
        DateTimeOffset lastSyncUtc,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO institutions (id, name, base_url, auth_type, last_sync_utc)
            VALUES ($id, $name, $url, $auth, $sync)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                base_url = excluded.base_url,
                auth_type = excluded.auth_type,
                last_sync_utc = excluded.last_sync_utc;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$url", baseUrl);
        cmd.Parameters.AddWithValue("$auth", authType);
        cmd.Parameters.AddWithValue("$sync", lastSyncUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpsertCoursesAsync(IEnumerable<CourseDto> courses, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken);

        foreach (CourseDto course in courses)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO courses (id, institution_id, code, name, semester, start_date_utc, end_date_utc)
                VALUES ($id, $inst, $code, $name, $sem, $start, $end)
                ON CONFLICT(id) DO UPDATE SET
                    code = excluded.code,
                    name = excluded.name,
                    semester = excluded.semester,
                    start_date_utc = excluded.start_date_utc,
                    end_date_utc = excluded.end_date_utc;
                """;
            cmd.Parameters.AddWithValue("$id", course.Id);
            cmd.Parameters.AddWithValue("$inst", course.InstitutionId);
            cmd.Parameters.AddWithValue("$code", course.Code);
            cmd.Parameters.AddWithValue("$name", course.Name);
            cmd.Parameters.AddWithValue("$sem", course.Semester);
            cmd.Parameters.AddWithValue("$start", (object?)course.StartDateUtc?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$end", (object?)course.EndDateUtc?.ToString("O") ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task UpsertResourcesAsync(IEnumerable<ResourceItemDto> resources, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken);

        foreach (ResourceItemDto res in resources)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO academic_resources (
                    id, course_id, section_name, title, file_name, remote_url,
                    file_size_bytes, mime_type, time_modified_utc, server_content_hash
                )
                VALUES ($id, $cid, $sec, $title, $fname, $url, $size, $mime, $mod, $hash)
                ON CONFLICT(id) DO UPDATE SET
                    section_name = excluded.section_name,
                    title = excluded.title,
                    file_name = excluded.file_name,
                    remote_url = excluded.remote_url,
                    file_size_bytes = excluded.file_size_bytes,
                    mime_type = excluded.mime_type,
                    time_modified_utc = excluded.time_modified_utc,
                    server_content_hash = excluded.server_content_hash;
                """;
            cmd.Parameters.AddWithValue("$id", res.Id);
            cmd.Parameters.AddWithValue("$cid", res.CourseId);
            cmd.Parameters.AddWithValue("$sec", res.SectionName);
            cmd.Parameters.AddWithValue("$title", res.Title);
            cmd.Parameters.AddWithValue("$fname", res.FileName);
            cmd.Parameters.AddWithValue("$url", res.RemoteUrl);
            cmd.Parameters.AddWithValue("$size", (object?)res.FileSizeBytes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$mime", (object?)res.MimeType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$mod", (object?)res.TimeModifiedUtc?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hash", (object?)res.ServerContentHash ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task<SyncFileRecord?> GetFileByResourceIdAsync(string resourceId, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT file_hash, resource_id, course_id, remote_url, local_absolute_path,
                   file_size_bytes, remote_modified_utc, download_completed_utc, status
            FROM sync_file_records
            WHERE resource_id = $rid;
            """;
        cmd.Parameters.AddWithValue("$rid", resourceId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadSyncFileRecord(reader) : null;
    }

    public async Task<SyncFileRecord?> GetFileByHashAsync(string sha256Hash, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT file_hash, resource_id, course_id, remote_url, local_absolute_path,
                   file_size_bytes, remote_modified_utc, download_completed_utc, status
            FROM sync_file_records
            WHERE file_hash = $hash
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$hash", sha256Hash);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadSyncFileRecord(reader) : null;
    }

    public async Task UpsertSyncFileRecordAsync(SyncFileRecord record, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO sync_file_records (
                resource_id, file_hash, course_id, remote_url, local_absolute_path,
                file_size_bytes, remote_modified_utc, download_completed_utc, status
            )
            VALUES ($rid, $hash, $cid, $url, $path, $size, $rmod, $done, $status)
            ON CONFLICT(resource_id) DO UPDATE SET
                file_hash = excluded.file_hash,
                remote_url = excluded.remote_url,
                local_absolute_path = excluded.local_absolute_path,
                file_size_bytes = excluded.file_size_bytes,
                remote_modified_utc = excluded.remote_modified_utc,
                download_completed_utc = excluded.download_completed_utc,
                status = excluded.status;
            """;
        cmd.Parameters.AddWithValue("$rid", record.ResourceId);
        cmd.Parameters.AddWithValue("$hash", record.FileHash);
        cmd.Parameters.AddWithValue("$cid", record.CourseId);
        cmd.Parameters.AddWithValue("$url", record.RemoteUrl);
        cmd.Parameters.AddWithValue("$path", record.LocalAbsolutePath);
        cmd.Parameters.AddWithValue("$size", record.FileSizeBytes);
        cmd.Parameters.AddWithValue("$rmod", (object?)record.RemoteModifiedUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$done", record.DownloadCompletedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$status", record.Status);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetKnownGradeHashesAsync(string institutionId, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT g.id, g.normalized_hash
            FROM grade_records g
            INNER JOIN courses c ON c.id = g.course_id
            WHERE c.institution_id = $inst;
            """;
        cmd.Parameters.AddWithValue("$inst", institutionId);

        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            dict[reader.GetString(0)] = reader.GetString(1);
        }
        return dict;
    }

    public async Task UpsertGradeRecordAsync(
        GradeItemDto grade,
        string normalizedHash,
        DateTimeOffset discoveredUtc,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO grade_records (
                id, course_id, course_code, source, item_name, score,
                max_score, letter_grade, feedback, graded_at_utc, normalized_hash, discovered_utc
            )
            VALUES ($id, $cid, $ccode, $src, $item, $score, $max, $letter, $fb, $gdt, $hash, $disc)
            ON CONFLICT(id) DO UPDATE SET
                score = excluded.score,
                max_score = excluded.max_score,
                letter_grade = excluded.letter_grade,
                feedback = excluded.feedback,
                graded_at_utc = excluded.graded_at_utc,
                normalized_hash = excluded.normalized_hash,
                discovered_utc = excluded.discovered_utc;
            """;
        cmd.Parameters.AddWithValue("$id", grade.Id);
        cmd.Parameters.AddWithValue("$cid", grade.CourseId);
        cmd.Parameters.AddWithValue("$ccode", grade.CourseCode);
        cmd.Parameters.AddWithValue("$src", grade.Source);
        cmd.Parameters.AddWithValue("$item", grade.ItemName);
        cmd.Parameters.AddWithValue("$score", (object?)grade.Score ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$max", (object?)grade.MaxScore ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$letter", (object?)grade.LetterGrade ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fb", (object?)grade.Feedback ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$gdt", (object?)grade.GradedAtUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$hash", normalizedHash);
        cmd.Parameters.AddWithValue("$disc", discoveredUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> RecordUpdateEventIfNewAsync(UpdateEventDto updateEvent, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO update_events (
                idempotency_key, institution_id, course_id, event_type, summary, occurred_utc, notified
            )
            VALUES ($key, $inst, $cid, $type, $sum, $ts, $notified);
            """;
        cmd.Parameters.AddWithValue("$key", updateEvent.IdempotencyKey);
        cmd.Parameters.AddWithValue("$inst", updateEvent.InstitutionId);
        cmd.Parameters.AddWithValue("$cid", updateEvent.CourseId);
        cmd.Parameters.AddWithValue("$type", updateEvent.EventType.ToString());
        cmd.Parameters.AddWithValue("$sum", updateEvent.Summary);
        cmd.Parameters.AddWithValue("$ts", updateEvent.OccurredUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$notified", updateEvent.Notified ? 1 : 0);

        int affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
        return affected > 0;
    }

    public async Task<IReadOnlyList<UpdateEventDto>> GetRecentEventsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT idempotency_key, institution_id, course_id, event_type, summary, occurred_utc, notified
            FROM update_events
            ORDER BY occurred_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        var list = new List<UpdateEventDto>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new UpdateEventDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                Enum.Parse<UpdateEventType>(reader.GetString(3)),
                reader.GetString(4),
                DateTimeOffset.Parse(reader.GetString(5)),
                reader.GetInt32(6) != 0));
        }
        return list;
    }

    public async Task<IReadOnlyList<CourseDto>> GetCoursesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, institution_id, code, name, semester, start_date_utc, end_date_utc FROM courses ORDER BY code;";

        var list = new List<CourseDto>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new CourseDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5)),
                reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6))));
        }
        return list;
    }

    public async Task<IReadOnlyList<GradeItemDto>> GetGradesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, course_id, course_code, source, item_name, score, max_score, letter_grade, feedback, graded_at_utc
            FROM grade_records
            ORDER BY course_code, item_name;
            """;

        var list = new List<GradeItemDto>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new GradeItemDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : DateTimeOffset.Parse(reader.GetString(9))));
        }
        return list;
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        return conn;
    }

    private static SyncFileRecord ReadSyncFileRecord(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5),
            reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6)),
            DateTimeOffset.Parse(reader.GetString(7)),
            reader.GetString(8));
}
