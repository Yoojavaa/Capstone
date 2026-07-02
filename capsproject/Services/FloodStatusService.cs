using capsproject.Data;
using capsproject.Models;
using DriveWise.Models;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace capsproject.Services
{
    public class FloodStatusService
    {
        private readonly DriveWiseContext _db;

        public FloodStatusService(DriveWiseContext db)
        {
            _db = db;
        }

        public async Task<ThresholdSettings> GetThresholdsAsync()
        {
            var settings = await _db.ThresholdSettings.FirstOrDefaultAsync();
            if (settings == null)
            {
                settings = new ThresholdSettings { NormalMaxCm = 30, WarningMaxCm = 70 };
                _db.ThresholdSettings.Add(settings);
                await _db.SaveChangesAsync();
            }
            return settings;
        }

        public SensorStatus Classify(decimal waterDepthCm, ThresholdSettings thresholds)
        {
            if (waterDepthCm < thresholds.NormalMaxCm) return SensorStatus.Normal;
            if (waterDepthCm < thresholds.WarningMaxCm) return SensorStatus.Warning;
            return SensorStatus.Danger;
        }

        public (int DangerLevel, bool IsFlooded) MapToPolygonStatus(SensorStatus status) => status switch
        {
            SensorStatus.Normal => (1, false),
            SensorStatus.Warning => (2, true),
            _ => (3, true)
        };

        public string GetRoadPassability(SensorStatus status) => status switch
        {
            SensorStatus.Normal => "Passable (Green)",
            SensorStatus.Warning => "Caution — Limited Passability (Yellow)",
            _ => "Not Passable (Red)"
        };

        public string GetPassabilityCssClass(SensorStatus status) => status switch
        {
            SensorStatus.Normal => "passable-green",
            SensorStatus.Warning => "passable-yellow",
            _ => "passable-red"
        };

        public async Task<SensorStatus> ProcessTelemetryAsync(Guid nodeId, decimal waterDepthCm)
        {
            var thresholds = await GetThresholdsAsync();
            var status = Classify(waterDepthCm, thresholds);
            var (dangerLevel, isFlooded) = MapToPolygonStatus(status);

            var polygons = await _db.FloodPolygons.Where(p => p.NodeId == nodeId).ToListAsync();
            foreach (var polygon in polygons)
            {
                if (polygon.DangerLevel != dangerLevel || polygon.IsCurrentlyFlooded != isFlooded)
                {
                    polygon.DangerLevel = dangerLevel;
                    polygon.IsCurrentlyFlooded = isFlooded;
                    polygon.LastStatusChange = DateTime.UtcNow;
                }
            }

            await _db.SaveChangesAsync();
            return status;
        }
    }
}
