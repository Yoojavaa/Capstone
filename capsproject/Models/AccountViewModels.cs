using System.ComponentModel.DataAnnotations;

namespace capsproject.Models
{
    public class LoginViewModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Remember me")]
        public bool RememberMe { get; set; }
    }

    public class RegisterViewModel
    {
        [Required]
        [Display(Name = "Full name")]
        [StringLength(100)]
        public string FullName { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        [StringLength(100, MinimumLength = 6)]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required]
        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare(nameof(Password))]
        public string ConfirmPassword { get; set; } = string.Empty;

        [Phone]
        [Display(Name = "Mobile number (for flood SMS alerts)")]
        public string? PhoneNumber { get; set; }

        [Display(Name = "Receive SMS flood alerts")]
        public bool AlertSmsEnabled { get; set; } = true;

        [Required]
        [Display(Name = "Car brand and model")]
        public string VehicleProfileId { get; set; } = string.Empty;

        [Display(Name = "I agree to the Terms and Conditions")]
        [Range(typeof(bool), "true", "true", ErrorMessage = "You must agree to the Terms and Conditions to create an account.")]
        public bool AcceptTerms { get; set; }
    }
}
