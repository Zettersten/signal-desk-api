using System.Text.Json.Serialization;
using FastEndpoints;
using FastEndpoints.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http.Resilience;
using Scalar.AspNetCore;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Data;
using SignalDesk.Api.AI;
using SignalDesk.Api.Ingestion;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using SignalDesk.Api.Monitoring;

var builder = WebApplication.CreateBuilder(args);
if (builder.Environment.IsDevelopment()) builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true);
builder.Configuration.AddEnvironmentVariables();
builder.Services.Configure<DeskOptions>(builder.Configuration.GetSection("Desk"));
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection("AiServices"));
var desk = builder.Configuration.GetSection("Desk").Get<DeskOptions>() ?? new();
if (desk.Mode is not "live") throw new InvalidOperationException("Desk:Mode must be live.");
var database = DatabaseConfiguration.Register(builder, desk);
builder.Services.AddSingleton(database);
builder.Services.AddSingleton<DatabaseReadiness>();
if (!database.Configured && (desk.EnableCollectors || desk.EnableLiveAi))
    throw new InvalidOperationException("Configure hosted PostgreSQL before enabling live features.");
if (!builder.Environment.IsEnvironment("Testing"))
    LiveConfiguration.Validate(desk, builder.Configuration.GetSection("AiServices").Get<AiOptions>() ?? new(), builder.Configuration);
using var databaseLock = database.LocalSqlite && builder.Environment.IsDevelopment()
    ? new FileStream(database.DatabasePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
    : null;
if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor();
    if (database.Configured)
    {
        builder.Services.AddSingleton<OperationsSnapshotReader>();
        builder.Services.AddHostedService<OperationsMonitor>();
    }
}
builder.Services.AddSingleton<CatalogStore>();
builder.Services.AddSingleton<ProfileEnrichment>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AiLedger>();
builder.Services.AddSingleton<AiServiceCatalog>();
builder.Services.AddHttpClient<ISearchService, PerplexitySearchService>(c => c.Timeout = TimeSpan.FromSeconds(30))
    .RemoveAllLoggers().AddStandardResilienceHandler(o =>
    {
        o.Retry.DisableForUnsafeHttpMethods();
        o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);
        o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(25);
        o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
    });
builder.Services.AddHttpClient<IDecisionService, TypeSafeDecisionService>(c => c.Timeout = TimeSpan.FromSeconds(30))
    .RemoveAllLoggers().AddStandardResilienceHandler(o =>
    {
        o.Retry.DisableForUnsafeHttpMethods();
        o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);
        o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(25);
        o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
    });
builder.Services.AddSingleton<IIntelligenceModel, OpenAiServices>();
builder.Services.AddSingleton<SafeFetcher>();
builder.Services.AddSingleton<ArticleImages>();
builder.Services.AddSingleton<IArticleImageFetcher>(services => services.GetRequiredService<SafeFetcher>());
builder.Services.AddSingleton<ISourceFetcher>(services => services.GetRequiredService<SafeFetcher>());
builder.Services.AddSingleton<PublicationService>();
builder.Services.AddTransient<IntelligenceOrchestrator>();
builder.Services.AddTransient<SourceCollector>();
builder.Services.AddSingleton<RunQueue>();
builder.Services.AddHostedService<CollectionScheduler>();
builder.Services.AddSingleton<AnalysisQueue>();
builder.Services.AddTransient<AnalysisProcessor>();
builder.Services.AddTransient<SectorReviewRecovery>();
builder.Services.AddHostedService<AnalysisScheduler>();
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 1_000_000);
builder.Services.AddFastEndpoints().AddJobQueues<JobRecord, JobStorage>().OpenApiDocument(o =>
{
    o.DocumentName = "v1";
    o.Title = "Signal Desk API";
    o.Version = "v1";
    o.EnableJWTBearerAuth = false;
    o.ConfigureOpenApi = options => options
        .AddSchemaTransformer(ContractSchemas.TransformAsync)
        .AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Description = """
                Signal Desk turns public satellite-industry news into attributed, reviewed signals about competitors.

                **Data:** the API serves stored live records only. Paid AI calls run only when they are explicitly enabled and configured.

                **Typical workflow**
                1. Read the catalog: `GET /v1/catalog`, or search with `GET /v1/signals`.
                2. Approve a source: `PATCH /v1/sources/{id}`.
                3. Collect: `POST /v1/ingestion/runs`, then poll `GET /v1/ingestion/runs/{id}`.
                4. Review held items: `GET /v1/review/items`, then `POST /v1/review/items/{id}/decision`.
                5. Analyse: `POST /v1/briefs`.
                6. Watch spend: `GET /v1/ai/executions`.

                **Authentication:** none. Endpoints are public, so run the API on a trusted network only.

                **Errors:** responses use RFC 9457 problem details. Validation errors list the failing fields.
                """;
            return Task.CompletedTask;
        });
});
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(desk.AllowedOrigins)
    .WithMethods("GET", "POST", "PATCH").WithHeaders("Content-Type", "If-None-Match")
    .WithExposedHeaders("ETag")));

