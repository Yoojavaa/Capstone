using Microsoft.AspNetCore.Identity;

namespace capsproject.Models
{
    public class ApplicationUser : IdentityUser
    {
        public string FullName { get; set; } = string.Empty;
        public bool AlertSmsEnabled { get; set; } = true;
    }
}
