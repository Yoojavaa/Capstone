using capsproject.Data;
using capsproject.Models;
using capsproject.Services;
using DriveWise.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DriveWise.Controllers
{
    [Authorize(Roles = "Driver")]
    public class DashboardController : Controller
    {
        private readonly DashboardService _dashboard;
        private readonly DriveWiseContext _db;
        private readonly IConfiguration _config;

        public DashboardController(DashboardService dashboard, DriveWiseContext db, IConfiguration config)
        {
            _dashboard = dashboard;
            _db = db;
            _config = config;
        }

        public async Task<ActionResult> Index()
        {
            var model = await LoadDashboardAsync("Monitoring Dashboard");
            return View(model);
        }

        public async Task<ActionResult> Map()
        {
            var model = await LoadDashboardAsync("Live Map");
            return View(model);
        }

        public async Task<ActionResult> RoutePlanner()
        {
            var model = await LoadDashboardAsync("Route Planner");
            var demoSection = _config.GetSection("DemoMode");
            var demoEnabled = demoSection.GetValue<bool>("Enabled") || Request.Query.ContainsKey("demo");
            ViewBag.DemoMode = new
            {
                enabled = demoEnabled,
                autoNavigate = demoSection.GetValue("AutoNavigate", true),
                originLat = demoSection.GetValue("OriginLat", 7.07),
                originLng = demoSection.GetValue("OriginLng", 125.605),
                originLabel = demoSection.GetValue<string>("OriginLabel") ?? "Your current location",
                destinationLocation = demoSection.GetValue<string>("DestinationLocation") ?? "Toril - Diversion Rd",
                vehicleType = demoSection.GetValue<string>("VehicleType") ?? "truck",
                gpsAcquireMs = demoSection.GetValue("GpsAcquireMs", 1400),
                afterOriginMs = demoSection.GetValue("AfterOriginMs", 700),
                beforeRouteMs = demoSection.GetValue("BeforeRouteMs", 900),
                beforeNavigationMs = demoSection.GetValue("BeforeNavigationMs", 2200),
                navigationDurationSec = demoSection.GetValue("NavigationDurationSec", 90),
                navigationTickMs = demoSection.GetValue("NavigationTickMs", 900)
            };
            return View(model);
        }

        public async Task<ActionResult> Sensors()
        {
            var model = await LoadDashboardAsync("Sensors");
            return View(model);
        }

        public async Task<ActionResult> Alerts()
        {
            var model = await LoadDashboardAsync("Alerts");
            ViewBag.AlertLogs = await _db.AlertLogs
                .OrderByDescending(a => a.SentAt)
                .Take(50)
                .ToListAsync();
            return View(model);
        }

        [HttpGet]
        public async Task<JsonResult> Refresh()
        {
            var payload = await _dashboard.BuildRefreshPayloadAsync();
            return Json(payload);
        }

        private async Task<DashboardViewModel> LoadDashboardAsync(string title)
        {
            var model = await _dashboard.BuildDashboardAsync();
            ViewBag.Title = title;
            ViewBag.UnreadAlerts = model.UnreadAlerts;
            return model;
        }
    }
}
