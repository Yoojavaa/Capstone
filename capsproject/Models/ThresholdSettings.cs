namespace capsproject.Models
{
    public class ThresholdSettings
    {
        public int Id { get; set; }
        public decimal NormalMaxCm { get; set; } = 30;
        public decimal WarningMaxCm { get; set; } = 70;
    }
}
