using capsproject.Data;
using capsproject.Models;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace capsproject.Services
{
    public static class DbSeeder
    {
        private static readonly GeometryFactory Gf = new(new PrecisionModel(), 4326);

        private static readonly (string Name, double Lat, double Lng, decimal Depth)[] SensorDefinitions =
        {
            ("Davao River - Matina",   7.0620, 125.5980, 85m),
            ("Buhangin Bridge",         7.0950, 125.6350, 55m),
            ("Ecoland - Quimpo Blvd",   7.0850, 125.6200, 48m),
            ("Roxas Ave - Bangkal",     7.0700, 125.6050, 18m),
            ("Toril - Diversion Rd",    7.0180, 125.5050, 22m),
            ("Talomo District",         7.0480, 125.5680, 16m),
            ("Bago Oshiro",             7.0380, 125.5550, 78m),
            ("Bangkal",                 7.0780, 125.6180, 72m),
            ("Matina Aplaya",           7.0550, 125.5900, 35m),
        };

        public static async Task SeedAsync(DriveWiseContext db)
        {
            if (!await db.SensorNodes.AnyAsync())
                await SeedSensorsAsync(db);

            if (!await db.ThresholdSettings.AnyAsync())
            {
                db.ThresholdSettings.Add(new ThresholdSettings { NormalMaxCm = 30, WarningMaxCm = 70 });
                await db.SaveChangesAsync();
            }

            if (!await db.FloodTelemetries.AnyAsync())
                await SeedTelemetryAsync(db);

            if (!await db.AlertRecipients.AnyAsync())
            {
                db.AlertRecipients.Add(new AlertRecipient
                {
                    Name = "Flood Operations",
                    PhoneNumber = "+639171234567",
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }
        }

        private static async Task SeedSensorsAsync(DriveWiseContext db)
        {
            var now = DateTime.UtcNow;
            foreach (var (name, lat, lng, _) in SensorDefinitions)
            {
                var nodeId = Guid.NewGuid();
                db.SensorNodes.Add(new SensorNode
                {
                    NodeId = nodeId,
                    LocationName = name,
                    Coordinates = Gf.CreatePoint(new Coordinate(lng, lat)),
                    BaseElevationMeter = 5.0m,
                    IsActive = true
                });

                db.FloodPolygons.Add(new FloodPolygon
                {
                    PolygonId = Guid.NewGuid(),
                    NodeId = nodeId,
                    ZoneGeometry = CreateZonePolygon(lng, lat),
                    DangerLevel = 1,
                    IsCurrentlyFlooded = false,
                    LastStatusChange = now
                });
            }
            await db.SaveChangesAsync();
        }

        private static async Task SeedTelemetryAsync(DriveWiseContext db)
        {
            var thresholds = await db.ThresholdSettings.FirstAsync();
            var now = DateTime.UtcNow;
            var sensors = await db.SensorNodes.ToListAsync();

            foreach (var def in SensorDefinitions)
            {
                var sensor = sensors.FirstOrDefault(s => s.LocationName == def.Name);
                if (sensor == null) continue;

                for (var h = 24; h >= 0; h -= 3)
                {
                    var variation = (decimal)(Random.Shared.NextDouble() * 8 - 4);
                    var depth = Math.Max(0, def.Depth + variation);
                    db.FloodTelemetries.Add(new FloodTelemetry
                    {
                        NodeId = sensor.NodeId,
                        WaterDepthCM = depth,
                        RecordedAt = now.AddHours(-h)
                    });
                }

                var (dangerLevel, isFlooded) = Classify(def.Depth, thresholds);
                var polygons = await db.FloodPolygons.Where(p => p.NodeId == sensor.NodeId).ToListAsync();
                foreach (var polygon in polygons)
                {
                    polygon.DangerLevel = dangerLevel;
                    polygon.IsCurrentlyFlooded = isFlooded;
                    polygon.LastStatusChange = now;
                }
            }

            await db.SaveChangesAsync();
        }

        private static (int DangerLevel, bool IsFlooded) Classify(decimal depth, ThresholdSettings t)
        {
            if (depth < t.NormalMaxCm) return (1, false);
            if (depth < t.WarningMaxCm) return (2, true);
            return (3, true);
        }

        private static Polygon CreateZonePolygon(double lng, double lat)
        {
            var offset = 0.004;
            var ring = new[]
            {
                new Coordinate(lng - offset, lat - offset),
                new Coordinate(lng + offset, lat - offset),
                new Coordinate(lng + offset, lat + offset),
                new Coordinate(lng - offset, lat + offset),
                new Coordinate(lng - offset, lat - offset)
            };
            return Gf.CreatePolygon(ring);
        }
    }
}
