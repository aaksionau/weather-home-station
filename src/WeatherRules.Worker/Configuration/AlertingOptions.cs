namespace WeatherRules.Worker.Configuration;

public class AlertingOptions
{
    public const string SectionName = "Alerting";

    public int CooldownMinutes { get; set; } = 30;
}
