using System;

namespace capsproject.Models
{
    public class AlertLog
    {
        public long AlertLogId { get; set; }
        public DateTime SentAt { get; set; } = DateTime.UtcNow;
        public string Message { get; set; } = string.Empty;
        public string RecipientPhone { get; set; } = string.Empty;
        public bool Success { get; set; }
        public Guid? SensorNodeId { get; set; }
    }
}
