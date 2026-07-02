using System;

namespace capsproject.Models
{
    public class AlertRecipient
    {
        public Guid RecipientId { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }
}
