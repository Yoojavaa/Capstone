using System.Text.Json;
using capsproject.Data;
using capsproject.Models;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using NetTopologySuite.LinearReferencing;

namespace capsproject.Services
{
    public class OsrmRoutingService
    {
        private readonly HttpClient _http;
        private readonly DriveWiseContext _db;
        private readonly IConfiguration _config;
        private readonly ILogger<OsrmRoutingService> _logger;
        private static readonly GeoJsonReader GeoReader = new();
        private static readonly GeometryFactory Gf = new(new PrecisionModel(), 4326);

        private const int MaxDetourAttempts = 32;
        private const int MaxOsrmCallsPerRequest = 64;
        private const int MaxCandidatesPerZone = 10;
        private const double SafetyBufferMeters = 500;

        // Approximate Davao City bounds used for clearer routing errors
        private const double DavaoMinLat = 6.95;
        private const double DavaoMaxLat = 7.15;
        private const double DavaoMinLng = 125.45;
        private const double DavaoMaxLng = 125.70;

        public OsrmRoutingService(HttpClient http, DriveWiseContext db, IConfiguration config, ILogger<OsrmRoutingService> logger)
        {
            _http = http;
            _db = db;
            _config = config;
            _logger = logger;
        }

        public async Task<SafeRouteResult> FindSafeRouteAsync(
            double originLat, double originLng, double destLat, double destLng, string vehicleTypeId = "sedan")
        {
            var baseUrl = _config["Osrm:BaseUrl"] ?? "https://router.project-osrm.org";
            var vehicle = VehiclePassabilityService.GetProfile(vehicleTypeId);
            var impassableZones = await LoadImpassableZonesForVehicleAsync(vehicleTypeId);
            var bufferDegrees = MetersToDegrees(SafetyBufferMeters, (originLat + destLat) / 2);
            var zoneBuffers = impassableZones.Select(z => z.ZoneGeometry.Buffer(bufferDegrees)).ToList();

            var warnings = new List<string>();
            var avoidedZones = new HashSet<string>();
            var rerouteCount = 0;
            var osrmCalls = 0;

            // No impassable zones — single fast route
            if (impassableZones.Count == 0)
            {
                var direct = await RequestRouteAsync(baseUrl, false, true, originLng, originLat, destLng, destLat);
                osrmCalls++;
                if (direct == null)
                {
                    return new SafeRouteResult
                    {
                        IsSafe = false,
                        Warnings = new List<string> { BuildRoutingFailureMessage(originLat, originLng, destLat, destLng) }
                    };
                }
                return await BuildSafeResultAsync(
                    direct.Value, vehicle, vehicleTypeId, bufferDegrees, warnings, avoidedZones, rerouteCount, true);
            }

            var waypoints = new List<Coordinate> { new(originLng, originLat) };

            JsonElement? bestRoute = null;
            Geometry? bestRouteLine = null;
            List<Coordinate>? safeWaypoints = null;

            var altResult = await TryAlternativeRoutesAsync(
                baseUrl, originLng, originLat, destLng, destLat, impassableZones, zoneBuffers);
            osrmCalls++;
            if (altResult.HasValue)
            {
                bestRoute = altResult.Value.Route;
                bestRouteLine = altResult.Value.RouteLine;
                warnings.Add("Found a safe alternative street route.");
                safeWaypoints = new List<Coordinate> { new(originLng, originLat), new(destLng, destLat) };
            }

            if (bestRoute == null)
            {
                for (var attempt = 0; attempt < MaxDetourAttempts && osrmCalls < MaxOsrmCallsPerRequest; attempt++)
                {
                    var ordered = BuildOrderedWaypoints(waypoints, originLng, originLat, destLng, destLat);
                    var route = await RequestRouteThroughWaypointsAsync(baseUrl, ordered, includeSteps: false);
                    osrmCalls++;

                    if (route == null)
                    {
                        if (attempt == 0)
                        {
                            return new SafeRouteResult
                            {
                                IsSafe = false,
                                Warnings = new List<string> { BuildRoutingFailureMessage(originLat, originLng, destLat, destLng) }
                            };
                        }
                        break;
                    }

                    var routeLine = ParseRouteGeometry(route.Value);
                    if (routeLine == null) continue;

                    var hits = GetIntersectingZones(routeLine, impassableZones, zoneBuffers);
                    if (hits.Count == 0)
                    {
                        bestRoute = route;
                        bestRouteLine = routeLine;
                        safeWaypoints = ordered;
                        break;
                    }

                    var progressed = false;
                    foreach (var targetZone in hits)
                    {
                        if (osrmCalls >= MaxOsrmCallsPerRequest) break;

                        var candidates = await GetTopSnappedCandidatesAsync(
                            baseUrl, targetZone, routeLine, originLng, originLat, destLng, destLat,
                            waypoints, bufferDegrees, MaxCandidatesPerZone);
                        osrmCalls += candidates.SnapCallsUsed;

                        var safeHit = await TryCandidatesForSafeRouteAsync(
                            baseUrl, candidates.Points, waypoints, originLng, originLat, destLng, destLat,
                            impassableZones, zoneBuffers, osrmCalls, MaxOsrmCallsPerRequest);
                        osrmCalls = safeHit.OsrmCallsUsed;

                        if (safeHit.Found && safeHit.Route != null)
                        {
                            bestRoute = safeHit.Route;
                            bestRouteLine = safeHit.RouteLine;
                            waypoints.Add(safeHit.BypassPoint);
                            safeWaypoints = BuildOrderedWaypoints(waypoints, originLng, originLat, destLng, destLat);
                            avoidedZones.Add(targetZone.PolygonId.ToString());
                            rerouteCount++;
                            var depth = await GetZoneWaterDepthAsync(targetZone);
                            warnings.Add($"Detour around {targetZone.SensorNode?.LocationName ?? "flooded area"} — " +
                                VehiclePassabilityService.GetPassabilityLabel(depth, vehicleTypeId));
                            progressed = true;
                            break;
                        }

                        if (safeHit.PartialBypass != null)
                        {
                            waypoints.Add(safeHit.PartialBypass);
                            avoidedZones.Add(targetZone.PolygonId.ToString());
                            rerouteCount++;
                            progressed = true;
                            break;
                        }

                        if (osrmCalls < MaxOsrmCallsPerRequest)
                        {
                            var quickPerimeter = await TryQuickPerimeterDetourAsync(
                                baseUrl, targetZone, waypoints, originLng, originLat, destLng, destLat,
                                impassableZones, zoneBuffers, bufferDegrees,
                                Math.Min(10, MaxOsrmCallsPerRequest - osrmCalls));
                            osrmCalls += quickPerimeter.OsrmCallsUsed;
                            if (quickPerimeter.FoundSafe)
                            {
                                bestRoute = quickPerimeter.Route;
                                bestRouteLine = quickPerimeter.RouteLine;
                                safeWaypoints = BuildOrderedWaypoints(
                                    AppendBypass(waypoints, quickPerimeter.BypassPoint),
                                    originLng, originLat, destLng, destLat);
                                rerouteCount++;
                                warnings.Add($"Detour around {targetZone.SensorNode?.LocationName ?? "flooded area"}.");
                                progressed = true;
                                break;
                            }
                        }
                    }

                    if (bestRoute != null) break;
                    if (!progressed)
                    {
                        if (osrmCalls < MaxOsrmCallsPerRequest - 4)
                        {
                            var orbit = await TryOrbitDetourAsync(
                                baseUrl, originLng, originLat, destLng, destLat,
                                impassableZones, zoneBuffers, bufferDegrees,
                                MaxOsrmCallsPerRequest - osrmCalls);
                            osrmCalls += orbit.OsrmCallsUsed;
                            if (orbit.FoundSafe && orbit.Route != null)
                            {
                                bestRoute = orbit.Route;
                                bestRouteLine = orbit.RouteLine;
                                safeWaypoints = orbit.Waypoints;
                                rerouteCount++;
                                warnings.Add("Wide detour around flooded zones for your vehicle.");
                                break;
                            }
                        }
                        break;
                    }
                }
            }

            if (bestRoute == null && osrmCalls < MaxOsrmCallsPerRequest - 2)
            {
                var exhaustive = await TryQuickExhaustiveDetourAsync(
                    baseUrl, originLng, originLat, destLng, destLat, impassableZones, zoneBuffers, bufferDegrees,
                    MaxOsrmCallsPerRequest - osrmCalls);
                osrmCalls += exhaustive.OsrmCallsUsed;
                if (exhaustive.Result != null)
                {
                    bestRoute = exhaustive.Result.Value.Route;
                    bestRouteLine = exhaustive.Result.Value.RouteLine;
                    safeWaypoints = exhaustive.Result.Value.Waypoints;
                    rerouteCount++;
                    warnings.Add("Found a wide flood-safe detour via alternate streets.");
                }
            }

            if (bestRoute == null)
            {
                var sampleRoute = await RequestRouteAsync(baseUrl, false, false, originLng, originLat, destLng, destLat);
                osrmCalls++;
                var sampleLine = sampleRoute != null ? ParseRouteGeometry(sampleRoute.Value) : null;
                var blockingZones = sampleLine != null
                    ? GetIntersectingZones(sampleLine, impassableZones, zoneBuffers)
                    : impassableZones;

                return await UnsafeRouteFailureAsync(
                    vehicle, vehicleTypeId, warnings, avoidedZones, rerouteCount,
                    $"No flood-safe route found for your {vehicle.Name}. All paths cross flooded areas too deep to pass (max {vehicle.MaxWadingDepthCm} cm). Try a larger vehicle or a different destination.",
                    blockingZones, bufferDegrees);
            }

            bestRouteLine ??= ParseRouteGeometry(bestRoute.Value);
            var remainingHits = bestRouteLine != null
                ? GetIntersectingZones(bestRouteLine, impassableZones, zoneBuffers)
                : new List<FloodPolygon>();

            if (remainingHits.Count > 0)
            {
                return await UnsafeRouteFailureAsync(
                    vehicle, vehicleTypeId, warnings, avoidedZones, rerouteCount,
                    $"Could not verify a flood-safe path for your {vehicle.Name}. Try a different destination or vehicle.",
                    remainingHits, bufferDegrees);
            }

            // Final call with turn-by-turn steps — must still avoid all flood zones
            var finalWaypoints = safeWaypoints ?? new List<Coordinate>
            {
                new(originLng, originLat), new(destLng, destLat)
            };
            var finalRoute = await RequestRouteThroughWaypointsAsync(baseUrl, finalWaypoints, includeSteps: true);
            osrmCalls++;
            if (finalRoute != null)
            {
                var finalLine = ParseRouteGeometry(finalRoute.Value);
                if (finalLine != null &&
                    GetIntersectingZones(finalLine, impassableZones, zoneBuffers).Count == 0)
                {
                    bestRoute = finalRoute;
                }
            }

            bestRouteLine = ParseRouteGeometry(bestRoute!.Value);
            if (bestRouteLine != null &&
                GetIntersectingZones(bestRouteLine, impassableZones, zoneBuffers).Count > 0)
            {
                return await UnsafeRouteFailureAsync(
                    vehicle, vehicleTypeId, warnings, avoidedZones, rerouteCount,
                    "The navigation route would cross flooded areas. Recalculate or choose another destination.",
                    GetIntersectingZones(bestRouteLine, impassableZones, zoneBuffers), bufferDegrees);
            }

            var result = await BuildSafeResultAsync(
                bestRoute!.Value, vehicle, vehicleTypeId, bufferDegrees, warnings, avoidedZones, rerouteCount, true);

            return result;
        }

