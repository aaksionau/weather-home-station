using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;
using Weather.Contracts.Types;
using WeatherNotifications.Worker.Configuration;

namespace WeatherNotifications.Worker.Services;

public class SmsNotifier
{
    private readonly SmsOptions _options;
    private readonly ILogger<SmsNotifier> _logger;

    public SmsNotifier(IOptions<SmsOptions> options, ILogger<SmsNotifier> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task NotifyAsync(Alert alert, CancellationToken cancellationToken)
    {
        if (!_options.Enabled || _options.RecipientNumbers.Count == 0)
        {
            return;
        }

        using var client = new SmtpClient(_options.SmtpHost, _options.SmtpPort)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(_options.SmtpUsername, _options.SmtpPassword)
        };

        var body = $"[{alert.Severity}] {alert.StationId}: {alert.Message}";

        foreach (var number in _options.RecipientNumbers)
        {
            using var message = new MailMessage(_options.SmtpUsername, $"{number}@{_options.GatewayDomain}")
            {
                Subject = string.Empty,
                Body = body
            };

            try
            {
                await client.SendMailAsync(message, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to send SMS notification to {Number} for alert {RuleName} on station {StationId}",
                    number, alert.RuleName, alert.StationId);
            }
        }
    }
}
