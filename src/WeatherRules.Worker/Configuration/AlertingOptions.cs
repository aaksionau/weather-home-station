namespace WeatherRules.Worker.Configuration;

public class AlertingOptions
{
    public const string SectionName = "Alerting";

    public int DefaultCooldownMinutes { get; set; } = 30;

    public Dictionary<string, int> CooldownOverridesMinutes { get; set; } = new();
}
