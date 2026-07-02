// DriveWise — seamless presentation demo (no visible demo UI)
(function () {
    "use strict";

    var cfg = window.__driveWiseDemo;
    if (!cfg || !cfg.enabled) return;

    var realGeo = navigator.geolocation;
    var demoWatchId = 1;
    var demoWatchTimer = null;
    var demoRouteIdx = 0;

    function delay(ms) {
        return new Promise(function (resolve) { setTimeout(resolve, ms); });
    }

    function bearingDeg(fromLat, fromLng, toLat, toLng) {
        var dLng = (toLng - fromLng) * Math.PI / 180;
        var lat1 = fromLat * Math.PI / 180;
        var lat2 = toLat * Math.PI / 180;
        var y = Math.sin(dLng) * Math.cos(lat2);
        var x = Math.cos(lat1) * Math.sin(lat2) -
            Math.sin(lat1) * Math.cos(lat2) * Math.cos(dLng);
        return (Math.atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    function fakePosition(lat, lng, heading) {
        return {
            coords: {
                latitude: lat,
                longitude: lng,
                accuracy: 8,
                altitude: null,
                altitudeAccuracy: null,
                heading: heading != null ? heading : null,
                speed: 11
            },
            timestamp: Date.now()
        };
    }

    function resolveOriginPosition() {
        return fakePosition(cfg.originLat, cfg.originLng, null);
    }

    function installGeoShim() {
        navigator.geolocation.getCurrentPosition = function (success, error, options) {
            if (!cfg.enabled) {
                return realGeo.getCurrentPosition(success, error, options);
            }

            var wait = cfg.gpsAcquireMs || 1400;
            setTimeout(function () {
                if (typeof success === "function") {
                    success(resolveOriginPosition());
                }
            }, wait);
        };

        navigator.geolocation.watchPosition = function (success, error, options) {
            if (!cfg.enabled) {
                return realGeo.watchPosition(success, error, options);
            }

            if (demoWatchTimer) clearInterval(demoWatchTimer);
            demoRouteIdx = 0;

            var tickMs = cfg.navigationTickMs || 900;
            demoWatchTimer = setInterval(function () {
                var route = window.__routeCoordsLatLng;
                if (!route || route.length < 2) {
                    if (typeof success === "function") {
                        success(resolveOriginPosition());
                    }
                    return;
                }

                var step = Math.max(1, Math.floor(route.length / (cfg.navigationDurationSec || 90)));
                demoRouteIdx = Math.min(demoRouteIdx + step, route.length - 1);
                var current = route[demoRouteIdx];
                var next = route[Math.min(demoRouteIdx + 1, route.length - 1)];
                var heading = bearingDeg(current[0], current[1], next[0], next[1]);

                if (typeof success === "function") {
                    success(fakePosition(current[0], current[1], heading));
                }
            }, tickMs);

            return demoWatchId++;
        };

        navigator.geolocation.clearWatch = function (id) {
            if (!cfg.enabled) {
                return realGeo.clearWatch(id);
            }
            if (demoWatchTimer) {
                clearInterval(demoWatchTimer);
                demoWatchTimer = null;
            }
        };
    }

    function selectOptionByValue(selectEl, value) {
        if (!selectEl || !value) return false;
        for (var i = 0; i < selectEl.options.length; i++) {
            if (selectEl.options[i].value === value) {
                selectEl.selectedIndex = i;
                return true;
            }
        }
        return false;
    }

    function waitForRoutePlanner() {
        return new Promise(function (resolve) {
            var tries = 0;
            var timer = setInterval(function () {
                tries++;
                if (document.getElementById("route-origin") &&
                    document.getElementById("route-destination") &&
                    document.getElementById("btn-find-route")) {
                    clearInterval(timer);
                    resolve();
                } else if (tries > 50) {
                    clearInterval(timer);
                    resolve();
                }
            }, 100);
        });
    }

    window.__runDriveWiseDemo = async function () {
        await waitForRoutePlanner();

        var originSelect = document.getElementById("route-origin-select");
        var destSelect = document.getElementById("route-destination-select");
        var vehicleSelect = document.getElementById("vehicle-type");
        var findRouteBtn = document.getElementById("btn-find-route");

        if (originSelect) originSelect.value = "";
        if (vehicleSelect && cfg.vehicleType) {
            selectOptionByValue(vehicleSelect, cfg.vehicleType);
            vehicleSelect.dispatchEvent(new Event("change"));
        }

        if (typeof window.__driveWiseAcquireGps === "function") {
            window.__driveWiseAcquireGps();
        }

        await delay((cfg.gpsAcquireMs || 1400) + (cfg.afterOriginMs || 700));

        if (destSelect && cfg.destinationLocation) {
            selectOptionByValue(destSelect, cfg.destinationLocation);
            destSelect.dispatchEvent(new Event("change"));
        }

        await delay(cfg.beforeRouteMs || 900);

        if (findRouteBtn && !findRouteBtn.disabled) {
            findRouteBtn.click();
        }
    };

    document.addEventListener("routeCalculated", function (e) {
        var data = e.detail;
        if (!cfg.autoNavigate || !data || !data.isSafe || !data.routeGeoJson) return;

        setTimeout(function () {
            if (window.__navigation && window.__navigation.isActive && window.__navigation.isActive()) {
                return;
            }
            if (typeof window.__driveWiseStartNavigation === "function") {
                window.__driveWiseStartNavigation(data);
            } else {
                var startBtn = document.getElementById("btn-start-navigation");
                if (startBtn && !startBtn.hidden) startBtn.click();
            }
        }, cfg.beforeNavigationMs || 2200);
    });

    installGeoShim();
})();
