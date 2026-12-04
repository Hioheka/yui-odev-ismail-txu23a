using System.Diagnostics;
using DataImport.Data;
using DataImport.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace DataImport.Processing;

/// <summary>
/// Streams one CSV file row by row. Memory is bounded by BatchSize: each batch is COPY'd into a temp table and
/// merged into customers with ON CONFLICT DO NOTHING, so duplicates (in the file, in the DB, or from a concurrent
/// job) are detected by the unique indexes, not by in-memory sets.
/// </summary>
public sealed class ImportProcessor(AppDbContext db, IOptions<ImportOptions> options, ILogger<ImportProcessor> log)
{
    private const int MaxRawLength = 2000;

    private sealed record StagedRow(int Row, CustomerRow Customer, string Raw);
    private sealed record ErrorRow(int Row, string Message, string Raw);
    private sealed class Counters { public int Processed, Success, Errors, Duplicates; }

    public async Task ProcessAsync(Guid jobId, CancellationToken ct)
    {
        var job = await db.ImportJobs.FindAsync([jobId], ct);
        if (job is null || job.Status != ImportStatus.Pending) return;

        var path = options.Value.FilePath(jobId);
        job.Status = ImportStatus.Processing;
        job.StartedAt = DateTime.UtcNow;
        job.TotalRows = File.Exists(path) ? CountDataLines(path) : 0;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Job {JobId} started: {File}, ~{Rows} rows", jobId, job.FileName, job.TotalRows);

        var c = new Counters();
        var sw = Stopwatch.StartNew();
        try
        {
            await RunAsync(jobId, path, c, ct);
            job.TotalRows = c.Processed;
            (job.Status, job.FailureReason) = c switch
            {
                { Processed: 0 } => (ImportStatus.Failed, "File contains no data rows"),
                { Errors: 0, Duplicates: 0 } => (ImportStatus.Completed, null),
                { Success: > 0 } => (ImportStatus.PartiallyCompleted, null),
                _ => (ImportStatus.Failed, "No valid records were imported"),
            };
        }
        catch (Exception ex)
        {
            var shuttingDown = ct.IsCancellationRequested;
            if (shuttingDown) log.LogWarning("Job {JobId} interrupted by shutdown", jobId);
            else log.LogError(ex, "Job {JobId} failed", jobId);
            job.Status = ImportStatus.Failed;
            job.FailureReason = shuttingDown ? "Processing was interrupted by server shutdown" : Truncate(ex.Message, 2000);
        }

        job.ProcessedRows = c.Processed;
        job.SuccessRows = c.Success;
        job.ErrorRows = c.Errors;
        job.DuplicateRows = c.Duplicates;
        job.FinishedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(CancellationToken.None);
        log.LogInformation(
            "Job {JobId} {Status} in {Elapsed}: {Success} imported, {Errors} invalid, {Duplicates} duplicate",
            jobId, job.Status, sw.Elapsed, c.Success, c.Errors, c.Duplicates);
    }

    private async Task RunAsync(Guid jobId, string path, Counters c, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        await using (var cmd = new NpgsqlCommand(
            """
            CREATE TEMP TABLE IF NOT EXISTS customer_staging (
              source_row int, customer_id text, first_name text, last_name text, national_id text,
              email text, phone text, birth_date date, created_date timestamp, raw_data text
            ) ON COMMIT DELETE ROWS
            """, conn))
            await cmd.ExecuteNonQueryAsync(ct);

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        using var parser = Csv.OpenParser(stream);

        if (!await parser.ReadAsync()) throw new InvalidDataException("File is empty");
        if (CustomerValidator.ValidateHeader(parser.Record) is { } headerError) throw new InvalidDataException(headerError);

        var batchSize = Math.Max(1, options.Value.BatchSize);
        var valid = new List<StagedRow>(batchSize);
        var errors = new List<ErrorRow>();
        var today = DateOnly.FromDateTime(DateTime.Today);

        while (await parser.ReadAsync())
        {
            ct.ThrowIfCancellationRequested();
            var fields = parser.Record ?? [];
            if (fields.Length == 1 && fields[0].Length == 0) continue; // blank line

            var raw = Truncate(parser.RawRecord.TrimEnd('\r', '\n'), MaxRawLength);
            if (CustomerValidator.Validate(fields, today, out var customer) is { } error)
                errors.Add(new ErrorRow(parser.Row, error, raw));
            else
                valid.Add(new StagedRow(parser.Row, customer!, raw));

            if (valid.Count + errors.Count >= batchSize)
                await FlushAsync(conn, jobId, valid, errors, c, ct);
        }
        await FlushAsync(conn, jobId, valid, errors, c, ct);
    }

