using capsproject.Data;
using capsproject.Models;
using capsproject.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace capsproject.Controllers
{
    [Authorize(Roles = "Admin")]
    public class AdminController : Controller
    {
        private readonly DriveWiseContext _db;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly FloodStatusService _floodStatus;

        public AdminController(
            DriveWiseContext db,
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager,
            FloodStatusService floodStatus)
        {
            _db = db;
            _userManager = userManager;
            _roleManager = roleManager;
            _floodStatus = floodStatus;
        }

        public IActionResult Index() => RedirectToAction(nameof(Overview));

        public IActionResult Map() => RedirectToAction("Map", "Dashboard");

        public async Task<IActionResult> Overview()
        {
            var model = await BuildOverviewAsync();
            ViewBag.Title = "Admin Overview";
            ViewBag.UnreadAlerts = model.RecentAlerts.Count(a => a.Success == false);
            return View(model);
        }

        public async Task<IActionResult> Sensors()
        {
            var model = await BuildOverviewAsync();
            ViewBag.Title = "Sensor Management";
            ViewBag.UnreadAlerts = model.RecentAlerts.Count(a => a.Success == false);
            return View(model.Sensors);
        }

        public async Task<IActionResult> Users()
        {
            var users = await BuildUsersAsync();
            ViewBag.Title = "User Management";
            ViewBag.UnreadAlerts = await _db.AlertLogs.CountAsync(a => !a.Success);
            return View(users);
        }

        public async Task<IActionResult> AuditLogs()
        {
            var logs = await _db.AuditLogs
                .AsNoTracking()
                .OrderByDescending(a => a.CreatedAt)
                .Take(100)
                .Select(a => new AdminAuditLogSummary
                {
                    AuditLogId = a.AuditLogId,
                    CreatedAt = a.CreatedAt,
                    Actor = a.Actor,
                    Action = a.Action,
                    Target = a.Target,
                    Details = a.Details
                })
                .ToListAsync();

            ViewBag.Title = "Audit Logs";
            ViewBag.UnreadAlerts = await _db.AlertLogs.CountAsync(a => !a.Success);
            return View(logs);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleUserSms(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user != null)
            {
                user.AlertSmsEnabled = !user.AlertSmsEnabled;
                await _userManager.UpdateAsync(user);
                await LogAuditAsync("ToggleUserSms", user.Email ?? user.Id, $"Alert SMS notifications {(user.AlertSmsEnabled ? "enabled" : "disabled")}." );
            }

            return RedirectToAction(nameof(Users));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleUserAdminRole(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user != null)
            {
                if (user.Id == _userManager.GetUserId(User))
                {
                    await LogAuditAsync("ToggleUserAdminRoleBlocked", user.Email ?? user.Id, "Attempted to modify own admin role.");
                    TempData["AdminMessage"] = "You cannot remove your own Admin role while signed in.";
                    return RedirectToAction(nameof(Users));
                }

                if (!await _roleManager.RoleExistsAsync("Admin"))
                    await _roleManager.CreateAsync(new IdentityRole("Admin"));

                if (await _userManager.IsInRoleAsync(user, "Admin"))
                {
                    await _userManager.RemoveFromRoleAsync(user, "Admin");
                    await LogAuditAsync("RemoveUserAdminRole", user.Email ?? user.Id, "Admin role removed.");
                }
                else
                {
                    await _userManager.AddToRoleAsync(user, "Admin");
                    await LogAuditAsync("AddUserAdminRole", user.Email ?? user.Id, "Admin role granted.");
                }
            }

            return RedirectToAction(nameof(Users));
        }

        public async Task<IActionResult> Alerts()
        {
            var alerts = await _db.AlertLogs
                .OrderByDescending(a => a.SentAt)
                .Take(100)
                .Select(a => new AdminAlertSummary
                {
                    AlertLogId = a.AlertLogId,
                    SentAt = a.SentAt,
                    Message = a.Message,
                    RecipientPhone = a.RecipientPhone,
                    Success = a.Success
                })
                .ToListAsync();

            ViewBag.Title = "Alert Management";
            ViewBag.UnreadAlerts = alerts.Count(a => !a.Success);
            return View(alerts);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleRecipient(Guid recipientId)
        {
            var recipient = await _db.AlertRecipients.FirstOrDefaultAsync(r => r.RecipientId == recipientId);
            if (recipient != null)
            {
                recipient.IsActive = !recipient.IsActive;
                await _db.SaveChangesAsync();
                await LogAuditAsync("ToggleRecipient", recipient.Name, $"Recipient {(recipient.IsActive ? "enabled" : "disabled")}." );
            }

            return RedirectToAction(nameof(Settings));
        }

        public async Task<IActionResult> Settings()
        {
            var recipients = await _db.AlertRecipients.OrderBy(r => r.Name).ToListAsync();

            var model = new AdminSettingsViewModel
            {
                ActiveRecipients = recipients.Count(r => r.IsActive),
                Recipients = recipients
            };

            ViewBag.Title = "System Settings";
            ViewBag.UnreadAlerts = await _db.AlertLogs.CountAsync(a => !a.Success);
            return View(model);
        }

        private async Task<AdminOverviewViewModel> BuildOverviewAsync()
        {
            var thresholds = await _floodStatus.GetThresholdsAsync();

            var sensors = await _db.SensorNodes
                .AsNoTracking()
                .Include(s => s.TelemetryReadings)
                .OrderBy(s => s.LocationName)
                .ToListAsync();

            var sensorSummaries = sensors.Select(s =>
            {
                var latest = s.TelemetryReadings.OrderByDescending(t => t.RecordedAt).FirstOrDefault();
                var depth = latest?.WaterDepthCM ?? 0;
                var status = _floodStatus.Classify(depth, thresholds).ToString();

                return new AdminSensorSummary
                {
                    NodeId = s.NodeId.ToString(),
                    LocationName = s.LocationName,
                    IsActive = s.IsActive,
                    BaseElevationMeter = (double)s.BaseElevationMeter,
                    Latitude = s.Coordinates?.Y,
                    Longitude = s.Coordinates?.X,
                    LatestWaterDepthCm = (double)depth,
                    LatestStatus = status,
                    LatestRecordedAt = latest?.RecordedAt
                };
            }).ToList();

            var userList = await BuildUsersAsync();
            var alerts = await _db.AlertLogs
                .AsNoTracking()
                .OrderByDescending(a => a.SentAt)
                .Take(10)
                .Select(a => new AdminAlertSummary
                {
                    AlertLogId = a.AlertLogId,
                    SentAt = a.SentAt,
                    Message = a.Message,
                    RecipientPhone = a.RecipientPhone,
                    Success = a.Success
                })
                .ToListAsync();

            return new AdminOverviewViewModel
            {
                TotalSensors = sensorSummaries.Count,
                ActiveSensors = sensorSummaries.Count(s => s.IsActive),
                InactiveSensors = sensorSummaries.Count(s => !s.IsActive),
                TotalUsers = userList.Count,
                AdminUsers = userList.Count(u => u.Roles.Contains("Admin")),
                TotalAlerts = await _db.AlertLogs.CountAsync(),
                FailedAlerts = await _db.AlertLogs.CountAsync(a => !a.Success),
                Sensors = sensorSummaries,
                Users = userList,
                RecentAlerts = alerts
            };
        }

        private async Task<List<AdminUserSummary>> BuildUsersAsync()
        {
            var users = await _userManager.Users
                .AsNoTracking()
                .OrderBy(u => u.Email)
                .ToListAsync();

            var summaries = new List<AdminUserSummary>();
            foreach (var user in users)
            {
                summaries.Add(new AdminUserSummary
                {
                    Id = user.Id,
                    Email = user.Email ?? string.Empty,
                    FullName = user.FullName,
                    PhoneNumber = user.PhoneNumber ?? string.Empty,
                    EmailConfirmed = user.EmailConfirmed,
                    PhoneNumberConfirmed = user.PhoneNumberConfirmed,
                    LockoutEnabled = user.LockoutEnabled,
                    Roles = await _userManager.GetRolesAsync(user)
                });
            }

            return summaries;
        }

        private async Task LogAuditAsync(string action, string target, string details)
        {
            _db.AuditLogs.Add(new AuditLog
            {
                CreatedAt = DateTime.UtcNow,
                Actor = User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "Unknown",
                Action = action,
                Target = target,
                Details = details
            });

            await _db.SaveChangesAsync();
        }
    }
}