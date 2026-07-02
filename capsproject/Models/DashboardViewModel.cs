namespace DriveWise.Models
{
    public enum SensorStatus
    {
        Normal,
        Warning,
        Danger
    }

    public class SensorReading
    {
        public string Code { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public double WaterLevelCm { get; set; }
        public SensorStatus Status { get; set; }
        public string Passability { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; }
        public double Lat { get; set; }
        public double Lng { get; set; }
        public bool Online { get; set; } = true;
    }

    public class AlertItem
    {
        public string Location { get; set; } = string.Empty;
        public double WaterLevelCm { get; set; }
        public SensorStatus Status { get; set; }
        public string Passability { get; set; } = string.Empty;
        public DateTime RaisedAt { get; set; }
    }

    public class WaterLevelPoint
    {
        public string TimeLabel { get; set; } = string.Empty;
        public double LevelCm { get; set; }
    }

    public class DashboardViewModel
    {
        public string CityName { get; set; } = "Davao City";
        public DateTime ServerTime { get; set; } = DateTime.Now;
        public int UnreadAlerts { get; set; }

        public int TotalSensors { get; set; }
        public int OnlineSensors { get; set; }
        public int OfflineSensors { get; set; }
        public int NormalCount { get; set; }
        public int WarningCount { get; set; }
        public int DangerCount { get; set; }

        public List<SensorReading> Sensors { get; set; } = new();
        public List<AlertItem> RecentAlerts { get; set; } = new();
        public List<WaterLevelPoint> WaterLevelHistory { get; set; } = new();

        public double NormalThresholdCm { get; set; } = 30;
        public double WarningThresholdCm { get; set; } = 70;

        public double NormalPercent => TotalSensors == 0 ? 0 : Math.Round((double)NormalCount / TotalSensors * 100, 1);
        public double WarningPercent => TotalSensors == 0 ? 0 : Math.Round((double)WarningCount / TotalSensors * 100, 1);
        public double DangerPercent => TotalSensors == 0 ? 0 : Math.Round((double)DangerCount / TotalSensors * 100, 1);
    }
}
