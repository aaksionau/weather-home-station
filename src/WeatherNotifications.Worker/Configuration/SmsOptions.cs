namespace WeatherNotifications.Worker.Configuration;

public class SmsOptions
{
    public const string SectionName = "Sms";

    public bool Enabled { get; set; }

    public string SmtpHost { get; set; } = "smtp.gmail.com";

    public int SmtpPort { get; set; } = 587;

    public string SmtpUsername { get; set; } = string.Empty;

    public string SmtpPassword { get; set; } = string.Empty;

    public string GatewayDomain { get; set; } = "msg.fi.google.com";

    public List<string> RecipientNumbers { get; set; } = new();
}
