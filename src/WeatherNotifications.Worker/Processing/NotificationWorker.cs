using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Options;
using Weather.Contracts.Kafka;
using Weather.Contracts.Types;
using WeatherNotifications.Worker.Configuration;
using WeatherNotifications.Worker.Metrics;
using WeatherNotifications.Worker.Services;

namespace WeatherNotifications.Worker.Processing;

public class NotificationWorker : BackgroundService
{
    private readonly KafkaOptions _kafkaOptions;
    private readonly SmsNotifier _smsNotifier;
    private readonly ILogger<NotificationWorker> _logger;
    private readonly IConsumer<string, string> _consumer;

    public NotificationWorker(
        IOptions<KafkaOptions> kafkaOptions,
        SmsNotifier smsNotifier,
        ILogger<NotificationWorker> logger)
    {
        _kafkaOptions = kafkaOptions.Value;
        _smsNotifier = smsNotifier;
        _logger = logger;

        _consumer = KafkaClientFactory.CreateConsumer(_kafkaOptions.BootstrapServers, _kafkaOptions.ConsumerGroupId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _consumer.Subscribe(_kafkaOptions.AlertsTopic);

        _logger.LogInformation(
            "Notifications worker started: consuming {AlertsTopic} as group {GroupId}",
            _kafkaOptions.AlertsTopic, _kafkaOptions.ConsumerGroupId);

        while (!stoppingToken.IsCancellationRequested)
        {
            ConsumeResult<string, string>? consumeResult = null;
            Alert? alert = null;
            string? correlationId = null;
            try
            {
                consumeResult = _consumer.Consume(stoppingToken);
                if (consumeResult?.Message is null)
                {
                    continue;
                }

                correlationId = CorrelationIdHeader.TryGet(consumeResult.Message.Headers) ?? Guid.NewGuid().ToString();

                alert = JsonSerializer.Deserialize<Alert>(consumeResult.Message.Value)
                    ?? throw new InvalidOperationException("Received an empty alert.");

                await _smsNotifier.NotifyAsync(alert, stoppingToken);

                WeatherNotificationsMetrics.AlertsNotified.Add(1,
                    new KeyValuePair<string, object?>("station_id", alert.StationId));

                _logger.LogInformation(
                    "Notified for alert on station {StationId}: {RuleName} ({Severity}), correlation {CorrelationId}",
                    alert.StationId, alert.RuleName, alert.Severity, correlationId);

                _consumer.Commit(consumeResult);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Notifications worker stopping");
                break;
            }
            catch (Exception ex)
            {
                WeatherNotificationsMetrics.NotificationFailures.Add(1);
                _logger.LogError(ex,
                    "Failed to notify for alert on station {StationId} at {TopicPartitionOffset}, correlation {CorrelationId}",
                    alert?.StationId, consumeResult?.TopicPartitionOffset, correlationId);
            }
        }
    }

    public override void Dispose()
    {
        _consumer.Close();
        _consumer.Dispose();
        base.Dispose();
    }
}
