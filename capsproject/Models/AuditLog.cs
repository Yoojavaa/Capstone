using System;

namespace capsproject.Models
{
    public class AuditLog
    {
        public long AuditLogId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string Actor { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
    }
}
