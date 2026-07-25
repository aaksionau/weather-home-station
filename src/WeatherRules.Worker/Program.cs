using OpenTelemetry.Metrics;
using Weather.Contracts.Configuration;
using Weather.Shared;
using WeatherRules.Worker.Configuration;
using WeatherRules.Worker.Metrics;
using WeatherRules.Worker.Persistence;
using WeatherRules.Worker.Processing;

var builder = Host.CreateApplicationBuilder(args);

builder.Services
    .AddOptions<KafkaOptions>()
    .Bind(builder.Configuration.GetSection(KafkaOptions.SectionName))
    .ValidateOnStart();

builder.Services
    .AddOptions<PostgresOptions>()
    .Bind(builder.Configuration.GetSection(PostgresOptions.SectionName))
    .ValidateOnStart();

builder.Services
    .AddOptions<BlobStorageOptions>()
    .Bind(builder.Configuration.GetSection(BlobStorageOptions.SectionName))
    .ValidateOnStart();

builder.Services
    .AddOptions<AlertingOptions>()
    .Bind(builder.Configuration.GetSection(AlertingOptions.SectionName))
    .ValidateOnStart();

builder.Services.AddSingleton<RulesRepository>();
builder.Services.AddSingleton<AlertRepository>();
builder.Services.AddSingleton<ReadingRepository>();
builder.Services.AddHostedService<RulesEngineWorker>();

builder.AddWeatherObservability(metrics => metrics
    .AddMeter(WeatherRulesMetrics.MeterName));

var host = builder.Build();
host.Run();