        private async Task<SafeRouteResult> UnsafeRouteFailureAsync(
            VehicleProfile vehicle,
            string vehicleTypeId,
            List<string> warnings,
            HashSet<string> avoidedZones,
            int rerouteCount,
            string message,
            List<FloodPolygon> blockingZones,
            double bufferDegrees)
        {
            warnings.Add(message);
            var blockedZones = blockingZones.Count > 0
                ? await BuildBlockedZonesAsync(blockingZones, vehicleTypeId)
                : new List<RouteZoneCheck>();

            return new SafeRouteResult
            {
                IsSafe = false,
                Warnings = warnings.Distinct().ToList(),
                AvoidedZones = avoidedZones.ToList(),
                BlockedZones = blockedZones,
                RerouteCount = rerouteCount,
                VehicleTypeId = vehicle.Id,
                VehicleName = vehicle.Name,
                MaxWadingDepthCm = vehicle.MaxWadingDepthCm
            };
        }

        private async Task<SafeRouteResult> BuildSafeResultAsync(
            JsonElement routeDoc,
            VehicleProfile vehicle,
            string vehicleTypeId,
            double bufferDegrees,
            List<string> warnings,
            HashSet<string> avoidedZones,
            int rerouteCount,
            bool isSafe,
            List<RouteZoneCheck>? blockedZones = null)
        {
            var routeLine = ParseRouteGeometry(routeDoc);
            var zoneChecks = await BuildZoneChecksAsync(routeLine, vehicleTypeId, bufferDegrees);
            var routeElement = routeDoc.GetProperty("routes")[0];

            if (isSafe && avoidedZones.Count > 0 && !warnings.Any(w => w.Contains("alternative")))
            {
                warnings.Insert(0, $"Route adjusted for your {vehicle.Name} — avoids areas deeper than {vehicle.MaxWadingDepthCm} cm.");
            }
            else if (isSafe && !warnings.Any())
            {
                warnings.Insert(0, $"Route is passable for your {vehicle.Name} (safe up to {vehicle.MaxWadingDepthCm} cm flood depth).");
            }

            return new SafeRouteResult
            {
                RouteGeoJson = routeElement.GetProperty("geometry"),
                DistanceMeters = routeElement.GetProperty("distance").GetDouble(),
                DurationSeconds = routeElement.GetProperty("duration").GetDouble(),
                IsSafe = isSafe,
                Warnings = warnings.Distinct().ToList(),
                AvoidedZones = avoidedZones.ToList(),
                BlockedZones = blockedZones ?? new List<RouteZoneCheck>(),
                RerouteCount = rerouteCount,
                Steps = isSafe ? ExtractSteps(routeElement) : new List<RouteStep>(),
                VehicleTypeId = vehicle.Id,
                VehicleName = vehicle.Name,
                MaxWadingDepthCm = vehicle.MaxWadingDepthCm,
                ZoneChecks = zoneChecks
            };
        }

