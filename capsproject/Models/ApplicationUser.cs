using Microsoft.AspNetCore.Identity;

namespace capsproject.Models
{
    public class ApplicationUser : IdentityUser
    {
        public string FullName { get; set; } = string.Empty;
        public bool AlertSmsEnabled { get; set; } = true;
        public string VehicleProfileId { get; set; } = string.Empty;
        public string VehicleBrand { get; set; } = string.Empty;
        public string VehicleModel { get; set; } = string.Empty;
        public string VehicleName { get; set; } = string.Empty;
        public int VehicleMaxWadingDepthCm { get; set; }
    }
}
