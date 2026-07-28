using System.Text.Json;
using RulesEngine.Models;
using Weather.Contracts.Enums;
using Weather.Contracts.Types;
using WeatherRules.Worker.Models;
using WeatherRules.Worker.Services;

namespace WeatherRules.Worker.Tests;

// Exercises WeatherRuleEvaluator against the actual weather-alert-rules.json
// shipped with the worker, so a change to the rules file is caught here
// instead of only being noticed in production.
public class WeatherRuleEvaluatorTests
{
    private static readonly WeatherRuleEvaluator Evaluator = CreateEvaluator();
    private static readonly IndoorTemperatureComparison NoComparison = new(HasOtherReading: false, TemperatureDifference: 0);

    private static WeatherRuleEvaluator CreateEvaluator()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "weather-alert-rules.json"));
        var workflows = JsonSerializer.Deserialize<List<Workflow>>(json)
            ?? throw new InvalidOperationException("Failed to load test rules file.");
        return new WeatherRuleEvaluator(workflows);
    }

    private static EnrichedWeatherReading Reading(
        StationLocation location,
        double temperature = 70,
        double humidity = 40,
        double pressure = 1015,
        double heatIndex = 70,
        string stationId = "outside_01",
        double? co2 = null) =>
        new(
            stationId,
            location,
            temperature,
            humidity,
            pressure,
            DewPoint: 50,
            heatIndex,
            AbsoluteHumidity: 10,
            VaporPressureDeficit: 1,
            Timestamp: DateTimeOffset.Parse("2026-07-21T12:00:00Z"),
            ProcessedAt: DateTimeOffset.UtcNow,
            Co2: co2);

    [Fact]
    public async Task EvaluateAsync_CalmConditions_TriggersNoAlerts()
    {
        var alerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Outside), NoComparison, CancellationToken.None);

        Assert.Empty(alerts);
    }

    [Theory]
    [InlineData(89.9, false)]
    [InlineData(90.0, true)]
    public void OutsideHighTemperatureThreshold_IsInclusiveAtNinety(double temperature, bool shouldTrigger) =>
        AssertTriggers(Reading(StationLocation.Outside, temperature: temperature), "HighTemperatureAlertOutside", shouldTrigger);

    [Theory]
    [InlineData(75.9, false)]
    [InlineData(76.0, true)]
    public void InsideHighTemperatureThreshold_IsInclusiveAtSeventySix(double temperature, bool shouldTrigger) =>
        AssertTriggers(Reading(StationLocation.Inside, temperature: temperature), "HighTemperatureAlertInside", shouldTrigger);

    [Fact]
    public async Task FreezingTemperatureInside_UsesCriticalSeverity()
    {
        var alerts = await Evaluator.EvaluateAsync(
            Reading(StationLocation.Inside, temperature: 40), NoComparison, CancellationToken.None);

        var alert = Assert.Single(alerts);
        Assert.Equal("FreezingTemperatureAlertInside", alert.RuleName);
        Assert.Equal("Critical", alert.Severity);
        Assert.Equal("Indoor temperature is at or below 45F, indicating possible heating failure or burst-pipe risk.", alert.Message);
    }

    [Fact]
    public async Task FreezingTemperatureOutside_UsesWarningSeverity()
    {
        var alerts = await Evaluator.EvaluateAsync(
            Reading(StationLocation.Outside, temperature: 20), NoComparison, CancellationToken.None);

        var alert = Assert.Single(alerts);
        Assert.Equal("FreezingTemperatureAlertOutside", alert.RuleName);
        Assert.Equal("Warning", alert.Severity);
    }

    [Fact]
    public void HighTemperature_DoesNotCrossLocations()
    {
        // Outside-only rule must not fire for an Inside reading, even though the
        // temperature would clear the Outside threshold.
        AssertTriggers(Reading(StationLocation.Inside, temperature: 95), "HighTemperatureAlertOutside", false);
    }

    [Fact]
    public async Task LowPressureAlert_FiresRegardlessOfLocation()
    {
        var alerts = await Evaluator.EvaluateAsync(
            Reading(StationLocation.Inside, pressure: 995), NoComparison, CancellationToken.None);

        Assert.Contains(alerts, a => a.RuleName == "LowPressureAlert");
    }

    [Fact]
    public async Task LowPressureAlert_DoesNotFireWhenPressureIsZero()
    {
        // Stations without a barometric sensor (e.g. SCD40) send Pressure = 0 as
        // a sentinel for "not measured", which must not read as a low-pressure alert.
        var alerts = await Evaluator.EvaluateAsync(
            Reading(StationLocation.Inside, pressure: 0), NoComparison, CancellationToken.None);

        Assert.DoesNotContain(alerts, a => a.RuleName == "LowPressureAlert");
    }

    [Fact]
    public async Task StormyOutsideConditions_TriggersAllMatchingRulesIndependently()
    {
        var reading = Reading(
            StationLocation.Outside,
            temperature: 95,
            humidity: 95,
            pressure: 995,
            heatIndex: 105,
            stationId: "outside_02");

        var alerts = await Evaluator.EvaluateAsync(reading, NoComparison, CancellationToken.None);

        var ruleNames = alerts.Select(a => a.RuleName).ToList();
        Assert.Contains("HighTemperatureAlertOutside", ruleNames);
        Assert.Contains("HeatIndexDangerAlertOutside", ruleNames);
        Assert.Contains("HighHumidityAlertOutside", ruleNames);
        Assert.Contains("LowPressureAlert", ruleNames);
        Assert.Equal(4, alerts.Count);
        Assert.All(alerts, a => Assert.Equal("outside_02", a.StationId));
        Assert.All(alerts, a => Assert.Equal(reading.Timestamp, a.ReadingTimestamp));
    }

    [Fact]
    public async Task NoCo2Reading_TriggersNoCo2Alerts()
    {
        var alerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Inside, co2: null), NoComparison, CancellationToken.None);

        Assert.DoesNotContain(alerts, a => a.RuleName is "ElevatedCo2AlertInside" or "HighCo2AlertInside");
    }

    [Theory]
    [InlineData(999.9, false)]
    [InlineData(1000.0, true)]
    public void ElevatedCo2Threshold_IsInclusiveAtOneThousand(double co2, bool shouldTrigger) =>
        AssertTriggers(Reading(StationLocation.Inside, co2: co2), "ElevatedCo2AlertInside", shouldTrigger);

    [Theory]
    [InlineData(1999.9, false)]
    [InlineData(2000.0, true)]
    public void HighCo2Threshold_IsInclusiveAtTwoThousand(double co2, bool shouldTrigger) =>
        AssertTriggers(Reading(StationLocation.Inside, co2: co2), "HighCo2AlertInside", shouldTrigger);

    [Fact]
    public async Task HighCo2_DoesNotAlsoTriggerElevatedCo2()
    {
        var alerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Inside, co2: 2500), NoComparison, CancellationToken.None);

        Assert.Contains(alerts, a => a.RuleName == "HighCo2AlertInside");
        Assert.DoesNotContain(alerts, a => a.RuleName == "ElevatedCo2AlertInside");
    }

    [Fact]
    public async Task ElevatedCo2_UsesWarningSeverityAndHighCo2UsesCriticalSeverity()
    {
        var elevatedAlerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Inside, co2: 1500), NoComparison, CancellationToken.None);
        var elevatedAlert = Assert.Single(elevatedAlerts, a => a.RuleName == "ElevatedCo2AlertInside");
        Assert.Equal("Warning", elevatedAlert.Severity);

        var highAlerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Inside, co2: 3000), NoComparison, CancellationToken.None);
        var highAlert = Assert.Single(highAlerts, a => a.RuleName == "HighCo2AlertInside");
        Assert.Equal("Critical", highAlert.Severity);
    }

    [Fact]
    public async Task Co2_DoesNotTriggerForOutsideStations()
    {
        // The CO2 sensor is only fitted on the indoor station; an Outside reading
        // should never raise a CO2 alert even if the value is implausibly high.
        var alerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Outside, co2: 5000), NoComparison, CancellationToken.None);

        Assert.DoesNotContain(alerts, a => a.RuleName is "ElevatedCo2AlertInside" or "HighCo2AlertInside");
    }

    [Theory]
    [InlineData(4.9, false)]
    [InlineData(5.0, true)]
    public void IndoorTemperatureImbalanceThreshold_IsInclusiveAtFiveDegrees(double difference, bool shouldTrigger)
    {
        var comparison = new IndoorTemperatureComparison(HasOtherReading: true, TemperatureDifference: difference);

        AssertTriggers(Reading(StationLocation.Inside), "IndoorTemperatureImbalanceAlert", shouldTrigger, comparison);
    }

    [Fact]
    public async Task IndoorTemperatureImbalance_DoesNotTriggerWithoutAnOtherReading()
    {
        var alerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Inside), NoComparison, CancellationToken.None);

        Assert.DoesNotContain(alerts, a => a.RuleName == "IndoorTemperatureImbalanceAlert");
    }

    [Fact]
    public async Task IndoorTemperatureImbalance_DoesNotTriggerForOutsideStations()
    {
        // Only Inside stations are compared against each other; an Outside
        // reading has no "other floor" to be imbalanced against.
        var comparison = new IndoorTemperatureComparison(HasOtherReading: true, TemperatureDifference: 20);

        var alerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Outside), comparison, CancellationToken.None);

        Assert.DoesNotContain(alerts, a => a.RuleName == "IndoorTemperatureImbalanceAlert");
    }

    [Fact]
    public async Task IndoorTemperatureImbalance_UsesWarningSeverityAndMentionsMitigation()
    {
        var comparison = new IndoorTemperatureComparison(HasOtherReading: true, TemperatureDifference: 7);

        var alerts = await Evaluator.EvaluateAsync(Reading(StationLocation.Inside), comparison, CancellationToken.None);

        var alert = Assert.Single(alerts, a => a.RuleName == "IndoorTemperatureImbalanceAlert");
        Assert.Equal("Warning", alert.Severity);
        Assert.Contains("fan", alert.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertTriggers(
        EnrichedWeatherReading reading, string ruleName, bool shouldTrigger, IndoorTemperatureComparison? comparison = null)
    {
        var alerts = Evaluator.EvaluateAsync(reading, comparison ?? NoComparison, CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal(shouldTrigger, alerts.Any(a => a.RuleName == ruleName));
    }
}