var app = builder.Build();
var initializeOnly = args.Contains("--initialize-database", StringComparer.Ordinal);
if (database.Configured && (database.LocalSqlite || desk.InitializeDatabase || initializeOnly))
{
    await DatabaseInitialization.InitializeAsync(app.Services, builder.Configuration, desk, database,
        builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"), CancellationToken.None);
    app.Logger.LogInformation("Database initialized for {Mode} mode", desk.Mode);
}
if (initializeOnly)
{
    if (!database.Configured) throw new InvalidOperationException("Configure a database before initializing it.");
    return;
}
var enrichmentIndex = Array.IndexOf(args, "--enrich-profiles");
if (args.Contains("--backfill-article-images", StringComparer.Ordinal))
{
    await app.Services.GetRequiredService<ArticleImages>().BackfillAsync(CancellationToken.None, args.Contains("--refresh-image-text", StringComparer.Ordinal));
    return;
}
if (enrichmentIndex >= 0)
{
    if (enrichmentIndex + 1 >= args.Length) throw new InvalidOperationException("Supply an enrichment manifest path.");
    var json = await File.ReadAllTextAsync(args[enrichmentIndex + 1]);
    var result = await app.Services.GetRequiredService<ProfileEnrichment>().ImportAsync(json,
        args.Contains("--apply", StringComparer.Ordinal), CancellationToken.None);
    Console.WriteLine(SignalDesk.Api.Contracts.Wire.Encode(result));
    return;
}
if (database.Configured && !await app.Services.GetRequiredService<DatabaseReadiness>().CheckAsync(CancellationToken.None))
    throw new InvalidOperationException("Initialize the database and verify Desk:Mode before starting the API.");
app.Use(async (context, next) =>
{
    try
    {
        if (!database.Configured && context.Request.Path.StartsWithSegments("/v1", StringComparison.OrdinalIgnoreCase))
            throw new ApiException(503, "Hosted PostgreSQL is not configured.");
        await next(context);
    }
    catch (ApiException error)
    {
        await Results.Problem(statusCode: error.Status, title: error.Message).ExecuteAsync(context);
    }
    catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
    {
        await Results.Problem(statusCode: 504, title: "Operation timed out.").ExecuteAsync(context);
    }
    catch (Exception error) when (error is not OperationCanceledException)
    {
        app.Logger.LogError("Request failed with {ErrorType}; trace {TraceId}", error.GetType().Name, context.TraceIdentifier);
        await Results.Problem(statusCode: 500, title: "An internal error occurred.").ExecuteAsync(context);
    }
});
app.UseStaticFiles();
app.UseCors();
app.MapGet("/media/articles/{id}.jpg", async (string id, IDbContextFactory<DeskDb> factory, CancellationToken ct) =>
{
    await using var db = await factory.CreateDbContextAsync(ct);
    var jpeg = await db.ArticleImages.Where(x => x.DocumentId == id &&
        (db.Signals.Any(s => s.DocumentId == id) || db.SectorSignals.Any(s => s.DocumentId == id))).Select(x => x.Jpeg).SingleOrDefaultAsync(ct);
    return jpeg is null ? Results.NotFound() : Results.File(jpeg, "image/jpeg");
}).AllowAnonymous();
app.UseFastEndpoints(o =>
{
    o.Serializer.Options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    o.Errors.UseProblemDetails();
    o.Endpoints.Configurator = ep => ep.DontAutoTag();
});
app.MapGet("/health/live", () => Results.Ok(new { status = "alive" })).AllowAnonymous().WithTags("Health");
app.MapGet("/health/ready", async (DatabaseReadiness readiness, CancellationToken ct) =>
{
    return await readiness.CheckAsync(ct)
        ? Results.Ok(new { status = "ready", mode = desk.Mode })
        : Results.Problem(statusCode: 503, title: "Database is unavailable, uninitialized, or has a different dataset mode.");
}).AllowAnonymous().WithTags("Health");
app.MapOpenApi().AllowAnonymous();
app.MapScalarApiReference(o => o.WithTitle("Signal Desk API").AddDocument("v1").DisableAgent()).AllowAnonymous();
app.MapGet("/", () => Results.Redirect("/scalar/v1")).AllowAnonymous();
if (database.Configured && desk.EnableCollectors)
    app.UseJobQueues(o => { o.MaxConcurrency = 1; o.ExecutionTimeLimit = TimeSpan.FromMinutes(5); });
app.Run();

public partial class Program;
