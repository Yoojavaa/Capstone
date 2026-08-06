using System.Text.Json;
using capsproject.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace capsproject.Controllers.Api
{
    [Authorize(Roles = "Driver,Admin")]
    [ApiController]
    [Route("api/[controller]")]
    public class RoutesController : ControllerBase
    {
        private readonly OsrmRoutingService _routing;

        public RoutesController(OsrmRoutingService routing)
        {
            _routing = routing;
        }

        [HttpGet("vehicles")]
        public IActionResult GetVehicles()
        {
            return Ok(VehiclePassabilityService.GetAll().Select(v => new
            {
                id = v.Id,
                name = v.Name,
                maxWadingDepthCm = v.MaxWadingDepthCm,
                icon = v.Icon
            }));
        }

        [HttpPost("safe")]
        public async Task<IActionResult> SafeRoute([FromBody] SafeRouteRequest request)
        {
            var vehicleType = string.IsNullOrWhiteSpace(request.VehicleType) ? "sedan" : request.VehicleType;

            var result = await _routing.FindSafeRouteAsync(
                request.OriginLat, request.OriginLng,
                request.DestLat, request.DestLng,
                vehicleType);

            object? routeGeoJson = result.RouteGeoJson.HasValue
                ? JsonSerializer.Deserialize<object>(result.RouteGeoJson.Value.GetRawText())
                : null;

            return Ok(new
            {
                routeGeoJson,
                distanceMeters = result.DistanceMeters,
                durationSeconds = result.DurationSeconds,
                isSafe = result.IsSafe,
                warnings = result.Warnings,
                avoidedZones = result.AvoidedZones,
                rerouteCount = result.RerouteCount,
                vehicleTypeId = result.VehicleTypeId,
                vehicleName = result.VehicleName,
                maxWadingDepthCm = result.MaxWadingDepthCm,
                blockedZones = result.BlockedZones.Select(z => new
                {
                    polygonId = z.PolygonId,
                    location = z.Location,
                    waterDepthCm = z.WaterDepthCm,
                    passable = z.Passable,
                    passabilityLabel = z.PassabilityLabel,
                    geoJson = z.GeoJson
                }),
                zoneChecks = result.ZoneChecks.Select(z => new
                {
                    polygonId = z.PolygonId,
                    location = z.Location,
                    waterDepthCm = z.WaterDepthCm,
                    passable = z.Passable,
                    passabilityLabel = z.PassabilityLabel
                }),
                steps = result.Steps.Select(s => new
                {
                    instruction = s.Instruction,
                    distanceMeters = s.DistanceMeters,
                    durationSeconds = s.DurationSeconds
                })
            });
        }
    }

    public class SafeRouteRequest
    {
        public double OriginLat { get; set; }
        public double OriginLng { get; set; }
        public double DestLat { get; set; }
        public double DestLng { get; set; }
        public string VehicleType { get; set; } = "sedan";
    }
}