        private static bool IsWithinDavaoArea(double lat, double lng) =>
            lat >= DavaoMinLat && lat <= DavaoMaxLat && lng >= DavaoMinLng && lng <= DavaoMaxLng;

        private static string BuildRoutingFailureMessage(
            double originLat, double originLng, double destLat, double destLng)
        {
            var originInDavao = IsWithinDavaoArea(originLat, originLng);
            var destInDavao = IsWithinDavaoArea(destLat, destLng);

            if (!originInDavao && destInDavao)
            {
                return "Your GPS location is outside Davao City, so no driving route can be calculated to a Davao destination. Allow location while in Davao, or pick origin and destination from the monitored areas list.";
            }

            if (originInDavao && !destInDavao)
            {
                return "The destination is outside the Davao City map area. Search for a place in Davao or pick a monitored sensor location as your destination.";
            }

            if (!originInDavao && !destInDavao)
            {
                return "Both your location and destination appear to be outside Davao City. This app routes within Davao — pick points inside the city.";
            }

            if (originInDavao && destInDavao)
            {
                if (Math.Abs(originLat - destLat) < 0.0001 && Math.Abs(originLng - destLng) < 0.0001)
                {
                    return "Starting point and destination are the same. Pick two different locations in Davao.";
                }

                return "No driving route could be calculated between these Davao points. Try two different monitored areas, refresh the page, or check your internet connection.";
            }

            return "No driving route could be calculated between these points. Check your internet connection, refresh GPS, and try a different destination or vehicle type.";
        }

        private sealed class CandidateSearchResult
        {
            public bool Found { get; set; }
            public JsonElement? Route { get; set; }
            public Geometry? RouteLine { get; set; }
            public Coordinate BypassPoint { get; set; }
            public Coordinate? PartialBypass { get; set; }
            public int OsrmCallsUsed { get; set; }
        }

        private async Task<CandidateSearchResult> TryCandidatesForSafeRouteAsync(
            string baseUrl,
            List<Coordinate> candidates,
            List<Coordinate> waypoints,
            double originLng, double originLat,
            double destLng, double destLat,
            List<FloodPolygon> impassableZones,
            List<Geometry> zoneBuffers,
            int osrmCalls,
            int maxOsrmCalls)
        {
            var result = new CandidateSearchResult { OsrmCallsUsed = osrmCalls };
            var bestHits = int.MaxValue;
            Coordinate? bestPartial = null;

            // Test top candidates in parallel to cut wall-clock time
            var batchSize = 3;
            for (var i = 0; i < candidates.Count && result.OsrmCallsUsed < maxOsrmCalls; i += batchSize)
            {
                var batch = candidates.Skip(i).Take(batchSize).ToList();
                var tasks = batch.Select(async candidate =>
                {
                    var testWaypoints = BuildOrderedWaypoints(
                        AppendBypass(waypoints, candidate), originLng, originLat, destLng, destLat);
                    var testRoute = await RequestRouteThroughWaypointsAsync(baseUrl, testWaypoints, includeSteps: false);
                    return (candidate, testRoute);
                }).ToList();

                var outcomes = await Task.WhenAll(tasks);
                result.OsrmCallsUsed += outcomes.Length;

                foreach (var (candidate, testRoute) in outcomes)
                {
                    if (testRoute == null) continue;

                    var testLine = ParseRouteGeometry(testRoute.Value);
                    if (testLine == null) continue;

                    var hits = GetIntersectingZones(testLine, impassableZones, zoneBuffers).Count;
                    if (hits == 0)
                    {
                        result.Found = true;
                        result.Route = testRoute;
                        result.RouteLine = testLine;
                        result.BypassPoint = candidate;
                        return result;
                    }

                    if (hits < bestHits)
                    {
                        bestHits = hits;
                        bestPartial = candidate;
                    }
                }
            }

            result.PartialBypass = bestPartial;
            return result;
        }

