using System.Text.Json;

namespace capsproject.Services
{
    public class GeocodingService
    {
        private readonly HttpClient _http;
        private readonly ILogger<GeocodingService> _logger;

        public GeocodingService(HttpClient http, ILogger<GeocodingService> logger)
        {
            _http = http;
            _logger = logger;
        }

        public async Task<List<GeocodeResult>> SearchAsync(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return new List<GeocodeResult>();

            var encoded = Uri.EscapeDataString($"{query}, Davao City, Philippines");
            var url = $"https://nominatim.openstreetmap.org/search?q={encoded}&format=json&limit=6&countrycodes=ph";

            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", "DriveWise-Capstone/1.0");

                var response = await _http.SendAsync(request);
                if (!response.IsSuccessStatusCode) return new List<GeocodeResult>();

                var json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);

                return doc.RootElement.EnumerateArray()
                    .Select(item => new GeocodeResult
                    {
                        DisplayName = item.GetProperty("display_name").GetString() ?? "",
                        Lat = double.Parse(item.GetProperty("lat").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
                        Lng = double.Parse(item.GetProperty("lon").GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                    })
                    .Where(r => r.Lat >= 6.8 && r.Lat <= 7.3 && r.Lng >= 125.4 && r.Lng <= 125.8)
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Geocoding search failed for {Query}", query);
                return new List<GeocodeResult>();
            }
        }
    }

    public class GeocodeResult
    {
        public string DisplayName { get; set; } = string.Empty;
        public double Lat { get; set; }
        public double Lng { get; set; }
    }
}
