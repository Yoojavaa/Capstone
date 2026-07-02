using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

namespace capsproject.Services
{
    public static class GeoJsonHelper
    {
        private static readonly GeoJsonWriter Writer = new();

        public static object? ToGeoJson(Geometry? geometry)
        {
            if (geometry == null) return null;
            var json = Writer.Write(geometry);
            return System.Text.Json.JsonSerializer.Deserialize<object>(json);
        }
    }
}