        private sealed class SnappedCandidates
        {
            public List<Coordinate> Points { get; set; } = new();
            public int SnapCallsUsed { get; set; }
        }

        private async Task<SnappedCandidates> GetTopSnappedCandidatesAsync(
            string baseUrl,
            FloodPolygon zone,
            Geometry routeLine,
            double originLng, double originLat,
            double destLng, double destLat,
            List<Coordinate> existingWaypoints,
            double bufferDegrees,
            int maxCount)
        {
            var raw = GenerateBypassCandidates(
                zone, routeLine, originLng, originLat, destLng, destLat, existingWaypoints, bufferDegrees)
                .Take(maxCount * 2)
                .ToList();

            var result = new SnappedCandidates();
            var seen = new HashSet<string>();

            // Snap candidates in parallel (limited batch) — nearest calls are cheap vs full routes
            var snapTasks = raw.Take(maxCount * 2).Select(async candidate =>
            {
                var roadPoint = await SnapToRoadAsync(baseUrl, candidate.X, candidate.Y);
                return (candidate, roadPoint);
            }).ToList();

            var snapped = await Task.WhenAll(snapTasks);
            result.SnapCallsUsed = snapped.Length;

            foreach (var (_, roadPoint) in snapped)
            {
                if (result.Points.Count >= maxCount) break;
                if (roadPoint == null) continue;
                if (!IsValidBypassPoint(zone, roadPoint, bufferDegrees)) continue;

                var key = $"{roadPoint.X:F4},{roadPoint.Y:F4}";
                if (!seen.Add(key)) continue;
                if (existingWaypoints.Any(w =>
                    Math.Abs(w.X - roadPoint.X) < 0.0003 && Math.Abs(w.Y - roadPoint.Y) < 0.0003))
                    continue;

                result.Points.Add(roadPoint);
            }

            return result;
        }

        private async Task<PerimeterDetourResult> TryQuickPerimeterDetourAsync(
            string baseUrl,
            FloodPolygon zone,
            List<Coordinate> waypoints,
            double originLng, double originLat,
            double destLng, double destLat,
            List<FloodPolygon> impassableZones,
            List<Geometry> zoneBuffers,
            double bufferDegrees,
            int maxOsrmCalls = 10)
        {
            var callsUsed = 0;
            var centroid = zone.ZoneGeometry.Centroid;
            var env = zone.ZoneGeometry.EnvelopeInternal;
            var radius = Math.Max(env.Width, env.Height) / 2 + bufferDegrees * 3;

            var routeDx = destLng - originLng;
            var routeDy = destLat - originLat;
            var routeLen = Math.Sqrt(routeDx * routeDx + routeDy * routeDy);

            var angles = new List<double>();
            if (routeLen > 1e-9)
            {
                var baseAngle = Math.Atan2(-routeDx, routeDy);
                angles.Add(baseAngle);
                angles.Add(baseAngle + Math.PI);
            }
            for (var i = 0; i < 8; i++)
            {
                angles.Add((Math.PI * 2 * i) / 8);
            }

            foreach (var angle in angles.Distinct())
            {
                if (callsUsed >= maxOsrmCalls) break;

                var lng = centroid.X + Math.Cos(angle) * radius * 3;
                var lat = centroid.Y + Math.Sin(angle) * radius * 3;

                var roadPoint = await SnapToRoadAsync(baseUrl, lng, lat);
                callsUsed++;
                if (roadPoint == null) continue;
                if (!IsValidBypassPoint(zone, roadPoint, bufferDegrees)) continue;

                var testWaypoints = BuildOrderedWaypoints(
                    AppendBypass(waypoints, roadPoint), originLng, originLat, destLng, destLat);
                var testRoute = await RequestRouteThroughWaypointsAsync(baseUrl, testWaypoints, includeSteps: false);
                callsUsed++;
                if (testRoute == null) continue;

                var testLine = ParseRouteGeometry(testRoute.Value);
                if (testLine == null) continue;

                if (GetIntersectingZones(testLine, impassableZones, zoneBuffers).Count == 0)
                {
                    return new PerimeterDetourResult
                    {
                        FoundSafe = true,
                        OsrmCallsUsed = callsUsed,
                        Route = testRoute.Value,
                        RouteLine = testLine,
                        BypassPoint = roadPoint
                    };
                }
            }

            return new PerimeterDetourResult { OsrmCallsUsed = callsUsed };
        }

