using Weather.Contracts.Enums;
using Weather.Contracts.Types;
using WeatherRules.Worker.Metrics;
using WeatherRules.Worker.Persistence;
using WeatherRules.Worker.Services;

namespace WeatherRules.Worker.Processing;

// Owns evaluating a single reading against the rule set and handing off any
// triggered alerts to the dispatcher.
public class ReadingProcessor
{
    private readonly WeatherRuleEvaluator _evaluator;
    private readonly ReadingRepository _readingRepository;
    private readonly AlertDispatcher _alertDispatcher;

    public ReadingProcessor(
        WeatherRuleEvaluator evaluator,
        ReadingRepository readingRepository,
        AlertDispatcher alertDispatcher)
    {
        _evaluator = evaluator;
        _readingRepository = readingRepository;
        _alertDispatcher = alertDispatcher;
    }

    public async Task ProcessAsync(EnrichedWeatherReading reading, string correlationId, CancellationToken cancellationToken)
    {
        var otherInsideReading = reading.Location == StationLocation.Inside
            ? await _readingRepository.GetLatestOtherInsideReadingAsync(reading.StationId, cancellationToken)
            : null;
        var indoorTempComparison = IndoorTemperatureComparer.Compare(reading, otherInsideReading);

        var alerts = await _evaluator.EvaluateAsync(reading, indoorTempComparison, cancellationToken);

        WeatherRulesMetrics.ReadingsEvaluated.Add(1, new KeyValuePair<string, object?>("station_id", reading.StationId));

        foreach (var alert in alerts)
        {
            await _alertDispatcher.DispatchAsync(alert, correlationId, cancellationToken);
        }
    }
}
