using Weather.Contracts.Enums;
using Weather.Contracts.Types;

namespace WeatherGateway.API.Models;

public record WeatherReading(
    string StationId,
    double Temperature,
    double Humidity,
    double? Pressure,
    DateTimeOffset Timestamp,
    double? Co2 = null)
{
    public WeatherReadingEvent ToEvent(StationLocation location) =>
        new(StationId, location, Temperature, Humidity, Pressure, Timestamp, Co2);
}