        private async Task<(int OsrmCallsUsed, (JsonElement Route, Geometry RouteLine, List<Coordinate> Waypoints)? Result)> TryQuickExhaustiveDetourAsync(
            string baseUrl,
            double originLng, double originLat,
            double destLng, double destLat,
            List<FloodPolygon> impassableZones,
            List<Geometry> zoneBuffers,
            double bufferDegrees,
            int maxOsrmCalls = 8)
        {
            if (impassableZones.Count == 0 || maxOsrmCalls < 2) return (0, null);

            var callsUsed = 0;

            var margin = bufferDegrees * 5;
            var minX = double.MaxValue;
            var minY = double.MaxValue;
            var maxX = double.MinValue;
            var maxY = double.MinValue;

            foreach (var zone in impassableZones)
            {
                var env = zone.ZoneGeometry.Buffer(bufferDegrees).EnvelopeInternal;
                minX = Math.Min(minX, env.MinX);
                minY = Math.Min(minY, env.MinY);
                maxX = Math.Max(maxX, env.MaxX);
                maxY = Math.Max(maxY, env.MaxY);
            }

            minX -= margin;
            minY -= margin;
            maxX += margin;
            maxY += margin;

            var midX = (minX + maxX) / 2;
            var midY = (minY + maxY) / 2;

            var rawPoints = new (double Lng, double Lat)[]
            {
                (minX, midY), (maxX, midY), (midX, minY), (midX, maxY),
                (minX, minY), (maxX, maxY), (minX, maxY), (maxX, minY),
                (midX, minY + (maxY - minY) * 0.25), (midX, minY + (maxY - minY) * 0.75),
                (minX + (maxX - minX) * 0.25, midY), (minX + (maxX - minX) * 0.75, midY)
            };

            var seen = new HashSet<string>();
            foreach (var (lng, lat) in rawPoints)
            {
                if (callsUsed >= maxOsrmCalls) break;
                if (!IsPointOutsideAllZones(lng, lat, impassableZones, bufferDegrees)) continue;

                var road = await SnapToRoadAsync(baseUrl, lng, lat);
                callsUsed++;
                if (road == null) continue;
                if (!IsPointOutsideAllZones(road.X, road.Y, impassableZones, bufferDegrees)) continue;

                var key = $"{road.X:F4},{road.Y:F4}";
                if (!seen.Add(key)) continue;

                if (callsUsed >= maxOsrmCalls) break;
                var route = await RequestRouteThroughWaypointsAsync(baseUrl, new List<Coordinate>
                {
                    new(originLng, originLat), road, new(destLng, destLat)
                }, includeSteps: false);
                callsUsed++;

                var hit = TryParseSafeRoute(route, impassableZones, zoneBuffers);
                if (hit.HasValue)
                {
                    return (callsUsed, (hit.Value.Route, hit.Value.RouteLine, new List<Coordinate>
                    {
                        new(originLng, originLat), road, new(destLng, destLat)
                    }));
                }
            }

            return (callsUsed, null);
        }

        private async Task<OrbitDetourResult> TryOrbitDetourAsync(
            string baseUrl,
            double originLng, double originLat,
            double destLng, double destLat,
            List<FloodPolygon> impassableZones,
            List<Geometry> zoneBuffers,
            double bufferDegrees,
            int maxOsrmCalls)
        {
            var result = new OrbitDetourResult();
            if (impassableZones.Count == 0 || maxOsrmCalls < 3) return result;

            var minX = double.MaxValue;
            var minY = double.MaxValue;
            var maxX = double.MinValue;
            var maxY = double.MinValue;
            foreach (var zone in impassableZones)
            {
                var env = zone.ZoneGeometry.Buffer(bufferDegrees * 1.2).EnvelopeInternal;
                minX = Math.Min(minX, env.MinX);
                minY = Math.Min(minY, env.MinY);
                maxX = Math.Max(maxX, env.MaxX);
                maxY = Math.Max(maxY, env.MaxY);
            }

            var cx = (minX + maxX) / 2;
            var cy = (minY + maxY) / 2;
            var radiusLng = (maxX - minX) / 2 + bufferDegrees * 4;
            var radiusLat = (maxY - minY) / 2 + bufferDegrees * 4;

            var orbitPoints = new List<(double Lng, double Lat)>();
            for (var i = 0; i < 12; i++)
            {
                var angle = (Math.PI * 2 * i) / 12;
                orbitPoints.Add((cx + Math.Cos(angle) * radiusLng, cy + Math.Sin(angle) * radiusLat));
            }

            orbitPoints.Add((minX - bufferDegrees * 3, cy));
            orbitPoints.Add((maxX + bufferDegrees * 3, cy));
            orbitPoints.Add((cx, minY - bufferDegrees * 3));
            orbitPoints.Add((cx, maxY + bufferDegrees * 3));

            var seen = new HashSet<string>();
            foreach (var (lng, lat) in orbitPoints)
            {
                if (result.OsrmCallsUsed >= maxOsrmCalls) break;
                if (!IsPointOutsideAllZones(lng, lat, impassableZones, bufferDegrees)) continue;

                var road = await SnapToRoadAsync(baseUrl, lng, lat);
                result.OsrmCallsUsed++;
                if (road == null) continue;
                if (!IsPointOutsideAllZones(road.X, road.Y, impassableZones, bufferDegrees)) continue;

                var key = $"{road.X:F4},{road.Y:F4}";
                if (!seen.Add(key)) continue;

                if (result.OsrmCallsUsed >= maxOsrmCalls) break;
                var route = await RequestRouteThroughWaypointsAsync(baseUrl, new List<Coordinate>
                {
                    new(originLng, originLat), road, new(destLng, destLat)
                }, includeSteps: false);
                result.OsrmCallsUsed++;

                var hit = TryParseSafeRoute(route, impassableZones, zoneBuffers);
                if (hit.HasValue)
                {
                    result.FoundSafe = true;
                    result.Route = hit.Value.Route;
                    result.RouteLine = hit.Value.RouteLine;
                    result.Waypoints = new List<Coordinate>
                    {
                        new(originLng, originLat), road, new(destLng, destLat)
                    };
                    return result;
                }
            }

            return result;
        }

        private sealed class OrbitDetourResult
        {
            public bool FoundSafe { get; set; }
            public int OsrmCallsUsed { get; set; }
            public JsonElement? Route { get; set; }
            public Geometry? RouteLine { get; set; }
            public List<Coordinate> Waypoints { get; set; } = new();
        }

