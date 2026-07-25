using WeatherRules.Worker.Configuration;
using WeatherRules.Worker.Services;

namespace WeatherRules.Worker.Tests;

public class AlertCooldownResolverTests
{
    [Fact]
    public void GetCooldown_RuleWithoutOverride_UsesDefault()
    {
        var resolver = new AlertCooldownResolver(new AlertingOptions
        {
            DefaultCooldownMinutes = 1440,
            CooldownOverridesMinutes = new Dictionary<string, int> { ["IndoorTemperatureImbalanceAlert"] = 360 }
        });

        Assert.Equal(TimeSpan.FromMinutes(1440), resolver.GetCooldown("LowPressureAlert"));
    }

    [Fact]
    public void GetCooldown_RuleWithOverride_UsesOverride()
    {
        var resolver = new AlertCooldownResolver(new AlertingOptions
        {
            DefaultCooldownMinutes = 1440,
            CooldownOverridesMinutes = new Dictionary<string, int> { ["IndoorTemperatureImbalanceAlert"] = 360 }
        });

        Assert.Equal(TimeSpan.FromMinutes(360), resolver.GetCooldown("IndoorTemperatureImbalanceAlert"));
    }

    [Fact]
    public void GetCooldown_NoOverridesConfigured_AlwaysUsesDefault()
    {
        var resolver = new AlertCooldownResolver(new AlertingOptions { DefaultCooldownMinutes = 30 });

        Assert.Equal(TimeSpan.FromMinutes(30), resolver.GetCooldown("AnyRule"));
    }
}
