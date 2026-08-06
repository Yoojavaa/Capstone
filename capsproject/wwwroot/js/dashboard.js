// DriveWise — monitoring dashboard client behavior
(function () {
    "use strict";

    function tick() {
        var now = new Date();
        var timeEl = document.getElementById("clockTime");
        var dateEl = document.getElementById("clockDate");
        if (timeEl) {
            timeEl.textContent = now.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" });
        }
        if (dateEl) {
            dateEl.textContent = now.toLocaleDateString([], { day: "2-digit", month: "short", year: "numeric", weekday: "long" });
        }
    }
    tick();
    setInterval(tick, 1000);

    var toggleBtn = document.getElementById("sidebarToggle");
    var sidebar = document.querySelector(".sidebar");
    var navItems = document.querySelectorAll(".nav-item");
    var mainArea = document.querySelector(".main-area");

    if (toggleBtn && sidebar) {
        toggleBtn.addEventListener("click", function (e) {
            e.preventDefault();
            e.stopPropagation();
            // On small screens, open/close using 'open' class (overlay)
            if (window.innerWidth <= 1024) {
                sidebar.classList.toggle("open");
            } else {
                // On larger screens, toggle collapsed state for a compact sidebar
                sidebar.classList.toggle("collapsed");
            }
        });
    }

    function setActiveNavItem() {
        var currentPath = window.location.pathname.toLowerCase();
        navItems.forEach(function (item) { item.classList.remove("active"); });

        navItems.forEach(function (item) {
            try {
                var href = item.getAttribute('href');
                if (!href) return;
                // Resolve relative URLs to absolute path
                var linkPath = new URL(href, window.location.origin).pathname.toLowerCase();
                if (linkPath === "/" && (currentPath === "/" || currentPath === "")) {
                    item.classList.add('active');
                } else if (currentPath === linkPath || currentPath.startsWith(linkPath) || linkPath.startsWith(currentPath)) {
                    item.classList.add('active');
                }
            } catch (err) {
                // ignore malformed hrefs
            }
        });

        if (!document.querySelector('.nav-item.active')) {
            // fallback to Dashboard link
            var dashboardItem = Array.from(navItems).find(function (it) {
                var h = it.getAttribute('href') || '';
                return /dashboard/i.test(h);
            });
            if (dashboardItem) dashboardItem.classList.add('active');
        }
    }
    setActiveNavItem();

    if (mainArea && sidebar) {
        mainArea.addEventListener("click", function () {
            if (window.innerWidth <= 1024 && sidebar.classList.contains("open")) {
                sidebar.classList.remove("open");
            }
        });
        window.addEventListener("resize", function () {
            if (window.innerWidth > 1024) sidebar.classList.remove("open");
        });
    }

    var chartCanvas = document.getElementById("waterLevelChart");
    var chartInstance = null;

    function initChart() {
        if (!chartCanvas || !window.Chart || !window.__waterLevelData) return;
        var labels = window.__waterLevelLabels || [];
        var data = window.__waterLevelData || [];
        var normalT = window.__normalThreshold || 30;
        var warningT = window.__warningThreshold || 70;
        var pointColors = data.map(function (v) {
            if (v < normalT) return "#16a34a";
            if (v < warningT) return "#d97706";
            return "#dc2626";
        });
        var ctx = chartCanvas.getContext("2d");
        var gradient = ctx.createLinearGradient(0, 0, 0, 220);
        gradient.addColorStop(0, "rgba(220, 38, 38, 0.15)");
        gradient.addColorStop(1, "rgba(220, 38, 38, 0)");
        chartInstance = new Chart(ctx, {
            type: "line",
            data: {
                labels: labels,
                datasets: [{
                    label: "Water Level (cm)",
                    data: data,
                    borderColor: "#dc2626",
                    backgroundColor: gradient,
                    pointBackgroundColor: pointColors,
                    pointBorderColor: "#fff",
                    pointRadius: 5,
                    borderWidth: 2.5,
                    tension: 0.35,
                    fill: true
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                plugins: { legend: { display: false } },
                scales: {
                    y: { min: 0, max: 100, ticks: { stepSize: 25, color: "#7a8190", font: { size: 11 } }, grid: { color: "#eef0f3" } },
                    x: { ticks: { color: "#7a8190", font: { size: 11 } }, grid: { display: false } }
                }
            }
        });
    }
    initChart();

    function updateAlertBadges(count) {
        var navBadge = document.getElementById("navAlertBadge");
        var bellCount = document.getElementById("bellAlertCount");
        if (navBadge) navBadge.textContent = count;
        if (bellCount) bellCount.textContent = count;
    }

    function renderAlertsList(alerts) {
        var list = document.querySelector(".alerts-panel .alert-list");
        if (!list || !alerts) return;
        if (alerts.length === 0) {
            list.innerHTML = '<p style="padding:12px;color:var(--text-muted);font-size:13px;">No active flood alerts.</p>';
            return;
        }
        list.innerHTML = alerts.map(function (a) {
            var icon = a.status === "normal" ? "fa-circle-check" : "fa-triangle-exclamation";
            return '<div class="alert-item alert-' + a.status + '">' +
                '<i class="fa-solid ' + icon + '"></i>' +
                '<div class="alert-body">' +
                '<span class="alert-loc">' + a.location + '</span>' +
                '<span class="alert-detail">Water level: ' + a.waterLevelCm + ' cm ' +
                '<span class="status-word status-word-' + a.status + '">(' + a.status.toUpperCase() + ')</span></span>' +
                (a.passability ? '<br><small>' + a.passability + '</small>' : '') +
                '</div><span class="alert-time">' + a.raisedAt + '</span></div>';
        }).join("");
    }

    function refreshDashboard() {
        if (!document.querySelector(".stat-grid") && !document.getElementById("floodMap")) return;

        fetch("/Dashboard/Refresh", { credentials: "same-origin" })
            .then(function (res) { return res.json(); })
            .then(function (json) {
                var statCards = document.querySelectorAll(".stat-card .stat-value");
                if (statCards.length >= 5) {
                    statCards[0].textContent = json.totalSensors;
                    statCards[1].textContent = json.normalCount;
                    statCards[2].textContent = json.warningCount;
                    statCards[3].textContent = json.dangerCount;
                    statCards[4].textContent = json.alerts ? json.alerts.length : 0;
                }

                var statSubs = document.querySelectorAll(".stat-card .stat-sub");
                if (statSubs.length >= 4 && json.totalSensors > 0) {
                    var pct = function (n) { return Math.round(n / json.totalSensors * 1000) / 10; };
                    statSubs[0].textContent = "Online: " + json.onlineSensors + " | Offline: " + json.offlineSensors;
                    statSubs[1].textContent = pct(json.normalCount) + "% of Total";
                    statSubs[2].textContent = pct(json.warningCount) + "% of Total";
                    statSubs[3].textContent = pct(json.dangerCount) + "% of Total";
                }

                if (window.updateSensorMarkers && json.sensors) {
                    window.updateSensorMarkers(json.sensors);
                    if (window.checkNavigationFloodReroute && window.__navigation && window.__navigation.isActive()) {
                        window.checkNavigationFloodReroute(json.sensors);
                    } else if (window.checkRouteStaleAfterFloodUpdate) {
                        window.checkRouteStaleAfterFloodUpdate(json.sensors);
                    }
                }
                if (window.updateFloodPolygons && json.floodZones) window.updateFloodPolygons(json.floodZones);

                var tbody = document.querySelector(".sensor-table tbody");
                if (tbody && json.sensors && document.querySelector(".table-panel")) {
                    tbody.innerHTML = json.sensors.slice(0, 5).map(function (s) {
                        return '<tr><td><span class="row-id">' + s.code + '</span></td>' +
                            '<td>' + s.location + '</td><td>' + s.waterLevelCm + ' cm</td>' +
                            '<td><span class="status-pill pill-' + s.status + '">' + s.status.toUpperCase() + '</span>' +
                            (s.passability ? '<br><small class="passability-hint">' + s.passability + '</small>' : '') + '</td>' +
                            '<td>' + s.updatedAt + '</td></tr>';
                    }).join("");
                }

                if (json.alerts) {
                    renderAlertsList(json.alerts);
                    updateAlertBadges(json.alerts.length);
                }

                if (chartInstance && json.waterLevelHistory && json.waterLevelHistory.length) {
                    chartInstance.data.labels = json.waterLevelHistory.map(function (p) { return p.timeLabel; });
                    chartInstance.data.datasets[0].data = json.waterLevelHistory.map(function (p) { return p.levelCm; });
                    var normalT = json.normalThreshold || 30;
                    var warningT = json.warningThreshold || 70;
                    chartInstance.data.datasets[0].pointBackgroundColor = chartInstance.data.datasets[0].data.map(function (v) {
                        if (v < normalT) return "#16a34a";
                        if (v < warningT) return "#d97706";
                        return "#dc2626";
                    });
                    chartInstance.update();
                }
            })
            .catch(function (err) { console.error("Dashboard refresh failed:", err); });
    }

    if (document.querySelector(".stat-grid") || document.getElementById("floodMap")) {
        setInterval(refreshDashboard, 15000);
    }
})();