        private async Task<(JsonElement Route, Geometry RouteLine)?> TryAlternativeRoutesAsync(
            string baseUrl,
            double originLng, double originLat,
            double destLng, double destLat,
            List<FloodPolygon> impassableZones,
            List<Geometry> zoneBuffers)
        {
            var response = await RequestRouteAsync(baseUrl, true, false, originLng, originLat, destLng, destLat);
            if (response == null) return null;

            if (!response.Value.TryGetProperty("routes", out var routes)) return null;

            foreach (var routeElement in routes.EnumerateArray())
            {
                var routeDoc = JsonDocument.Parse($"{{\"routes\":[{routeElement.GetRawText()}]}}");
                var routeLine = ParseRouteGeometry(routeDoc.RootElement);
                if (routeLine == null) continue;

                if (GetIntersectingZones(routeLine, impassableZones, zoneBuffers).Count == 0)
                {
                    return (routeDoc.RootElement.Clone(), routeLine);
                }
            }

            return null;
        }

        private (JsonElement Route, Geometry RouteLine)? TryParseSafeRoute(
            JsonElement? routeDoc, List<FloodPolygon> impassableZones, List<Geometry> zoneBuffers)
        {
            if (routeDoc == null) return null;
            var line = ParseRouteGeometry(routeDoc.Value);
            if (line == null) return null;
            if (GetIntersectingZones(line, impassableZones, zoneBuffers).Count > 0) return null;
            return (routeDoc.Value, line);
        }

        private static bool IsPointOutsideAllZones(
            double lng, double lat, List<FloodPolygon> zones, double bufferDegrees)
        {
            var pt = Gf.CreatePoint(new Coordinate(lng, lat));
            return zones.All(z => !z.ZoneGeometry.Buffer(bufferDegrees).Intersects(pt));
        }

        private async Task<List<FloodPolygon>> LoadImpassableZonesForVehicleAsync(string vehicleTypeId)
        {
            var maxDepth = VehiclePassabilityService.GetMaxWadingDepthCm(vehicleTypeId);
            var polygons = await _db.FloodPolygons
                .Include(p => p.SensorNode)
                .ThenInclude(s => s!.TelemetryReadings)
                .ToListAsync();

            var impassable = new List<FloodPolygon>();
            foreach (var polygon in polygons)
            {
                var depth = polygon.SensorNode?.TelemetryReadings
                    .OrderByDescending(t => t.RecordedAt)
                    .FirstOrDefault()?.WaterDepthCM ?? 0;

                if (depth >= maxDepth)
                    impassable.Add(polygon);
            }
            return impassable;
        }

        private async Task<decimal> GetZoneWaterDepthAsync(FloodPolygon zone)
        {
            if (zone.SensorNode?.TelemetryReadings?.Any() == true)
            {
                return zone.SensorNode.TelemetryReadings
                    .OrderByDescending(t => t.RecordedAt)
                    .First().WaterDepthCM;
            }

            var node = await _db.SensorNodes
                .Include(s => s.TelemetryReadings)
                .FirstOrDefaultAsync(s => s.NodeId == zone.NodeId);

            return node?.TelemetryReadings.OrderByDescending(t => t.RecordedAt).FirstOrDefault()?.WaterDepthCM ?? 0;
        }

        private async Task<List<RouteZoneCheck>> BuildZoneChecksAsync(
            Geometry? routeLine, string vehicleTypeId, double bufferDegrees)
        {
            if (routeLine == null) return new List<RouteZoneCheck>();

            var polygons = await _db.FloodPolygons
                .Include(p => p.SensorNode)
                .ThenInclude(s => s!.TelemetryReadings)
                .ToListAsync();

            var checks = new List<RouteZoneCheck>();
            foreach (var zone in polygons)
            {
                if (!RouteHitsZone(routeLine, zone, bufferDegrees)) continue;

                var depth = zone.SensorNode?.TelemetryReadings
                    .OrderByDescending(t => t.RecordedAt)
                    .FirstOrDefault()?.WaterDepthCM ?? 0;

                var passable = VehiclePassabilityService.Classify(depth, vehicleTypeId);
                checks.Add(new RouteZoneCheck
                {
                    PolygonId = zone.PolygonId.ToString(),
                    Location = zone.SensorNode?.LocationName ?? "Unknown",
                    WaterDepthCm = (double)depth,
                    Passable = passable == Models.VehiclePassability.Passable,
                    PassabilityLabel = VehiclePassabilityService.GetPassabilityLabel(depth, vehicleTypeId)
                });
            }
            return checks;
        }

        private async Task<List<RouteZoneCheck>> BuildBlockedZonesAsync(
            List<FloodPolygon> remainingHits, string vehicleTypeId)
        {
            var blocked = new List<RouteZoneCheck>();
            foreach (var zone in remainingHits)
            {
                var depth = await GetZoneWaterDepthAsync(zone);
                blocked.Add(new RouteZoneCheck
                {
                    PolygonId = zone.PolygonId.ToString(),
                    Location = zone.SensorNode?.LocationName ?? "Unknown",
                    WaterDepthCm = (double)depth,
                    Passable = false,
                    PassabilityLabel = VehiclePassabilityService.GetPassabilityLabel(depth, vehicleTypeId),
                    GeoJson = GeoJsonHelper.ToGeoJson(zone.ZoneGeometry)
                });
            }
            return blocked;
        }

        private static List<FloodPolygon> GetIntersectingZones(
            Geometry routeLine, List<FloodPolygon> zones, List<Geometry> zoneBuffers)
        {
            var hits = new List<FloodPolygon>();
            for (var i = 0; i < zones.Count; i++)
            {
                if (routeLine.Intersects(zoneBuffers[i]))
                    hits.Add(zones[i]);
            }
            return hits
                .OrderByDescending(z => z.DangerLevel)
                .ThenBy(z => DistanceAlongRoute(routeLine, z.ZoneGeometry.Centroid))
                .ToList();
        }

