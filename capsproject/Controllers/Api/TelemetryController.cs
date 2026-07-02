using capsproject.Data;

using capsproject.Models;

using capsproject.Services;

using DriveWise.Models;

using Microsoft.AspNetCore.Mvc;

using Microsoft.EntityFrameworkCore;



namespace capsproject.Controllers.Api

{

    [ApiController]

    [Route("api/[controller]")]

    public class TelemetryController : ControllerBase

    {

        private readonly DriveWiseContext _db;

        private readonly FloodStatusService _floodStatus;

        private readonly SmsAlertService _smsAlert;

        private readonly IConfiguration _config;



        public TelemetryController(

            DriveWiseContext db,

            FloodStatusService floodStatus,

            SmsAlertService smsAlert,

            IConfiguration config)

        {

            _db = db;

            _floodStatus = floodStatus;

            _smsAlert = smsAlert;

            _config = config;

        }



        [HttpPost]

        public async Task<IActionResult> Ingest([FromBody] TelemetryRequest request)

        {

            if (!IsValidApiKey())

                return Unauthorized(new { error = "Invalid or missing API key" });



            var result = await ProcessIngestAsync(request.NodeId, request.WaterDepthCm);

            if (result == null) return NotFound(new { error = "Sensor not found" });

            return Ok(result);

        }



        private bool IsValidApiKey()

        {

            var expected = _config["Telemetry:ApiKey"];

            if (string.IsNullOrWhiteSpace(expected)) return false;

            return Request.Headers.TryGetValue("X-Api-Key", out var provided)

                && provided == expected;

        }



        private async Task<object?> ProcessIngestAsync(Guid nodeId, decimal waterDepthCm)

        {

            var sensor = await _db.SensorNodes.FindAsync(nodeId);

            if (sensor == null) return null;



            var thresholds = await _floodStatus.GetThresholdsAsync();

            var previousLatest = await _db.FloodTelemetries

                .Where(t => t.NodeId == nodeId)

                .OrderByDescending(t => t.RecordedAt)

                .FirstOrDefaultAsync();



            var previousStatus = previousLatest != null

                ? _floodStatus.Classify(previousLatest.WaterDepthCM, thresholds)

                : SensorStatus.Normal;



            _db.FloodTelemetries.Add(new FloodTelemetry

            {

                NodeId = nodeId,

                WaterDepthCM = waterDepthCm,

                RecordedAt = DateTime.UtcNow

            });

            await _db.SaveChangesAsync();



            var status = await _floodStatus.ProcessTelemetryAsync(nodeId, waterDepthCm);



            if (status == SensorStatus.Danger && previousStatus != SensorStatus.Danger)

            {

                await _smsAlert.SendDangerAlertAsync(nodeId, sensor.LocationName, waterDepthCm);

            }



            return new

            {

                location = sensor.LocationName,

                status = status.ToString().ToLower(),

                waterDepthCm = waterDepthCm

            };

        }

    }



    public class TelemetryRequest

    {

        public Guid NodeId { get; set; }

        public decimal WaterDepthCm { get; set; }

    }

}


