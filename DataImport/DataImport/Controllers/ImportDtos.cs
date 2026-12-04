using DataImport.Domain;

namespace DataImport.Controllers;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record ImportSummary(double ProgressPercent, double SuccessRate, double? DurationSeconds, double? RowsPerSecond);

public sealed record ImportJobDto(
    Guid Id, string FileName, long FileSize, ImportStatus Status, DateTime UploadedAt, DateTime? StartedAt,
    DateTime? FinishedAt, int TotalRows, int ProcessedRows, int SuccessRows, int ErrorRows, int DuplicateRows,
    string? FailureReason, ImportSummary Summary)
{
    public static ImportJobDto From(ImportJob j)
    {
        var duration = j.StartedAt is { } s ? ((j.FinishedAt ?? DateTime.UtcNow) - s).TotalSeconds : (double?)null;
        var progress = j.Status is ImportStatus.Completed or ImportStatus.PartiallyCompleted ? 100
            : j.TotalRows > 0 ? Math.Min(100, Math.Round(100.0 * j.ProcessedRows / j.TotalRows, 1)) : 0;
        var summary = new ImportSummary(
            progress,
            j.ProcessedRows > 0 ? Math.Round(100.0 * j.SuccessRows / j.ProcessedRows, 2) : 0,
            duration is null ? null : Math.Round(duration.Value, 2),
            duration > 0 ? Math.Round(j.ProcessedRows / duration.Value) : null);
        return new(j.Id, j.FileName, j.FileSize, j.Status, j.UploadedAt, j.StartedAt, j.FinishedAt, j.TotalRows,
            j.ProcessedRows, j.SuccessRows, j.ErrorRows, j.DuplicateRows, j.FailureReason, summary);
    }
}

public sealed record ImportErrorDto(int RowNumber, ImportErrorType ErrorType, string Message, string RawData);