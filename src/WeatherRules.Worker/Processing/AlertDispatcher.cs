using System.Text.Json;
using Confluent.Kafka;
using Weather.Contracts.Kafka;
using Weather.Contracts.Types;
using WeatherRules.Worker.Metrics;
using WeatherRules.Worker.Persistence;
using WeatherRules.Worker.Services;

namespace WeatherRules.Worker.Processing;

// Owns everything that happens to a single triggered alert: cooldown
// suppression, persistence, and publishing to the weather.alerts topic
// (downstream consumers, e.g. the notifications worker, handle delivery).
public class AlertDispatcher
{
    private readonly AlertCooldownResolver _cooldownResolver;
    private readonly AlertRepository _alertRepository;
    private readonly IProducer<string, string> _producer;
    private readonly string _alertsTopic;
    private readonly ILogger<AlertDispatcher> _logger;

    public AlertDispatcher(
        AlertCooldownResolver cooldownResolver,
        AlertRepository alertRepository,
        IProducer<string, string> producer,
        string alertsTopic,
        ILogger<AlertDispatcher> logger)
    {
        _cooldownResolver = cooldownResolver;
        _alertRepository = alertRepository;
        _producer = producer;
        _alertsTopic = alertsTopic;
        _logger = logger;
    }

    public async Task DispatchAsync(Alert alert, string correlationId, CancellationToken cancellationToken)
    {
        var cooldown = _cooldownResolver.GetCooldown(alert.RuleName);
        var lastTriggeredAt = await _alertRepository.GetLastTriggeredAtAsync(
            alert.StationId, alert.RuleName, cancellationToken);
        if (lastTriggeredAt is not null && alert.TriggeredAt - lastTriggeredAt < cooldown)
        {
            _logger.LogDebug(
                "Suppressing alert for station {StationId}: {RuleName} still within {CooldownMinutes}m cooldown",
                alert.StationId, alert.RuleName, cooldown.TotalMinutes);
            return;
        }

        await _alertRepository.InsertAsync(alert, cancellationToken);

        var producedMessage = new Message<string, string>
        {
            Key = alert.StationId,
            Value = JsonSerializer.Serialize(alert),
            Headers = new Headers()
        };
        CorrelationIdHeader.Set(producedMessage.Headers, correlationId);

        await _producer.ProduceAsync(_alertsTopic, producedMessage, cancellationToken);

        WeatherRulesMetrics.AlertsTriggered.Add(1,
            new KeyValuePair<string, object?>("station_id", alert.StationId),
            new KeyValuePair<string, object?>("severity", alert.Severity));

        _logger.LogInformation(
            "Alert triggered for station {StationId}: {RuleName} ({Severity}), correlation {CorrelationId}",
            alert.StationId, alert.RuleName, alert.Severity, correlationId);
    }
}