        private static List<FloodPolygon> GetIntersectingZones(
            Geometry routeLine, List<FloodPolygon> zones, double bufferDegrees)
        {
            return zones
                .Where(z => RouteHitsZone(routeLine, z, bufferDegrees))
                .OrderByDescending(z => z.DangerLevel)
                .ThenBy(z => DistanceAlongRoute(routeLine, z.ZoneGeometry.Centroid))
                .ToList();
        }

        private static bool RouteHitsZone(Geometry routeLine, FloodPolygon zone, double bufferDegrees)
        {
            var buffered = zone.ZoneGeometry.Buffer(bufferDegrees);
            return routeLine.Intersects(buffered);
        }

        private static double MetersToDegrees(double meters, double latitude)
        {
            var latDegrees = meters / 111_320.0;
            var lngDegrees = meters / (111_320.0 * Math.Cos(latitude * Math.PI / 180.0));
            return Math.Max(latDegrees, lngDegrees);
        }

        private static double DistanceAlongRoute(Geometry routeLine, Point zoneCenter)
        {
            if (routeLine is not LineString line || line.IsEmpty) return 0;
            try
            {
                var indexed = new LengthIndexedLine(line);
                return indexed.Project(zoneCenter.Coordinate);
            }
            catch
            {
                return routeLine.Distance(zoneCenter);
            }
        }

        private static List<Coordinate> BuildOrderedWaypoints(
            List<Coordinate> waypoints, double originLng, double originLat, double destLng, double destLat)
        {
            var result = new List<Coordinate> { waypoints[0] };
            var intermediates = waypoints.Skip(1).ToList();
            if (intermediates.Count > 0)
            {
                var dx = destLng - originLng;
                var dy = destLat - originLat;
                var len = Math.Sqrt(dx * dx + dy * dy);
                result.AddRange(intermediates.OrderBy(w =>
                    len < 1e-9 ? 0 : ((w.X - originLng) * dx + (w.Y - originLat) * dy) / len));
            }
            result.Add(new Coordinate(destLng, destLat));
            return result;
        }

        private static List<Coordinate> AppendBypass(List<Coordinate> waypoints, Coordinate bypass)
        {
            var copy = new List<Coordinate>(waypoints);
            copy.Add(bypass);
            return copy;
        }

        private static bool IsValidBypassPoint(FloodPolygon zone, Coordinate coord, double bufferDegrees)
        {
            var pt = Gf.CreatePoint(coord);
            var buffered = zone.ZoneGeometry.Buffer(bufferDegrees);
            return !zone.ZoneGeometry.Intersects(pt) && !buffered.Intersects(pt);
        }

        private async Task<Coordinate?> SnapToRoadAsync(string baseUrl, double lng, double lat)
        {
            var url = $"{baseUrl.TrimEnd('/')}/nearest/v1/driving/" +
                $"{lng.ToString(System.Globalization.CultureInfo.InvariantCulture)}," +
                $"{lat.ToString(System.Globalization.CultureInfo.InvariantCulture)}?number=1";

            try
            {
                var response = await _http.GetAsync(url);
                if (!response.IsSuccessStatusCode) return null;

                var json = await response.Content.ReadAsStringAsync();
                var doc = JsonDocument.Parse(json);
                if (doc.RootElement.GetProperty("code").GetString() != "Ok") return null;

                var location = doc.RootElement.GetProperty("waypoints")[0].GetProperty("location");
                return new Coordinate(location[0].GetDouble(), location[1].GetDouble());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OSRM nearest snap failed");
                return null;
            }
        }

        private sealed class PerimeterDetourResult
        {
            public bool FoundSafe { get; set; }
            public int OsrmCallsUsed { get; set; }
            public JsonElement Route { get; set; }
            public Geometry? RouteLine { get; set; }
            public Coordinate BypassPoint { get; set; }
        }

        private static List<Coordinate> GenerateBypassCandidates(
            FloodPolygon zone,
            Geometry routeLine,
            double originLng, double originLat,
            double destLng, double destLat,
            List<Coordinate> existingWaypoints,
            double bufferDegrees)
        {
            var centroid = zone.ZoneGeometry.Centroid;
            var env = zone.ZoneGeometry.EnvelopeInternal;
            var zoneRadius = Math.Max(env.Width, env.Height) / 2 + bufferDegrees * 2;

            var routeDx = destLng - originLng;
            var routeDy = destLat - originLat;
            var routeLen = Math.Sqrt(routeDx * routeDx + routeDy * routeDy);

            var scored = new List<(Coordinate coord, double score)>();

            if (routeLen > 1e-9)
            {
                var perpLng = -routeDy / routeLen;
                var perpLat = routeDx / routeLen;
                foreach (var sign in new[] { -1.0, 1.0 })
                {
                foreach (var distMul in new[] { 2.0, 3.5, 5.0, 7.0, 9.0 })
                    {
                        TryAddBypassCandidate(scored, zone,
                            centroid.X + perpLng * zoneRadius * sign * distMul,
                            centroid.Y + perpLat * zoneRadius * sign * distMul,
                            routeLine, originLng, originLat, destLng, destLat, bufferDegrees);
                    }
                }
            }

            var corners = new[]
            {
                (env.MinX, env.MinY), (env.MaxX, env.MinY),
                (env.MaxX, env.MaxY), (env.MinX, env.MaxY)
            };
            foreach (var (cx, cy) in corners)
            {
                var awayLng = cx - centroid.X;
                var awayLat = cy - centroid.Y;
                var awayLen = Math.Sqrt(awayLng * awayLng + awayLat * awayLat);
                if (awayLen < 1e-9) continue;
                var pushDist = bufferDegrees * 4;
                TryAddBypassCandidate(scored, zone,
                    cx + awayLng / awayLen * pushDist,
                    cy + awayLat / awayLen * pushDist,
                    routeLine, originLng, originLat, destLng, destLat, bufferDegrees);
            }

            return scored
                .Where(c => !existingWaypoints.Any(w =>
                    Math.Abs(w.X - c.coord.X) < 0.0003 && Math.Abs(w.Y - c.coord.Y) < 0.0003))
                .OrderBy(c => c.score)
                .Select(c => c.coord)
                .Distinct()
                .Take(16)
                .ToList();
        }

