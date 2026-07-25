using Weather.Shared;
using WeatherNotifications.Worker.Configuration;
using WeatherNotifications.Worker.Metrics;
using WeatherNotifications.Worker.Processing;
using WeatherNotifications.Worker.Services;

var builder = Host.CreateApplicationBuilder(args);

builder.Services
    .AddOptions<KafkaOptions>()
    .Bind(builder.Configuration.GetSection(KafkaOptions.SectionName))
    .ValidateOnStart();

builder.Services
    .AddOptions<SmsOptions>()
    .Bind(builder.Configuration.GetSection(SmsOptions.SectionName))
    .ValidateOnStart();

builder.Services.AddSingleton<SmsNotifier>();
builder.Services.AddHostedService<NotificationWorker>();

builder.AddWeatherObservability(metrics => metrics
    .AddMeter(WeatherNotificationsMetrics.MeterName));

var host = builder.Build();
host.Run();
