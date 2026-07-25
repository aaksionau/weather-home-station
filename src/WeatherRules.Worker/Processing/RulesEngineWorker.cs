using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Options;
using Weather.Contracts.Kafka;
using Weather.Contracts.Types;
using WeatherRules.Worker.Configuration;
using WeatherRules.Worker.Metrics;
using WeatherRules.Worker.Persistence;
using WeatherRules.Worker.Services;

namespace WeatherRules.Worker.Processing;

public class RulesEngineWorker : BackgroundService
{
    private readonly KafkaOptions _kafkaOptions;
    private readonly AlertingOptions _alertingOptions;
    private readonly RulesRepository _rulesRepository;
    private readonly AlertRepository _alertRepository;
    private readonly ReadingRepository _readingRepository;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<RulesEngineWorker> _logger;
    private readonly IConsumer<string, string> _consumer;
    private readonly IProducer<string, string> _producer;

    public RulesEngineWorker(
        IOptions<KafkaOptions> kafkaOptions,
        IOptions<AlertingOptions> alertingOptions,
        RulesRepository rulesRepository,
        AlertRepository alertRepository,
        ReadingRepository readingRepository,
        ILoggerFactory loggerFactory,
        ILogger<RulesEngineWorker> logger)
    {
        _kafkaOptions = kafkaOptions.Value;
        _alertingOptions = alertingOptions.Value;
        _rulesRepository = rulesRepository;
        _alertRepository = alertRepository;
        _readingRepository = readingRepository;
        _loggerFactory = loggerFactory;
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

        ReadingProcessor readingProcessor;
        try
        {
            var workflows = await _rulesRepository.LoadWorkflowsAsync(stoppingToken);
            var evaluator = new WeatherRuleEvaluator(workflows);
            var alertDispatcher = new AlertDispatcher(
                new AlertCooldownResolver(_alertingOptions),
                _alertRepository,
                _producer,
                _kafkaOptions.AlertsTopic,
                _loggerFactory.CreateLogger<AlertDispatcher>());
            readingProcessor = new ReadingProcessor(evaluator, _readingRepository, alertDispatcher);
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

                await readingProcessor.ProcessAsync(reading, correlationId, stoppingToken);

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
