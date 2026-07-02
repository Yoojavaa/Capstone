using capsproject.Data;
using capsproject.Models;
using DriveWise.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Twilio;
using Twilio.Rest.Api.V2010.Account;
using Twilio.Types;

namespace capsproject.Services
{
    public class SmsAlertService
    {
        private readonly DriveWiseContext _db;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IConfiguration _config;
        private readonly ILogger<SmsAlertService> _logger;
        private static readonly Dictionary<Guid, DateTime> LastAlertTimes = new();

        public SmsAlertService(
            DriveWiseContext db,
            UserManager<ApplicationUser> userManager,
            IConfiguration config,
            ILogger<SmsAlertService> logger)
        {
            _db = db;
            _userManager = userManager;
            _config = config;
            _logger = logger;
        }

        public bool IsConfigured()
        {
            var sid = _config["Twilio:AccountSid"];
            var token = _config["Twilio:AuthToken"];
            var from = _config["Twilio:FromPhoneNumber"];
            return !string.IsNullOrWhiteSpace(sid) && !string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(from);
        }

        public async Task SendDangerAlertAsync(Guid nodeId, string locationName, decimal waterDepthCm)
        {
            if (LastAlertTimes.TryGetValue(nodeId, out var lastSent) &&
                DateTime.UtcNow - lastSent < TimeSpan.FromMinutes(30))
            {
                return;
            }

            var message = $"DriveWise ALERT: CRITICAL flood at {locationName} ({waterDepthCm:F0}cm). Road NOT passable (RED). Plan alternate route.";

            var phones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var recipients = await _db.AlertRecipients.Where(r => r.IsActive).ToListAsync();
            foreach (var r in recipients)
                if (!string.IsNullOrWhiteSpace(r.PhoneNumber)) phones.Add(r.PhoneNumber);

            var drivers = await _userManager.Users
                .Where(u => u.AlertSmsEnabled && u.PhoneNumber != null && u.PhoneNumber != "")
                .ToListAsync();
            foreach (var d in drivers)
                if (!string.IsNullOrWhiteSpace(d.PhoneNumber)) phones.Add(d.PhoneNumber!);

            if (phones.Count == 0)
            {
                _logger.LogWarning("No SMS recipients configured for flood alert at {Location}", locationName);
                return;
            }

            foreach (var phone in phones)
                await SendSmsAsync(phone, message, nodeId);

            LastAlertTimes[nodeId] = DateTime.UtcNow;
        }

        private async Task SendSmsAsync(string toPhone, string message, Guid? nodeId)
        {
            var simulated = !IsConfigured();
            var logMessage = simulated ? $"[SIMULATED] {message}" : message;
            var success = false;

            if (!simulated)
            {
                try
                {
                    var sid = _config["Twilio:AccountSid"]!;
                    var token = _config["Twilio:AuthToken"]!;
                    var from = _config["Twilio:FromPhoneNumber"]!;

                    TwilioClient.Init(sid, token);
                    var result = await MessageResource.CreateAsync(
                        to: new PhoneNumber(toPhone),
                        from: new PhoneNumber(from),
                        body: message);

                    success = result.ErrorCode == null;
                    _logger.LogInformation("SMS sent to {Phone}: {Sid}", toPhone, result.Sid);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send SMS to {Phone}", toPhone);
                    logMessage = $"[FAILED] {message} — {ex.Message}";
                }
            }
            else
            {
                _logger.LogWarning("SMS simulated to {Phone}: {Message}", toPhone, message);
            }

            _db.AlertLogs.Add(new AlertLog
            {
                SentAt = DateTime.UtcNow,
                Message = logMessage,
                RecipientPhone = toPhone,
                Success = success && !simulated,
                SensorNodeId = nodeId
            });
            await _db.SaveChangesAsync();
        }
    }
}
