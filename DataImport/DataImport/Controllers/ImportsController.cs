using System.Globalization;
using CsvHelper;
using DataImport.Data;
using DataImport.Domain;
using DataImport.Processing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DataImport.Controllers;

/// <summary>CSV upload, processing status and error reports.</summary>
[ApiController]
[Route("api/imports")]
[Produces("application/json")]
public class ImportsController(AppDbContext db, ImportQueue queue, IOptions<ImportOptions> options, ILogger<ImportsController> log)
    : ControllerBase
{
    /// <summary>Uploads a CSV file and queues it for background processing.</summary>
    /// <remarks>Header must be: Customer ID, First Name, Last Name, National ID, Email, Phone, Birth Date, Created Date.</remarks>
    /// <response code="202">File accepted; poll GET /api/imports/{id} for progress.</response>
    /// <response code="400">Missing file, wrong extension, too large or invalid header.</response>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<ImportJobDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Upload(IFormFile? file, CancellationToken ct)
    {
        var max = options.Value.MaxFileSizeBytes;
        if (file is null || file.Length == 0)
            return Problem("A non-empty file must be sent in the 'file' form field.", statusCode: 400);
        if (!string.Equals(Path.GetExtension(file.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
            return Problem("Only .csv files are accepted.", statusCode: 400);
        if (file.Length > max)
            return Problem($"File is larger than the {max / 1024 / 1024} MB limit.", statusCode: 400);

        // Reject a wrong header immediately instead of failing later in the background.
        await using (var s = file.OpenReadStream())
        {
            using var parser = Csv.OpenParser(s);
            var header = await parser.ReadAsync() ? parser.Record : null;
            if (CustomerValidator.ValidateHeader(header) is { } error) return Problem(error, statusCode: 400);
        }

        var job = new ImportJob
        {
            Id = Guid.CreateVersion7(),
            FileName = Truncate(Path.GetFileName(file.FileName), 255),
            FileSize = file.Length,
            Status = ImportStatus.Pending,
            UploadedAt = DateTime.UtcNow,
        };

        var path = options.Value.FilePath(job.Id);
        Directory.CreateDirectory(options.Value.StoragePath);
        await using (var fs = System.IO.File.Create(path))
            await file.CopyToAsync(fs, ct);

        db.ImportJobs.Add(job);
        await db.SaveChangesAsync(ct);
        queue.Enqueue(job.Id);
        log.LogInformation("Job {JobId} queued for {File} ({Size} bytes)", job.Id, job.FileName, job.FileSize);

        return AcceptedAtAction(nameof(Get), new { id = job.Id }, ImportJobDto.From(job));
    }

    /// <summary>Lists uploaded files, newest first.</summary>
    [HttpGet]
    public async Task<PagedResult<ImportJobDto>> List(int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        (page, pageSize) = Clamp(page, pageSize);
        var query = db.ImportJobs.AsNoTracking();
        var total = await query.CountAsync(ct);
        var jobs = await query.OrderByDescending(j => j.UploadedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new(jobs.Select(ImportJobDto.From).ToList(), page, pageSize, total);
    }

    /// <summary>Status, progress counters and result summary of one import.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ImportJobDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var job = await db.ImportJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id, ct);
        return job is null ? NotFound() : Ok(ImportJobDto.From(job));
    }

    /// <summary>Invalid and duplicate rows of one import, ordered by row number.</summary>
    /// <param name="id">Import id.</param>
    /// <param name="type">Optional filter: Validation or Duplicate.</param>
    /// <param name="page">1-based page.</param>
    /// <param name="pageSize">1-500.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("{id:guid}/errors")]
    [ProducesResponseType<PagedResult<ImportErrorDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Errors(Guid id, ImportErrorType? type, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (!await db.ImportJobs.AnyAsync(j => j.Id == id, ct)) return NotFound();
        (page, pageSize) = Clamp(page, pageSize);
        var query = ErrorQuery(id, type);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new PagedResult<ImportErrorDto>(items, page, pageSize, total));
    }

    /// <summary>Downloads the error report of one import as CSV (streamed, safe for large reports).</summary>
    /// <param name="id">Import id.</param>
    /// <param name="type">Optional filter: Validation or Duplicate.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("{id:guid}/errors/export")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Export(Guid id, ImportErrorType? type, CancellationToken ct)
    {
        var job = await db.ImportJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null) return NotFound();

        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = $"attachment; filename=\"errors-{id}.csv\"";
        // UTF-8 with BOM so Excel shows Turkish characters correctly.
        await using var writer = new StreamWriter(Response.Body, new System.Text.UTF8Encoding(true));
        await using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
        csv.WriteField("Row Number"); csv.WriteField("Error Type"); csv.WriteField("Message"); csv.WriteField("Raw Data");
        await csv.NextRecordAsync();
        // Rows are streamed from the database straight into the response; the report is never held in memory.
        await foreach (var e in ErrorQuery(id, type).AsAsyncEnumerable().WithCancellation(ct))
        {
            csv.WriteField(e.RowNumber); csv.WriteField(e.ErrorType.ToString()); csv.WriteField(e.Message); csv.WriteField(e.RawData);
            await csv.NextRecordAsync();
        }
        return new EmptyResult();
    }

    private IQueryable<ImportErrorDto> ErrorQuery(Guid id, ImportErrorType? type) =>
        db.ImportErrors.AsNoTracking()
            .Where(e => e.ImportJobId == id && (type == null || e.ErrorType == type))
            .OrderBy(e => e.RowNumber)
            .Select(e => new ImportErrorDto(e.RowNumber, e.ErrorType, e.Message, e.RawData));

    private static (int, int) Clamp(int page, int pageSize) => (Math.Max(1, page), Math.Clamp(pageSize, 1, 500));
    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}