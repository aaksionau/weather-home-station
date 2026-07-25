using WeatherRules.Worker.Configuration;

namespace WeatherRules.Worker.Services;

// Most rules should share one cooldown, but a few need their own cadence
// (e.g. a once-a-day pressure alert vs. a temperature-imbalance alert that
// should re-notify every 6 hours), so overrides are keyed by rule name.
public class AlertCooldownResolver
{
    private readonly TimeSpan _defaultCooldown;
    private readonly IReadOnlyDictionary<string, TimeSpan> _overrides;

    public AlertCooldownResolver(AlertingOptions options)
    {
        _defaultCooldown = TimeSpan.FromMinutes(options.DefaultCooldownMinutes);
        _overrides = options.CooldownOverridesMinutes.ToDictionary(
            kvp => kvp.Key, kvp => TimeSpan.FromMinutes(kvp.Value));
    }

    public TimeSpan GetCooldown(string ruleName) =>
        _overrides.TryGetValue(ruleName, out var cooldown) ? cooldown : _defaultCooldown;
}
