using Weather.Contracts.Enums;
using Weather.Contracts.Types;
using WeatherRules.Worker.Models;
using WeatherRules.Worker.Services;

namespace WeatherRules.Worker.Tests;

public class IndoorTemperatureComparerTests
{
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.Parse("2026-07-25T12:00:00Z");

    private static EnrichedWeatherReading Reading(StationLocation location, double temperature, DateTimeOffset? timestamp = null) =>
        new(
            "inside_02",
            location,
            temperature,
            Humidity: 40,
            Pressure: 1015,
            DewPoint: 50,
            HeatIndex: temperature,
            AbsoluteHumidity: 10,
            VaporPressureDeficit: 1,
            Timestamp: timestamp ?? BaseTime,
            ProcessedAt: DateTimeOffset.UtcNow);

    [Fact]
    public void Compare_OutsideReading_NeverHasOtherReading()
    {
        var other = new LatestReading(Temperature: 65, BaseTime);

        var result = IndoorTemperatureComparer.Compare(Reading(StationLocation.Outside, 90), other);

        Assert.False(result.HasOtherReading);
    }

    [Fact]
    public void Compare_NoOtherReading_HasOtherReadingIsFalse()
    {
        var result = IndoorTemperatureComparer.Compare(Reading(StationLocation.Inside, 80), other: null);

        Assert.False(result.HasOtherReading);
    }

    [Fact]
    public void Compare_OtherReadingStale_HasOtherReadingIsFalse()
    {
        var other = new LatestReading(Temperature: 65, BaseTime - IndoorTemperatureComparer.FreshnessWindow - TimeSpan.FromSeconds(1));

        var result = IndoorTemperatureComparer.Compare(Reading(StationLocation.Inside, 80, BaseTime), other);

        Assert.False(result.HasOtherReading);
    }

    [Fact]
    public void Compare_OtherReadingWithinFreshnessWindow_ComputesDifference()
    {
        var other = new LatestReading(Temperature: 65, BaseTime - IndoorTemperatureComparer.FreshnessWindow);

        var result = IndoorTemperatureComparer.Compare(Reading(StationLocation.Inside, 80, BaseTime), other);

        Assert.True(result.HasOtherReading);
        Assert.Equal(15, result.TemperatureDifference);
    }

    [Fact]
    public void Compare_OtherReadingNewerThanCurrent_StillUsesAbsoluteFreshness()
    {
        var other = new LatestReading(Temperature: 70, BaseTime + TimeSpan.FromMinutes(2));

        var result = IndoorTemperatureComparer.Compare(Reading(StationLocation.Inside, 80, BaseTime), other);

        Assert.True(result.HasOtherReading);
        Assert.Equal(10, result.TemperatureDifference);
    }
}
