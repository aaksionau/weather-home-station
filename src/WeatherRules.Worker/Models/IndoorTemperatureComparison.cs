namespace WeatherRules.Worker.Models;

public record IndoorTemperatureComparison(bool HasOtherReading, double TemperatureDifference);