    /// <summary>One transaction per batch: errors, customers and job progress commit together.</summary>
    private async Task FlushAsync(NpgsqlConnection conn, Guid jobId, List<StagedRow> valid, List<ErrorRow> errors, Counters c, CancellationToken ct)
    {
        if (valid.Count == 0 && errors.Count == 0) return;

        for (var attempt = 1; ; attempt++)
        {
            await using var tx = await conn.BeginTransactionAsync(ct);
            try
            {
                await CopyErrorsAsync(conn, jobId, errors, ct);
                var (inserted, duplicates) = valid.Count > 0 ? await MergeCustomersAsync(conn, jobId, valid, ct) : (0, 0);

                var processed = c.Processed + valid.Count + errors.Count;
                var success = c.Success + inserted;
                var errorCount = c.Errors + errors.Count;
                var dupCount = c.Duplicates + duplicates;
                await using (var cmd = new NpgsqlCommand(
                    """
                    UPDATE import_jobs SET processed_rows = $2, success_rows = $3, error_rows = $4, duplicate_rows = $5,
                      total_rows = GREATEST(total_rows, $2)
                    WHERE id = $1
                    """, conn))
                {
                    cmd.Parameters.AddWithValue(jobId);
                    cmd.Parameters.AddWithValue(processed);
                    cmd.Parameters.AddWithValue(success);
                    cmd.Parameters.AddWithValue(errorCount);
                    cmd.Parameters.AddWithValue(dupCount);
                    await cmd.ExecuteNonQueryAsync(ct);
                }

                await tx.CommitAsync(ct);
                (c.Processed, c.Success, c.Errors, c.Duplicates) = (processed, success, errorCount, dupCount);
                break;
            }
            // Two jobs inserting overlapping keys can deadlock; the batch is still in memory, so just retry it.
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure && attempt < 3)
            {
                log.LogWarning("Job {JobId}: batch retry {Attempt} after {SqlState}", jobId, attempt, ex.SqlState);
            }
        }
        valid.Clear();
        errors.Clear();
    }

    private static async Task CopyErrorsAsync(NpgsqlConnection conn, Guid jobId, List<ErrorRow> errors, CancellationToken ct)
    {
        if (errors.Count == 0) return;
        await using var w = await conn.BeginBinaryImportAsync(
            "COPY import_errors (import_job_id, row_number, error_type, message, raw_data) FROM STDIN (FORMAT BINARY)", ct);
        foreach (var e in errors)
        {
            await w.StartRowAsync(ct);
            await w.WriteAsync(jobId, NpgsqlDbType.Uuid, ct);
            await w.WriteAsync(e.Row, NpgsqlDbType.Integer, ct);
            await w.WriteAsync(nameof(ImportErrorType.Validation), NpgsqlDbType.Text, ct);
            await w.WriteAsync(e.Message, NpgsqlDbType.Text, ct);
            await w.WriteAsync(e.Raw, NpgsqlDbType.Text, ct);
        }
        await w.CompleteAsync(ct);
    }

    private static async Task<(int Inserted, int Duplicates)> MergeCustomersAsync(
        NpgsqlConnection conn, Guid jobId, List<StagedRow> rows, CancellationToken ct)
    {
        await using (var w = await conn.BeginBinaryImportAsync(
            "COPY customer_staging (source_row, customer_id, first_name, last_name, national_id, email, phone, birth_date, created_date, raw_data) FROM STDIN (FORMAT BINARY)", ct))
        {
            foreach (var r in rows)
            {
                var x = r.Customer;
                await w.StartRowAsync(ct);
                await w.WriteAsync(r.Row, NpgsqlDbType.Integer, ct);
                await w.WriteAsync(x.CustomerId, NpgsqlDbType.Text, ct);
                await w.WriteAsync(x.FirstName, NpgsqlDbType.Text, ct);
                await w.WriteAsync(x.LastName, NpgsqlDbType.Text, ct);
                await w.WriteAsync(x.NationalId, NpgsqlDbType.Text, ct);
                await w.WriteAsync(x.Email, NpgsqlDbType.Text, ct);
                if (x.Phone is null) await w.WriteNullAsync(ct); else await w.WriteAsync(x.Phone, NpgsqlDbType.Text, ct);
                await w.WriteAsync(x.BirthDate, NpgsqlDbType.Date, ct);
                await w.WriteAsync(x.CreatedDate, NpgsqlDbType.Timestamp, ct);
                await w.WriteAsync(r.Raw, NpgsqlDbType.Text, ct);
            }
            await w.CompleteAsync(ct);
        }

        // ins: everything that doesn't violate a unique index. dup: the rest, with a reason that says whether the
        // clash is with an earlier row of this file or with a customer that already existed.
        await using var cmd = new NpgsqlCommand(
            """
            WITH ins AS (
              INSERT INTO customers (customer_id, first_name, last_name, national_id, email, phone, birth_date, created_date, import_job_id, source_row)
              SELECT customer_id, first_name, last_name, national_id, email, phone, birth_date, created_date, $1, source_row
              FROM customer_staging ORDER BY source_row
              ON CONFLICT DO NOTHING
              RETURNING source_row, customer_id, national_id
            ), dup AS (
              INSERT INTO import_errors (import_job_id, row_number, error_type, message, raw_data)
              SELECT $1, s.source_row, 'Duplicate',
                COALESCE(
                  (SELECT 'Duplicate of row ' || i.source_row || ' in this file (same National ID or Customer ID)'
                     FROM ins i WHERE (i.national_id = s.national_id OR i.customer_id = s.customer_id) AND i.source_row < s.source_row
                     ORDER BY i.source_row LIMIT 1),
                  (SELECT CASE WHEN c.import_job_id = $1
                            THEN 'Duplicate of row ' || c.source_row || ' in this file (same National ID or Customer ID)'
                            ELSE 'Customer already exists in database (same National ID or Customer ID)' END
                     FROM customers c WHERE c.national_id = s.national_id OR c.customer_id = s.customer_id LIMIT 1),
                  'Customer was inserted concurrently by another import (same National ID or Customer ID)'),
                s.raw_data
              FROM customer_staging s
              WHERE NOT EXISTS (SELECT 1 FROM ins WHERE ins.source_row = s.source_row)
              RETURNING 1
            )
            SELECT (SELECT count(*) FROM ins)::int, (SELECT count(*) FROM dup)::int
            """, conn);
        cmd.Parameters.AddWithValue(jobId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    /// <summary>Fast newline count for the progress bar; the exact total is set when the job finishes.</summary>
    private static int CountDataLines(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        var buffer = new byte[1 << 16];
        long lines = 0;
        int read;
        var last = (byte)'\n';
        while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
        {
            lines += buffer.AsSpan(0, read).Count((byte)'\n');
            last = buffer[read - 1];
        }
        if (last != '\n') lines++;
        return (int)Math.Max(0, lines - 1); // minus header
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}