        private static void TryAddBypassCandidate(
            List<(Coordinate coord, double score)> candidates,
            FloodPolygon zone,
            double lng, double lat,
            Geometry routeLine,
            double originLng, double originLat,
            double destLng, double destLat,
            double bufferDegrees)
        {
            var pt = Gf.CreatePoint(new Coordinate(lng, lat));
            if (zone.ZoneGeometry.Contains(pt) || zone.ZoneGeometry.Intersects(pt))
                return;

            var buffered = zone.ZoneGeometry.Buffer(bufferDegrees);
            if (buffered.Contains(pt) || buffered.Intersects(pt))
                return;

            var detourCost = Math.Abs(lng - (originLng + destLng) / 2) + Math.Abs(lat - (originLat + destLat) / 2);
            var distFromRoute = routeLine.Distance(pt);

            var destDist = Math.Sqrt((lng - destLng) * (lng - destLng) + (lat - destLat) * (lat - destLat));
            var originDist = Math.Sqrt((lng - originLng) * (lng - originLng) + (lat - originLat) * (lat - originLat));
            var forwardBonus = originDist > destDist ? -0.001 : 0;

            candidates.Add((pt.Coordinate, detourCost + distFromRoute * 0.5 + forwardBonus));
        }

        private async Task<JsonElement?> RequestRouteThroughWaypointsAsync(
            string baseUrl, List<Coordinate> waypoints, bool includeSteps = true)
        {
            var coords = new List<double>();
            foreach (var wp in waypoints)
            {
                coords.Add(wp.X);
                coords.Add(wp.Y);
            }
            return await RequestRouteAsync(baseUrl, false, includeSteps, coords.ToArray());
        }

        private async Task<JsonElement?> RequestRouteAsync(
            string baseUrl, bool alternatives, bool includeSteps, params double[] coords)
        {
            if (coords.Length % 2 != 0 || coords.Length < 4) return null;

            var coordPairs = new List<string>();
            for (var i = 0; i < coords.Length; i += 2)
            {
                coordPairs.Add($"{coords[i].ToString(System.Globalization.CultureInfo.InvariantCulture)},{coords[i + 1].ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            }

            var altParams = alternatives ? "&alternatives=true&number=3" : "";
            var stepsParam = includeSteps ? "true" : "false";
            var url = $"{baseUrl.TrimEnd('/')}/route/v1/driving/{string.Join(";", coordPairs)}?overview=full&geometries=geojson&steps={stepsParam}{altParams}";

            try
            {
                var response = await _http.GetAsync(url);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("OSRM returned {Status} for {Url}", response.StatusCode, url);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var doc = JsonDocument.Parse(json);
                var code = doc.RootElement.GetProperty("code").GetString();
                if (code != "Ok")
                {
                    _logger.LogWarning("OSRM returned code {Code} for {Url}", code, url);
                    return null;
                }
                return doc.RootElement.Clone();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OSRM request failed");
                return null;
            }
        }

        private Geometry? ParseRouteGeometry(JsonElement routeDoc)
        {
            try
            {
                var geometry = routeDoc.GetProperty("routes")[0].GetProperty("geometry");
                var geom = GeoReader.Read<Geometry>(geometry.GetRawText());

                if (geom is LineString line)
                    return line;

                if (geom is MultiLineString multi)
                {
                    var coords = new List<Coordinate>();
                    foreach (LineString part in multi.Geometries)
                    {
                        foreach (var c in part.Coordinates)
                        {
                            if (coords.Count == 0 || !c.Equals2D(coords[^1]))
                                coords.Add(c);
                        }
                    }
                    return coords.Count >= 2 ? Gf.CreateLineString(coords.ToArray()) : null;
                }

                return geom;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to parse route geometry");
                return null;
            }
        }

        private static List<RouteStep> ExtractSteps(JsonElement routeElement)
        {
            var steps = new List<RouteStep>();
            if (!routeElement.TryGetProperty("legs", out var legs)) return steps;

            foreach (var leg in legs.EnumerateArray())
            {
                if (!leg.TryGetProperty("steps", out var legSteps)) continue;
                foreach (var step in legSteps.EnumerateArray())
                {
                    var instruction = step.TryGetProperty("maneuver", out var maneuver)
                        && maneuver.TryGetProperty("instruction", out var instr)
                        ? instr.GetString() ?? "Continue"
                        : "Continue";

                    steps.Add(new RouteStep
                    {
                        Instruction = instruction,
                        DistanceMeters = step.GetProperty("distance").GetDouble(),
                        DurationSeconds = step.GetProperty("duration").GetDouble()
                    });
                }
            }

            return steps;
        }
    }

    public class RouteStep
    {
        public string Instruction { get; set; } = string.Empty;
        public double DistanceMeters { get; set; }
        public double DurationSeconds { get; set; }
    }

    public class SafeRouteResult
    {
        public JsonElement? RouteGeoJson { get; set; }
        public double DistanceMeters { get; set; }
        public double DurationSeconds { get; set; }
        public bool IsSafe { get; set; }
        public List<string> Warnings { get; set; } = new();
        public List<string> AvoidedZones { get; set; } = new();
        public List<RouteZoneCheck> BlockedZones { get; set; } = new();
        public int RerouteCount { get; set; }
        public List<RouteStep> Steps { get; set; } = new();
        public string VehicleTypeId { get; set; } = "sedan";
        public string VehicleName { get; set; } = "Sedan";
        public int MaxWadingDepthCm { get; set; }
        public List<RouteZoneCheck> ZoneChecks { get; set; } = new();
    }

    public class RouteZoneCheck
    {
        public string PolygonId { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public double WaterDepthCm { get; set; }
        public bool Passable { get; set; }
        public string PassabilityLabel { get; set; } = string.Empty;
        public object? GeoJson { get; set; }
    }
}
