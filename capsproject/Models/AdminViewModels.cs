using Microsoft.AspNetCore.Identity;

namespace capsproject.Models
{
    public class AdminSensorSummary
    {
        public string NodeId { get; set; } = string.Empty;
        public string LocationName { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public double BaseElevationMeter { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public double LatestWaterDepthCm { get; set; }
        public string LatestStatus { get; set; } = string.Empty;
        public DateTime? LatestRecordedAt { get; set; }
    }

    public class AdminUserSummary
    {
        public string Id { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public bool EmailConfirmed { get; set; }
        public bool PhoneNumberConfirmed { get; set; }
        public bool LockoutEnabled { get; set; }
        public IList<string> Roles { get; set; } = new List<string>();
    }

    public class AdminAlertSummary
    {
        public long AlertLogId { get; set; }
        public DateTime SentAt { get; set; }
        public string Message { get; set; } = string.Empty;
        public string RecipientPhone { get; set; } = string.Empty;
        public bool Success { get; set; }
    }

    public class AdminAuditLogSummary
    {
        public long AuditLogId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Actor { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
    }

    public class AdminOverviewViewModel
    {
        public int TotalSensors { get; set; }
        public int ActiveSensors { get; set; }
        public int InactiveSensors { get; set; }
        public int TotalUsers { get; set; }
        public int AdminUsers { get; set; }
        public int TotalAlerts { get; set; }
        public int FailedAlerts { get; set; }
        public List<AdminSensorSummary> Sensors { get; set; } = new();
        public List<AdminUserSummary> Users { get; set; } = new();
        public List<AdminAlertSummary> RecentAlerts { get; set; } = new();
    }

    public class AdminSettingsViewModel
    {
        public int ActiveRecipients { get; set; }
        public List<AlertRecipient> Recipients { get; set; } = new();
    }
}