using capsproject.Data;
using capsproject.Models;
using capsproject.Services;
using DriveWise.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DriveWise.Controllers
{
    [Authorize(Roles = "Admin")]
    public class DashboardController : Controller
    {
        private readonly DashboardService _dashboard;
        private readonly DriveWiseContext _db;

        public DashboardController(DashboardService dashboard, DriveWiseContext db)
        {
            _dashboard = dashboard;
            _db = db;
        }

        public async Task<ActionResult> Index()
        {
            return RedirectToAction("Overview", "Admin");
        }

        public async Task<ActionResult> Map()
        {
            var model = await LoadDashboardAsync("Live Map");
            return View(model);
        }

        public async Task<ActionResult> RoutePlanner()
        {
            return RedirectToAction(nameof(Index));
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
