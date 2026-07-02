using capsproject.Data;
using capsproject.Services;
using DriveWise.Models;
using Microsoft.EntityFrameworkCore;

namespace capsproject.Services
{
    public class DashboardService
    {
        private readonly DriveWiseContext _db;
        private readonly FloodStatusService _floodStatus;

        public DashboardService(DriveWiseContext db, FloodStatusService floodStatus)
        {
            _db = db;
            _floodStatus = floodStatus;
        }

        public Task<DashboardViewModel> BuildMapViewAsync() => BuildDashboardAsync();

        public async Task<DashboardViewModel> BuildDashboardAsync()
        {
            var thresholds = await _floodStatus.GetThresholdsAsync();
            var sensors = await _db.SensorNodes
                .Where(s => s.IsActive)
                .Include(s => s.TelemetryReadings)
                .ToListAsync();

            var now = DateTime.Now;
            var readings = new List<SensorReading>();
            var codeIndex = 1;

            foreach (var sensor in sensors)
            {
                var latest = sensor.TelemetryReadings
                    .OrderByDescending(t => t.RecordedAt)
                    .FirstOrDefault();

                var waterLevel = latest?.WaterDepthCM ?? 0;
                var status = _floodStatus.Classify(waterLevel, thresholds);

                readings.Add(new SensorReading
                {
                    Code = $"S{codeIndex:D2}",
                    Location = sensor.LocationName,
                    WaterLevelCm = (double)waterLevel,
                    Status = status,
                    Passability = _floodStatus.GetRoadPassability(status),
                    UpdatedAt = latest?.RecordedAt.ToLocalTime() ?? now,
                    Lat = sensor.Coordinates.Y,
                    Lng = sensor.Coordinates.X,
                    Online = sensor.IsActive
                });
                codeIndex++;
            }

            var alerts = readings
                .Where(r => r.Status != SensorStatus.Normal)
                .OrderByDescending(r => r.WaterLevelCm)
                .Select(r => new AlertItem
                {
                    Location = r.Location,
                    WaterLevelCm = r.WaterLevelCm,
                    Status = r.Status,
                    Passability = r.Passability,
                    RaisedAt = r.UpdatedAt
                })
                .ToList();

            var history = await BuildWaterLevelHistoryAsync();

            return new DashboardViewModel
            {
                CityName = "Davao City",
                ServerTime = now,
                Sensors = readings,
                RecentAlerts = alerts,
                WaterLevelHistory = history,
                TotalSensors = readings.Count,
                OnlineSensors = readings.Count(r => r.Online),
                OfflineSensors = readings.Count(r => !r.Online),
                NormalCount = readings.Count(r => r.Status == SensorStatus.Normal),
                WarningCount = readings.Count(r => r.Status == SensorStatus.Warning),
                DangerCount = readings.Count(r => r.Status == SensorStatus.Danger),
                NormalThresholdCm = (double)thresholds.NormalMaxCm,
                WarningThresholdCm = (double)thresholds.WarningMaxCm,
                UnreadAlerts = alerts.Count
            };
        }

        private async Task<List<WaterLevelPoint>> BuildWaterLevelHistoryAsync()
        {
            var since = DateTime.UtcNow.AddHours(-24);
            var telemetry = await _db.FloodTelemetries
                .Where(t => t.RecordedAt >= since)
                .OrderBy(t => t.RecordedAt)
                .ToListAsync();

            if (telemetry.Count == 0)
                return new List<WaterLevelPoint>();

            return telemetry
                .GroupBy(t => new DateTime(
                    t.RecordedAt.Year, t.RecordedAt.Month, t.RecordedAt.Day,
                    t.RecordedAt.Hour / 3 * 3, 0, 0))
                .OrderBy(g => g.Key)
                .Select(g => new WaterLevelPoint
                {
                    TimeLabel = g.Key.ToLocalTime().ToString("h tt"),
                    LevelCm = (double)g.Average(t => t.WaterDepthCM)
                })
                .TakeLast(8)
                .ToList();
        }

        public async Task<object> BuildRefreshPayloadAsync()
        {
            var model = await BuildDashboardAsync();
            var floodZones = await _db.FloodPolygons
                .Where(p => p.IsCurrentlyFlooded)
                .Include(p => p.SensorNode)
                .ToListAsync();

            return new
            {
                totalSensors = model.TotalSensors,
                onlineSensors = model.OnlineSensors,
                offlineSensors = model.OfflineSensors,
                normalCount = model.NormalCount,
                warningCount = model.WarningCount,
                dangerCount = model.DangerCount,
                normalThreshold = model.NormalThresholdCm,
                warningThreshold = model.WarningThresholdCm,
                sensors = model.Sensors.Select(s => new
                {
                    code = s.Code,
                    location = s.Location,
                    waterLevelCm = s.WaterLevelCm,
                    status = s.Status.ToString().ToLower(),
                    passability = s.Passability,
                    updatedAt = s.UpdatedAt.ToString("hh:mm tt"),
                    lat = s.Lat,
                    lng = s.Lng,
                    online = s.Online
                }),
                alerts = model.RecentAlerts.Select(a => new
                {
                    location = a.Location,
                    waterLevelCm = a.WaterLevelCm,
                    status = a.Status.ToString().ToLower(),
                    passability = a.Passability,
                    raisedAt = a.RaisedAt.ToString("hh:mm tt")
                }),
                floodZones = floodZones.Select(z => new
                {
                    polygonId = z.PolygonId,
                    dangerLevel = z.DangerLevel,
                    location = z.SensorNode?.LocationName ?? "Unknown",
                    geoJson = GeoJsonHelper.ToGeoJson(z.ZoneGeometry)
                }),
                waterLevelHistory = model.WaterLevelHistory.Select(p => new
                {
                    timeLabel = p.TimeLabel,
                    levelCm = p.LevelCm
                })
            };
        }
    }
}
