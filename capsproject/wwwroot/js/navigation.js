// DriveWise — Grab-style live navigation with flood-aware auto-reroute
(function () {
    "use strict";

    if (!document.getElementById("route-origin")) return;

    var DEVIATION_METERS = 80;
    var MIN_REROUTE_INTERVAL_MS = 12000;
    var ARRIVAL_METERS = 40;

    var state = {
        active: false,
        watchId: null,
        destLat: null,
        destLng: null,
        destLabel: "",
        vehicleType: "sedan",
        routeCoords: [],
        steps: [],
        totalDistanceM: 0,
        totalDurationS: 0,
        distanceTraveledM: 0,
        currentStepIndex: 0,
        lastRerouteAt: 0,
        isSafe: false
    };

    var originInput = document.getElementById("route-origin");
    var destInput = document.getElementById("route-destination");
    var vehicleSelect = document.getElementById("vehicle-type");
    var gpsStatus = document.getElementById("gps-status");
    var findRouteBtn = document.getElementById("btn-find-route");
    var startNavBtn = document.getElementById("btn-start-navigation");
    var endNavBtn = document.getElementById("btn-end-navigation");
    var navOverlay = document.getElementById("nav-overlay");

    function setGpsStatus(text, isError) {
        var statusTarget = gpsStatus || document.getElementById("route-status");
        if (statusTarget) {
            statusTarget.textContent = text;
            statusTarget.style.color = isError ? "var(--red)" : "";
        }
    }

    function haversineM(lat1, lng1, lat2, lng2) {
        var R = 6371000;
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLng = (lng2 - lng1) * Math.PI / 180;
        var a = Math.sin(dLat / 2) * Math.sin(dLat / 2) +
            Math.cos(lat1 * Math.PI / 180) * Math.cos(lat2 * Math.PI / 180) *
            Math.sin(dLng / 2) * Math.sin(dLng / 2);
        return R * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
    }

    function pointToSegmentDistanceM(px, py, ax, ay, bx, by) {
        var dx = bx - ax;
        var dy = by - ay;
        if (dx === 0 && dy === 0) return haversineM(px, py, ax, ay);
        var t = ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy);
        t = Math.max(0, Math.min(1, t));
        var projX = ax + t * dx;
        var projY = ay + t * dy;
        return haversineM(px, py, projX, projY);
    }

    function distanceToRouteM(lat, lng, coords) {
        if (!coords || coords.length < 2) return Infinity;
        var min = Infinity;
        for (var i = 0; i < coords.length - 1; i++) {
            var d = pointToSegmentDistanceM(
                lat, lng, coords[i][0], coords[i][1], coords[i + 1][0], coords[i + 1][1]);
            if (d < min) min = d;
        }
        return min;
    }

    function closestRouteIndex(lat, lng, coords) {
        var bestIdx = 0;
        var bestDist = Infinity;
        for (var i = 0; i < coords.length; i++) {
            var d = haversineM(lat, lng, coords[i][0], coords[i][1]);
            if (d < bestDist) {
                bestDist = d;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    function remainingDistanceM(fromIdx, coords) {
        var dist = 0;
        for (var i = fromIdx; i < coords.length - 1; i++) {
            dist += haversineM(coords[i][0], coords[i][1], coords[i + 1][0], coords[i + 1][1]);
        }
        return dist;
    }

    function parseRouteCoords(geoJson) {
        if (!geoJson || !geoJson.coordinates) return [];
        return geoJson.coordinates.map(function (c) { return [c[1], c[0]]; });
    }

    function updateNavCard(remainingM, remainingMin) {
        var etaEl = document.getElementById("nav-eta");
        var curEl = document.getElementById("nav-current-instruction");
        var nextEl = document.getElementById("nav-next-instruction");
        var distEl = document.getElementById("nav-distance-remaining");

        if (etaEl) {
            etaEl.textContent = remainingMin + " min";
        }
        if (distEl) {
            distEl.textContent = remainingM >= 1000
                ? (remainingM / 1000).toFixed(1) + " km"
                : Math.round(remainingM) + " m";
        }
        if (curEl && state.steps.length) {
            var step = state.steps[state.currentStepIndex] || state.steps[state.steps.length - 1];
            curEl.textContent = step.instruction;
            var next = state.steps[state.currentStepIndex + 1];
            if (nextEl) {
                nextEl.textContent = next ? ("Then " + next.instruction.toLowerCase()) : "Arriving at destination";
            }
        }
    }

    function advanceStepByPosition(lat, lng) {
        if (!state.steps.length || !state.routeCoords.length) return;
        var idx = closestRouteIndex(lat, lng, state.routeCoords);
        var traveled = 0;
        for (var i = 0; i < idx; i++) {
            traveled += haversineM(
                state.routeCoords[i][0], state.routeCoords[i][1],
                state.routeCoords[i + 1][0], state.routeCoords[i + 1][1]);
        }
        state.distanceTraveledM = traveled;

        var stepDist = 0;
        for (var s = 0; s < state.steps.length; s++) {
            stepDist += state.steps[s].distanceMeters;
            if (traveled < stepDist) {
                state.currentStepIndex = s;
                return;
            }
        }
        state.currentStepIndex = Math.max(0, state.steps.length - 1);
    }

    function showRerouteToast(message) {
        var toast = document.getElementById("nav-reroute-toast");
        if (!toast) {
            toast = document.createElement("div");
            toast.id = "nav-reroute-toast";
            toast.className = "nav-reroute-toast";
            document.querySelector(".route-map-panel").appendChild(toast);
        }
        toast.innerHTML = '<i class="fa-solid fa-route"></i> ' + message;
        toast.classList.add("visible");
        setTimeout(function () { toast.classList.remove("visible"); }, 4000);
    }

    function requestReroute(reason, lat, lng) {
        var now = Date.now();
        if (now - state.lastRerouteAt < MIN_REROUTE_INTERVAL_MS) return;
        state.lastRerouteAt = now;

        if (originInput) {
            originInput.dataset.lat = lat;
            originInput.dataset.lng = lng;
        }
        setGpsStatus(reason);
        showRerouteToast(reason);

        var evtDetail = {
            origin: { lat: lat, lng: lng },
            destination: { lat: state.destLat, lng: state.destLng },
            vehicleType: state.vehicleType,
            isReroute: true,
            silent: false
        };

        // dispatch the global event and also call the direct handler if available
        try {
            console.debug('requestReroute dispatching findSafeRoute', evtDetail);
            document.dispatchEvent(new CustomEvent('findSafeRoute', { detail: evtDetail }));
        } catch (e) {
            console.warn('requestReroute: dispatchEvent failed', e);
        }

        // If the map handler wasn't registered yet or the event didn't reach it, call the direct stub.
        if (window.forceFindSafeRoute && typeof window.forceFindSafeRoute === 'function') {
            try {
                console.debug('requestReroute calling forceFindSafeRoute fallback');
                window.forceFindSafeRoute(evtDetail);
            } catch (err) {
                console.warn('forceFindSafeRoute failed', err);
            }
        }
    }

    function onPositionUpdate(pos) {
        var lat = pos.coords.latitude;
        var lng = pos.coords.longitude;
        var heading = pos.coords.heading;

        if (originInput) {
            originInput.dataset.lat = lat;
            originInput.dataset.lng = lng;
        }

        if (window.updateNavigationDriver) {
            window.updateNavigationDriver(lat, lng, heading);
        } else if (window.setDriverLocation) {
            window.setDriverLocation(lat, lng);
        }

        if (!state.active || !state.routeCoords.length) return;

        var distToDest = haversineM(lat, lng, state.destLat, state.destLng);
        if (distToDest < ARRIVAL_METERS) {
            setGpsStatus("You have arrived at your destination.");
            stopNavigation();
            return;
        }

        var routeIdx = closestRouteIndex(lat, lng, state.routeCoords);
        var remainingM = remainingDistanceM(routeIdx, state.routeCoords);
        var remainingMin = Math.max(1, Math.round((remainingM / Math.max(state.totalDistanceM, 1)) * (state.totalDurationS / 60)));

        advanceStepByPosition(lat, lng);
        updateNavCard(remainingM, remainingMin);

        if (window.trimRouteToPosition) {
            window.trimRouteToPosition(lat, lng, state.routeCoords);
        }

        var offRoute = distanceToRouteM(lat, lng, state.routeCoords);
        if (offRoute > DEVIATION_METERS) {
            requestReroute("Off route — finding a new flood-safe path...", lat, lng);
        }
    }

    function startWatch() {
        if (!navigator.geolocation) return;
        state.watchId = navigator.geolocation.watchPosition(
            onPositionUpdate,
            function () { setGpsStatus("GPS signal lost. Trying to reconnect...", true); },
            { enableHighAccuracy: true, maximumAge: 3000, timeout: 20000 }
        );
    }

    function stopWatch() {
        if (state.watchId != null) {
            navigator.geolocation.clearWatch(state.watchId);
            state.watchId = null;
        }
    }

    function startNavigation(routeData) {
        if (!routeData || !routeData.isSafe) {
            setGpsStatus("Only fully safe routes can be used for navigation.", true);
            return;
        }

        state.active = true;
        state.destLat = parseFloat(destInput.dataset.lat);
        state.destLng = parseFloat(destInput.dataset.lng);
        state.destLabel = destInput.value || "Destination";
        state.vehicleType = vehicleSelect ? vehicleSelect.value : "sedan";
        state.routeCoords = parseRouteCoords(routeData.routeGeoJson);
        state.steps = routeData.steps || [];
        state.totalDistanceM = routeData.distanceMeters || 0;
        state.totalDurationS = routeData.durationSeconds || 0;
        state.currentStepIndex = 0;
        state.distanceTraveledM = 0;
        state.isSafe = true;
        state.lastRerouteAt = Date.now();

        if (navOverlay) navOverlay.hidden = false;
        if (startNavBtn) startNavBtn.hidden = true;
        if (endNavBtn) endNavBtn.hidden = false;
        if (findRouteBtn) findRouteBtn.disabled = true;

        var mapPanel = document.querySelector(".route-map-panel");
        if (mapPanel) mapPanel.classList.add("nav-active");

        updateNavCard(state.totalDistanceM, Math.round(state.totalDurationS / 60));
        startWatch();
        setGpsStatus("Navigation active — auto-rerouting around flooded areas.");
    }

    function stopNavigation() {
        state.active = false;
        stopWatch();

        if (navOverlay) navOverlay.hidden = true;
        if (startNavBtn) startNavBtn.hidden = true;
        if (endNavBtn) endNavBtn.hidden = true;
        if (findRouteBtn) findRouteBtn.disabled = !(originInput.dataset.lat && destInput.dataset.lat);

        var mapPanel = document.querySelector(".route-map-panel");
        if (mapPanel) mapPanel.classList.remove("nav-active");

        if (window.clearNavigationRoute) window.clearNavigationRoute();
    }

    window.showNavRerouteToast = showRerouteToast;

    window.onRouteCalculated = function (data) {
        if (!data || !data.routeGeoJson) {
            if (startNavBtn) startNavBtn.hidden = true;
            return;
        }

        state.routeCoords = parseRouteCoords(data.routeGeoJson);
        state.steps = data.steps || [];
        state.totalDistanceM = data.distanceMeters || 0;
        state.totalDurationS = data.durationSeconds || 0;
        state.isSafe = data.isSafe;

        if (state.active) {
            state.currentStepIndex = 0;
            updateNavCard(state.totalDistanceM, Math.round(state.totalDurationS / 60));
            if (data.isSafe) {
                showRerouteToast("Route updated — avoiding flooded areas");
            } else {
                showRerouteToast("Warning: no fully safe route found");
            }
            return;
        }

        if (startNavBtn) {
            startNavBtn.hidden = !data.isSafe;
            startNavBtn.disabled = !data.isSafe;
        }
    };

    window.checkNavigationFloodReroute = function (sensors) {
        if (!state.active || !sensors || !originInput.dataset.lat) return;

        var maxDepth = window.__activeRoute ? window.__activeRoute.maxWadingDepthCm : 25;
        var lat = parseFloat(originInput.dataset.lat);
        var lng = parseFloat(originInput.dataset.lng);

        var needsReroute = sensors.some(function (s) {
            if (s.waterLevelCm < maxDepth) return false;
            var nearSensor = haversineM(lat, lng, s.lat, s.lng) < 1500;
            var onRoute = state.routeCoords.some(function (c) {
                return haversineM(c[0], c[1], s.lat, s.lng) < 600;
            });
            return nearSensor || onRoute;
        });

        if (window.__activeRoute && !window.__activeRoute.isSafe) {
            needsReroute = true;
        }

        if (needsReroute) {
            requestReroute("Flood ahead — rerouting to a safer street...", lat, lng);
        }
    };

    document.addEventListener("routeCalculated", function (e) {
        window.onRouteCalculated(e.detail);
    });

    if (startNavBtn) {
        startNavBtn.addEventListener("click", function () {
            if (window.__lastRouteData) {
                startNavigation(window.__lastRouteData);
            }
        });
    }

    if (endNavBtn) {
        endNavBtn.addEventListener("click", stopNavigation);
    }

    window.__driveWiseStartNavigation = startNavigation;

    window.__navigation = {
        isActive: function () { return state.active; },
        stop: stopNavigation
    };
})();
