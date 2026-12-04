using DataImport.Data;
using DataImport.Processing;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Reflection;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ImportOptions>(builder.Configuration.GetSection("Import"));
// Connection string is read lazily so integration tests can override it.
builder.Services.AddDbContext<AppDbContext>((sp, o) => o
    .UseNpgsql(sp.GetRequiredService<IConfiguration>().GetConnectionString("Default"))
    .UseSnakeCaseNamingConvention());

builder.Services.AddScoped<ImportProcessor>();
builder.Services.AddSingleton<ImportQueue>();
builder.Services.AddHostedService<ImportWorker>();

// Upload size limit comes from Import:MaxFileSizeBytes (+1 MB for multipart overhead).
builder.Services.AddOptions<FormOptions>().Configure<IOptions<ImportOptions>>((f, i) => f.MultipartBodyLengthLimit = i.Value.MaxFileSizeBytes + (1 << 20));
builder.Services.AddOptions<KestrelServerOptions>().Configure<IOptions<ImportOptions>>((k, i) => k.Limits.MaxRequestBodySize = i.Value.MaxFileSizeBytes + (1 << 20));

builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "Customer Data Import API", Version = "v1" });
    c.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml"));
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program; // lets integration tests start the app 