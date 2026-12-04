using DataImport.Domain;
using Microsoft.EntityFrameworkCore;

namespace DataImport.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<ImportJob> ImportJobs => Set<ImportJob>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<ImportError> ImportErrors => Set<ImportError>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ImportJob>(e =>
        {
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FailureReason).HasMaxLength(2000);
            e.HasIndex(x => x.UploadedAt);
            e.HasIndex(x => x.Status);
        });

        b.Entity<Customer>(e =>
        {
            e.Property(x => x.CustomerId).HasMaxLength(50);
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.NationalId).HasMaxLength(11);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.CreatedDate).HasColumnType("timestamp without time zone");
            e.Property(x => x.ImportedAt).HasDefaultValueSql("now()");
            // These two unique indexes are the source of truth for duplicate detection (also across concurrent jobs).
            e.HasIndex(x => x.CustomerId).IsUnique();
            e.HasIndex(x => x.NationalId).IsUnique();
            e.HasIndex(x => x.ImportJobId);
            e.HasOne<ImportJob>().WithMany().HasForeignKey(x => x.ImportJobId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ImportError>(e =>
        {
            e.Property(x => x.ErrorType).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.ImportJobId, x.RowNumber });
            e.HasOne<ImportJob>().WithMany().HasForeignKey(x => x.ImportJobId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}