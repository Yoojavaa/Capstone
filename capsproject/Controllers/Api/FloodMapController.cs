using capsproject.Data;
using capsproject.Services;
using DriveWise.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace capsproject.Controllers.Api
{
    [Authorize(Roles = "Driver,Admin")]
    [ApiController]
    [Route("api/flood")]
    public class FloodMapController : ControllerBase
    {
        private readonly DriveWiseContext _db;
        private readonly FloodStatusService _floodStatus;

        public FloodMapController(DriveWiseContext db, FloodStatusService floodStatus)
        {
            _db = db;
            _floodStatus = floodStatus;
        }

        [HttpGet("map-data")]
        public async Task<IActionResult> MapData()
        {
            var thresholds = await _floodStatus.GetThresholdsAsync();
            var sensors = await _db.SensorNodes
                .Where(s => s.IsActive)
                .Include(s => s.TelemetryReadings)
                .ToListAsync();

            var sensorData = sensors.Select((s, i) =>
            {
                var latest = s.TelemetryReadings.OrderByDescending(t => t.RecordedAt).FirstOrDefault();
                var depth = latest?.WaterDepthCM ?? 0;
                var status = _floodStatus.Classify(depth, thresholds);
                return new
                {
                    code = $"S{i + 1:D2}",
                    location = s.LocationName,
                    waterLevelCm = (double)depth,
                    status = status.ToString().ToLower(),
                    passability = _floodStatus.GetRoadPassability(status),
                    lat = s.Coordinates.Y,
                    lng = s.Coordinates.X,
                    online = s.IsActive
                };
            });

            var floodZones = await _db.FloodPolygons
                .Where(p => p.IsCurrentlyFlooded)
                .Include(p => p.SensorNode)
                .ToListAsync();

            return Ok(new
            {
                sensors = sensorData,
                floodZones = floodZones.Select(z => new
                {
                    polygonId = z.PolygonId,
                    dangerLevel = z.DangerLevel,
                    location = z.SensorNode?.LocationName,
                    geoJson = GeoJsonHelper.ToGeoJson(z.ZoneGeometry)
                })
            });
        }
    }
}
