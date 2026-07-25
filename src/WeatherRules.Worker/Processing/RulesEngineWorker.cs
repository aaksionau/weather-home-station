using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Options;
using Weather.Contracts.Enums;
using Weather.Contracts.Kafka;
using Weather.Contracts.Types;
using WeatherRules.Worker.Configuration;
using WeatherRules.Worker.Metrics;
using WeatherRules.Worker.Models;
using WeatherRules.Worker.Persistence;
using WeatherRules.Worker.Services;

namespace WeatherRules.Worker.Processing;

public class RulesEngineWorker : BackgroundService
{
    private readonly KafkaOptions _kafkaOptions;
    private readonly AlertCooldownResolver _cooldownResolver;
    private readonly RulesRepository _rulesRepository;
    private readonly AlertRepository _alertRepository;
    private readonly ReadingRepository _readingRepository;
    private readonly ILogger<RulesEngineWorker> _logger;
    private readonly IConsumer<string, string> _consumer;
    private readonly IProducer<string, string> _producer;

    public RulesEngineWorker(
        IOptions<KafkaOptions> kafkaOptions,
        IOptions<AlertingOptions> alertingOptions,
        RulesRepository rulesRepository,
        AlertRepository alertRepository,
        ReadingRepository readingRepository,
        ILogger<RulesEngineWorker> logger)
    {
        _kafkaOptions = kafkaOptions.Value;
        _cooldownResolver = new AlertCooldownResolver(alertingOptions.Value);
        _rulesRepository = rulesRepository;
        _alertRepository = alertRepository;
        _readingRepository = readingRepository;
        _logger = logger;

        _consumer = KafkaClientFactory.CreateConsumer(_kafkaOptions.BootstrapServers, _kafkaOptions.ConsumerGroupId);
        _producer = KafkaClientFactory.CreateProducer(_kafkaOptions.BootstrapServers);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _alertRepository.EnsureSchemaAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Failed to ensure database schema on startup");
            throw;
        }

        WeatherRuleEvaluator evaluator;
        try
        {
            var workflows = await _rulesRepository.LoadWorkflowsAsync(stoppingToken);
            evaluator = new WeatherRuleEvaluator(workflows);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Failed to load rule definitions from blob storage on startup");
            throw;
        }

        _consumer.Subscribe(_kafkaOptions.ProcessedTopic);

        _logger.LogInformation(
            "Rules engine started: consuming {ProcessedTopic} as group {GroupId}, publishing alerts to {AlertsTopic}",
            _kafkaOptions.ProcessedTopic, _kafkaOptions.ConsumerGroupId, _kafkaOptions.AlertsTopic);

        while (!stoppingToken.IsCancellationRequested)
        {
            ConsumeResult<string, string>? consumeResult = null;
            EnrichedWeatherReading? reading = null;
            string? correlationId = null;
            try
            {
                consumeResult = _consumer.Consume(stoppingToken);
                if (consumeResult?.Message is null)
                {
                    continue;
                }

                correlationId = CorrelationIdHeader.TryGet(consumeResult.Message.Headers) ?? Guid.NewGuid().ToString();

                reading = JsonSerializer.Deserialize<EnrichedWeatherReading>(consumeResult.Message.Value)
                    ?? throw new InvalidOperationException("Received an empty weather reading.");

                var otherInsideReading = reading.Location == StationLocation.Inside
                    ? await _readingRepository.GetLatestOtherInsideReadingAsync(reading.StationId, stoppingToken)
                    : null;
                var indoorTempComparison = IndoorTemperatureComparer.Compare(reading, otherInsideReading);

                var alerts = await evaluator.EvaluateAsync(reading, indoorTempComparison, stoppingToken);

                WeatherRulesMetrics.ReadingsEvaluated.Add(1, new KeyValuePair<string, object?>("station_id", reading.StationId));

                foreach (var alert in alerts)
                {
                    var cooldown = _cooldownResolver.GetCooldown(alert.RuleName);
                    var lastTriggeredAt = await _alertRepository.GetLastTriggeredAtAsync(
                        alert.StationId, alert.RuleName, stoppingToken);
                    if (lastTriggeredAt is not null && alert.TriggeredAt - lastTriggeredAt < cooldown)
                    {
                        _logger.LogDebug(
                            "Suppressing alert for station {StationId}: {RuleName} still within {CooldownMinutes}m cooldown",
                            alert.StationId, alert.RuleName, cooldown.TotalMinutes);
                        continue;
                    }

                    await _alertRepository.InsertAsync(alert, stoppingToken);

                    var producedMessage = new Message<string, string>
                    {
                        Key = alert.StationId,
                        Value = JsonSerializer.Serialize(alert),
                        Headers = new Headers()
                    };
                    CorrelationIdHeader.Set(producedMessage.Headers, correlationId);

                    await _producer.ProduceAsync(_kafkaOptions.AlertsTopic, producedMessage, stoppingToken);

                    WeatherRulesMetrics.AlertsTriggered.Add(1,
                        new KeyValuePair<string, object?>("station_id", alert.StationId),
                        new KeyValuePair<string, object?>("severity", alert.Severity));

                    _logger.LogInformation(
                        "Alert triggered for station {StationId}: {RuleName} ({Severity}), correlation {CorrelationId}",
                        alert.StationId, alert.RuleName, alert.Severity, correlationId);
                }

                _consumer.Commit(consumeResult);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Rules engine stopping");
                break;
            }
            catch (Exception ex)
            {
                WeatherRulesMetrics.EvaluationFailures.Add(1);
                _logger.LogError(ex,
                    "Failed to evaluate rules for station {StationId} at {TopicPartitionOffset}, correlation {CorrelationId}",
                    reading?.StationId, consumeResult?.TopicPartitionOffset, correlationId);
            }
        }
    }

    public override void Dispose()
    {
        _consumer.Close();
        _consumer.Dispose();
        _producer.Flush(TimeSpan.FromSeconds(10));
        _producer.Dispose();
        base.Dispose();
    }
}
