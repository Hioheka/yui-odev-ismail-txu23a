using DataImport.Data;
using DataImport.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DataImport.Processing;

/// <summary>Runs up to MaxConcurrentJobs files in parallel, each in its own DI scope / DB connection.</summary>
public sealed class ImportWorker(
    ImportQueue queue, IServiceScopeFactory scopes, IOptions<ImportOptions> options, ILogger<ImportWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await RecoverAsync(ct);
        var workers = Enumerable.Range(0, Math.Max(1, options.Value.MaxConcurrentJobs)).Select(_ => Task.Run(async () =>
        {
            await foreach (var jobId in queue.Reader.ReadAllAsync(ct))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<ImportProcessor>().ProcessAsync(jobId, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log.LogError(ex, "Unhandled error while processing job {JobId}", jobId); // keep the worker alive
                }
            }
        }, ct));
        await Task.WhenAll(workers);
    }

    private async Task RecoverAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // A job that was mid-flight when the process died has partially committed batches; re-running it would
        // report its own rows as duplicates, so it is closed as Failed instead.
        var interrupted = await db.ImportJobs
            .Where(j => j.Status == ImportStatus.Processing)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, ImportStatus.Failed)
                .SetProperty(j => j.FailureReason, "Processing was interrupted by a server restart")
                .SetProperty(j => j.FinishedAt, DateTime.UtcNow), ct);
        if (interrupted > 0) log.LogWarning("Marked {Count} interrupted job(s) as Failed", interrupted);

        var pending = await db.ImportJobs.Where(j => j.Status == ImportStatus.Pending)
            .OrderBy(j => j.UploadedAt).Select(j => j.Id).ToListAsync(ct);
        pending.ForEach(queue.Enqueue);
        if (pending.Count > 0) log.LogInformation("Re-queued {Count} pending job(s)", pending.Count);
    }
}