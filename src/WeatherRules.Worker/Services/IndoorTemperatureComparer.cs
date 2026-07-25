using Weather.Contracts.Enums;
using Weather.Contracts.Types;
using WeatherRules.Worker.Models;

namespace WeatherRules.Worker.Services;

public static class IndoorTemperatureComparer
{
    // The ESP32 stations report every 60s; anything older than this means the
    // other indoor station is offline, so its last known reading is too stale
    // to compare against.
    public static readonly TimeSpan FreshnessWindow = TimeSpan.FromMinutes(10);

    public static IndoorTemperatureComparison Compare(EnrichedWeatherReading reading, LatestReading? other)
    {
        if (reading.Location != StationLocation.Inside || other is null
            || (reading.Timestamp - other.Timestamp).Duration() > FreshnessWindow)
        {
            return new IndoorTemperatureComparison(HasOtherReading: false, TemperatureDifference: 0);
        }

        return new IndoorTemperatureComparison(HasOtherReading: true, reading.Temperature - other.Temperature);
    }
}
