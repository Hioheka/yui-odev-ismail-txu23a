namespace DataImport.Processing;

/// <summary>Settings from the "Import" section of appsettings.json.</summary>
public class ImportOptions
{
    public string StoragePath { get; set; } = "storage";
    public long MaxFileSizeBytes { get; set; } = 200L * 1024 * 1024;
    public int BatchSize { get; set; } = 5000;
    public int MaxConcurrentJobs { get; set; } = 4;

    public string FilePath(Guid jobId) => Path.Combine(StoragePath, $"{jobId}.csv");
}