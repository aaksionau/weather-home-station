namespace WeatherRules.Worker.Models;

public record LatestReading(double Temperature, DateTimeOffset Timestamp);
