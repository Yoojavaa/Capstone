using capsproject.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace capsproject.Controllers.Api
{
    [Authorize(Roles = "Driver,Admin")]
    [ApiController]
    [Route("api/[controller]")]
    public class GeocodeController : ControllerBase
    {
        private readonly GeocodingService _geocoding;

        public GeocodeController(GeocodingService geocoding)
        {
            _geocoding = geocoding;
        }

        [HttpGet("search")]
        public async Task<IActionResult> Search([FromQuery] string q)
        {
            if (string.IsNullOrWhiteSpace(q) || q.Length < 2)
                return BadRequest(new { error = "Enter at least 2 characters to search." });

            var results = await _geocoding.SearchAsync(q);
            return Ok(results.Select(r => new
            {
                displayName = r.DisplayName,
                lat = r.Lat,
                lng = r.Lng
            }));
        }
    }
}
