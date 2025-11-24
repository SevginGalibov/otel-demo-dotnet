using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OpenTelemetry.Metrics;
using OpenTelemetry.Logs;
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

// ----------------------------------
// LOGGING -> OTEL -> COLLECTOR
// ----------------------------------
builder.Logging.ClearProviders();
builder.Logging.AddOpenTelemetry(options =>
{
    options.IncludeFormattedMessage = true;
    options.IncludeScopes = true;

    options.AddOtlpExporter(otlp =>
    {
        otlp.Endpoint = new Uri("http://otelcol.demo.svc:4317");
    });
});

// ----------------------------------
// MongoDB Instrumentation
// ----------------------------------
var mongoSettings = MongoClientSettings.FromConnectionString(
    "mongodb://mongo-mongodb.demo.svc.cluster.local:27017"
);

mongoSettings.ClusterConfigurator = cb =>
{
    cb.Subscribe<CommandStartedEvent>(e =>
    {
        Activity.Current?.AddTag("db.system", "mongodb");
        Activity.Current?.AddTag("db.operation", e.CommandName);
        Activity.Current?.AddTag("db.statement", e.Command.ToString());
    });
};

builder.Services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoSettings));


// ----------------------------------
// OPENTELEMETRY PIPELINE
// ----------------------------------
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("demo-api"))
    .WithMetrics(m =>
    {
        m.AddAspNetCoreInstrumentation();
        m.AddHttpClientInstrumentation();
        m.AddRuntimeInstrumentation();   // ✔ doğru yerde

        m.AddOtlpExporter(otlp =>
        {
            otlp.Endpoint = new Uri("http://otelcol.demo.svc:4317");
        });
    })
    .WithTracing(t =>
    {
        t.AddAspNetCoreInstrumentation();
        t.AddHttpClientInstrumentation();

        // MongoDB Trace Source
        t.AddSource("MongoDB.Driver.Core.Extensions.DiagnosticSources");

        t.AddOtlpExporter(otlp =>
        {
            otlp.Endpoint = new Uri("http://otelcol.demo.svc:4317");
        });
    });

var app = builder.Build();

// TEST ROUTES -----------------------

app.MapGet("/", () => "OpenTelemetry Demo API is running!");

app.MapGet("/mongo-test", async (IMongoClient mongo) =>
{
    var db = mongo.GetDatabase("demo");
    var col = db.GetCollection<dynamic>("logs");

    await col.InsertOneAsync(new { message = "Inserted!", ts = DateTime.UtcNow });

    return "Inserted document into MongoDB";
});

// -----------------------------------

app.Run();
