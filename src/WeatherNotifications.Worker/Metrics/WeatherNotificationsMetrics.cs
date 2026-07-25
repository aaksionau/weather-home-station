using System.Diagnostics.Metrics;

namespace WeatherNotifications.Worker.Metrics;

public static class WeatherNotificationsMetrics
{
    public const string MeterName = "WeatherNotifications.Worker";

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> AlertsNotified = Meter.CreateCounter<long>(
        "weather_alerts_notified_total",
        description: "Alerts consumed from weather.alerts and handed to notification delivery.");

    public static readonly Counter<long> NotificationFailures = Meter.CreateCounter<long>(
        "weather_notification_failures_total",
        description: "Alerts that failed to deserialize or dispatch for notification.");
}
