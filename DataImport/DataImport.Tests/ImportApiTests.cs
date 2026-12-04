using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataImport.Controllers;
using DataImport.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace DataImport.Tests;

/// <summary>
/// Runs the real API + background worker against a throw-away PostgreSQL database.
/// DbServer: env TEST_DB_CONNECTION (default localhost/postgres).
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    static readonly string DbServer = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                                    ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres";
    readonly string _database = $"dataimport_test_{Guid.NewGuid():N}"[..30];
    readonly string _storage = Path.Combine(Path.GetTempPath(), $"dataimport-test-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", $"{DbServer};Database={_database}");
        builder.UseSetting("Import:StoragePath", _storage);
        builder.UseSetting("Import:BatchSize", "100"); // force several batches per file
        builder.UseSetting("Import:MaxConcurrentJobs", "4");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection($"{DbServer};Database=postgres");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_database} WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
        if (Directory.Exists(_storage)) Directory.Delete(_storage, true);
    }
}

public class ImportApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    readonly HttpClient _client = factory.CreateClient();

    async Task<ImportJobDto> UploadAsync(string content, string fileName = "customers.csv")
    {
        var response = await PostFileAsync(content, fileName);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = (await response.Content.ReadFromJsonAsync<ImportJobDto>(Json))!;
        Assert.Equal(ImportStatus.Pending, job.Status);
        return job;
    }

    Task<HttpResponseMessage> PostFileAsync(string content, string fileName)
    {
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return _client.PostAsync("/api/imports", new MultipartFormDataContent { { file, "file", fileName } });
    }

    async Task<ImportJobDto> WaitAsync(Guid id)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            var job = (await _client.GetFromJsonAsync<ImportJobDto>($"/api/imports/{id}", Json))!;
            if (job.Status is not (ImportStatus.Pending or ImportStatus.Processing)) return job;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Job {id} still {job.Status}");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task Valid_invalid_and_duplicate_rows_are_separated()
    {
        var lines = Enumerable.Range(1, 250).Select(i => TestData.Line(i)).ToList(); // rows 2..251
        lines.Add("X1,Ali,Veli,10000000146,not-an-email,,1990-01-01,2024-01-01");                 // row 252
        lines.Add("X2,Ali,Veli,12345678951,ali@example.com,,1990-01-01,2024-01-01");              // row 253
        lines.Add($"X3,Ali,Veli,{TestData.NationalId(5)},x3@example.com,,1990-01-01,2024-01-01"); // row 254: dup of row 6 (earlier batch)
        lines.Add($"C250,Ali,Veli,10000000146,x4@example.com,,1990-01-01,2024-01-01");           // row 255: dup of row 251 (same batch)

        var job = await WaitAsync((await UploadAsync(TestData.Csv(lines))).Id);

        Assert.Equal(ImportStatus.PartiallyCompleted, job.Status);
        Assert.Equal(254, job.TotalRows);
        Assert.Equal(254, job.ProcessedRows);
        Assert.Equal(250, job.SuccessRows);
        Assert.Equal(2, job.ErrorRows);
        Assert.Equal(2, job.DuplicateRows);
        Assert.NotNull(job.StartedAt);
        Assert.NotNull(job.FinishedAt);
        Assert.Equal(100, job.Summary.ProgressPercent);

        var errors = (await _client.GetFromJsonAsync<PagedResult<ImportErrorDto>>($"/api/imports/{job.Id}/errors", Json))!;
        Assert.Equal(4, errors.TotalCount);
        Assert.Equal([252, 253, 254, 255], errors.Items.Select(e => e.RowNumber));
        Assert.Contains("Email format is invalid", errors.Items[0].Message);
        Assert.Contains("National ID is not a valid", errors.Items[1].Message);
        Assert.Equal(ImportErrorType.Duplicate, errors.Items[2].ErrorType);
        Assert.Contains("Duplicate of row 6 in this file", errors.Items[2].Message);
        Assert.Contains("Duplicate of row 251 in this file", errors.Items[3].Message);
        Assert.StartsWith("X1,Ali,Veli", errors.Items[0].RawData);

        var duplicatesOnly = (await _client.GetFromJsonAsync<PagedResult<ImportErrorDto>>($"/api/imports/{job.Id}/errors?type=Duplicate", Json))!;
        Assert.Equal(2, duplicatesOnly.TotalCount);

        var export = await _client.GetAsync($"/api/imports/{job.Id}/errors/export");
        Assert.Equal("text/csv", export.Content.Headers.ContentType?.MediaType);
        var csvLines = (await export.Content.ReadAsStringAsync()).TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, csvLines.Length);
        Assert.StartsWith("Row Number,Error Type,Message,Raw Data", csvLines[0]);
        Assert.StartsWith("252,Validation,", csvLines[1]);
    }

    [Fact]
    public async Task Reuploaded_records_are_detected_as_existing_customers()
    {
        var csv = TestData.Csv(Enumerable.Range(1000, 10).Select(i => TestData.Line(i)));

        var first = await WaitAsync((await UploadAsync(csv)).Id);
        Assert.Equal(ImportStatus.Completed, first.Status);
        Assert.Equal(10, first.SuccessRows);

        var second = await WaitAsync((await UploadAsync(csv)).Id);
        Assert.Equal(ImportStatus.Failed, second.Status);
        Assert.Equal(0, second.SuccessRows);
        Assert.Equal(10, second.DuplicateRows);
        var errors = (await _client.GetFromJsonAsync<PagedResult<ImportErrorDto>>($"/api/imports/{second.Id}/errors", Json))!;
        Assert.All(errors.Items, e => Assert.Contains("already exists in database", e.Message));
    }

    [Fact]
    public async Task Concurrent_files_with_overlapping_records_stay_consistent()
    {
        var shared = Enumerable.Range(4000, 100).Select(i => TestData.Line(i)).ToList();
        var a = TestData.Csv(Enumerable.Range(2000, 500).Select(i => TestData.Line(i)).Concat(shared));
        var b = TestData.Csv(Enumerable.Range(3000, 500).Select(i => TestData.Line(i)).Concat(shared));

        var uploads = await Task.WhenAll(UploadAsync(a, "a.csv"), UploadAsync(b, "b.csv"));
        var jobs = await Task.WhenAll(uploads.Select(j => WaitAsync(j.Id)));

        Assert.Equal(1100, jobs.Sum(j => j.SuccessRows)); // each shared record imported exactly once
        Assert.Equal(100, jobs.Sum(j => j.DuplicateRows));
        Assert.All(jobs, j => Assert.Equal(600, j.ProcessedRows));
    }

    [Fact]
    public async Task Rejects_invalid_uploads()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await PostFileAsync(TestData.Csv([TestData.Line(1)]), "data.txt")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostFileAsync("Id,Name\n1,Ali", "data.csv")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostFileAsync("", "data.csv")).StatusCode);
    }

    [Fact]
    public async Task Header_only_file_fails_and_history_lists_it()
    {
        var job = await WaitAsync((await UploadAsync(TestData.Header + "\n", "empty.csv")).Id);
        Assert.Equal(ImportStatus.Failed, job.Status);
        Assert.Equal("File contains no data rows", job.FailureReason);

        var list = (await _client.GetFromJsonAsync<PagedResult<ImportJobDto>>("/api/imports?pageSize=100", Json))!;
        Assert.Contains(list.Items, j => j.Id == job.Id && j.FileName == "empty.csv");

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/imports/{Guid.NewGuid()}")).StatusCode);
    }
}
