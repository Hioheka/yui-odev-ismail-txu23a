namespace DataImport.Domain;

public enum ImportStatus { Pending, Processing, Completed, PartiallyCompleted, Failed }

public enum ImportErrorType { Validation, Duplicate }

/// <summary>One uploaded file and its processing state. Id is the unique operation number.</summary>
public class ImportJob
{
    public Guid Id { get; set; }
    public required string FileName { get; set; }
    public long FileSize { get; set; }
    public ImportStatus Status { get; set; }
    public DateTime UploadedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public int TotalRows { get; set; }
    public int ProcessedRows { get; set; }
    public int SuccessRows { get; set; }
    public int ErrorRows { get; set; }
    public int DuplicateRows { get; set; }
    public string? FailureReason { get; set; }
}

/// <summary>A customer in the central database.</summary>
public class Customer
{
    public long Id { get; set; }
    public required string CustomerId { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required string NationalId { get; set; }
    public required string Email { get; set; }
    public string? Phone { get; set; }
    public DateOnly BirthDate { get; set; }
    public DateTime CreatedDate { get; set; }
    public Guid ImportJobId { get; set; }  // which file it came from
    public int SourceRow { get; set; }     // which row of that file
    public DateTime ImportedAt { get; set; }
}

/// <summary>A row that was rejected, with the reason.</summary>
public class ImportError
{
    public long Id { get; set; }
    public Guid ImportJobId { get; set; }
    public int RowNumber { get; set; }
    public ImportErrorType ErrorType { get; set; }
    public required string Message { get; set; }
    public required string RawData { get; set; }
}