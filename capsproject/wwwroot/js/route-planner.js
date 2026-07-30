// DriveWise — route planner with destination search and vehicle-based passability
(function () {
    "use strict";

    if (!document.getElementById("route-origin")) return;

    var originInput = document.getElementById("route-origin");
    var originSelect = document.getElementById("route-origin-select");
    var destInput = document.getElementById("route-destination");
    var destSelect = document.getElementById("route-destination-select");
    var vehicleSelect = document.getElementById("vehicle-type");
    var findRouteBtn = document.getElementById("btn-find-route");
    var gpsStatus = document.getElementById("gps-status");
    var vehicleHint = document.getElementById("vehicle-hint");
    var pickMapBtn = document.getElementById("btn-pick-map");
    var searchDestBtn = document.getElementById("btn-search-dest");
    var geocodeResults = document.getElementById("geocode-results");

    var DAVAO_MIN_LAT = 6.95;
    var DAVAO_MAX_LAT = 7.15;
    var DAVAO_MIN_LNG = 125.45;
    var DAVAO_MAX_LNG = 125.70;

    var DAVAO_CENTER_LAT = 7.0731;
    var DAVAO_CENTER_LNG = 125.6121;

    function isWithinDavao(lat, lng) {
        return lat >= DAVAO_MIN_LAT && lat <= DAVAO_MAX_LAT &&
            lng >= DAVAO_MIN_LNG && lng <= DAVAO_MAX_LNG;
    }

    function setOrigin(lat, lng, label, fromGps) {
        originInput.value = label;
        originInput.dataset.lat = lat;
        originInput.dataset.lng = lng;
        originInput.dataset.source = fromGps ? "gps" : "manual";
        if (window.setDriverLocation) {
            window.setDriverLocation(parseFloat(lat), parseFloat(lng));
        }
        updateFindButton();
    }

    function useManualOrigin() {
        return originSelect && originSelect.value;
    }

    function applyOriginFromSelect() {
        if (!originSelect) return false;
        var opt = originSelect.options[originSelect.selectedIndex];
        if (!opt || !opt.value) return false;
        setOrigin(opt.dataset.lat, opt.dataset.lng, opt.value, false);
        setGpsStatus("Starting point set: " + opt.value);
        return true;
    }

    function applyDefaultDavaoOrigin() {
        if (useManualOrigin()) return;
        if (originSelect && originSelect.options.length > 1) {
            originSelect.selectedIndex = 1;
            if (applyOriginFromSelect()) {
                setGpsStatus("GPS unavailable or outside Davao — using " + originSelect.value + " as starting point.", true);
                return;
            }
        }
        setOrigin(DAVAO_CENTER_LAT, DAVAO_CENTER_LNG, "Davao City center", false);
        setGpsStatus("GPS unavailable — using Davao City center as starting point. Pick a monitored area for better results.", true);
    }

    function updateFindButton() {
        var ready = originInput.dataset.lat && destInput.dataset.lat;
        findRouteBtn.disabled = !ready;
    }

    function setGpsStatus(text, isError) {
        var statusTarget = gpsStatus || document.getElementById("route-status");
        if (statusTarget) {
            statusTarget.textContent = text;
            statusTarget.style.color = isError ? "var(--red)" : "";
        }
    }

    function updateVehicleHint() {
        if (!vehicleSelect || !vehicleHint) return;
        var opt = vehicleSelect.options[vehicleSelect.selectedIndex];
        var maxDepth = opt.dataset.maxDepth || opt.getAttribute("data-max-depth");
        vehicleHint.textContent = "Your " + opt.textContent.split("(")[0].trim() +
            " can pass floods under " + maxDepth + " cm. Deeper water = not passable.";
        highlightSensorsForVehicle(parseInt(maxDepth, 10));
    }

    function highlightSensorsForVehicle(maxDepthCm) {
        if (!window.__sensorData) return;
        window.__sensorData.forEach(function (s) {
            s.passableForVehicle = s.waterLevelCm < maxDepthCm;
        });
        if (window.updateSensorMarkers) window.updateSensorMarkers(window.__sensorData);
    }

    function setDestination(lat, lng, label) {
        destInput.value = label;
        destInput.dataset.lat = lat;
        destInput.dataset.lng = lng;
        if (geocodeResults) geocodeResults.hidden = true;
        if (window.setDestinationMarker) {
            window.setDestinationMarker(parseFloat(lat), parseFloat(lng), label);
        }
        updateFindButton();
    }

    function acquireGps() {
        if (useManualOrigin()) {
            applyOriginFromSelect();
            return;
        }

        if (!navigator.geolocation) {
            applyDefaultDavaoOrigin();
            return;
        }

        originInput.value = "Locating...";
        setGpsStatus("Getting your current position...");

        navigator.geolocation.getCurrentPosition(
            function (pos) {
                var lat = pos.coords.latitude;
                var lng = pos.coords.longitude;
                var demoLabel = window.__driveWiseDemo && window.__driveWiseDemo.enabled
                    ? (window.__driveWiseDemo.originLabel || "Your current location")
                    : "Your current location";
                if (isWithinDavao(lat, lng)) {
                    setOrigin(lat, lng, demoLabel, true);
                    setGpsStatus("Location updated (" + lat.toFixed(4) + ", " + lng.toFixed(4) + ")");
                } else {
                    applyDefaultDavaoOrigin();
                }
            },
            function (err) {
                var msg = "Could not get your location.";
                if (err.code === 1) msg = "Location permission denied.";
                setGpsStatus(msg, true);
                applyDefaultDavaoOrigin();
            },
            { enableHighAccuracy: true, timeout: 15000, maximumAge: 0 }
        );
    }

    window.__driveWiseAcquireGps = acquireGps;

    function searchDestination() {
        var q = destInput.value.trim();
        if (q.length < 2) {
            setGpsStatus("Type at least 2 characters to search.", true);
            return;
        }

        setGpsStatus("Searching for \"" + q + "\"...");
        fetch("/api/geocode/search?q=" + encodeURIComponent(q), { credentials: "same-origin" })
            .then(function (res) { return res.json(); })
            .then(function (results) {
                if (!results.length) {
                    setGpsStatus("No places found. Try a different name or pick on the map.", true);
                    if (geocodeResults) geocodeResults.hidden = true;
                    return;
                }

                geocodeResults.innerHTML = results.map(function (r, i) {
                    return '<div class="geocode-item" data-idx="' + i + '">' + r.displayName + '</div>';
                }).join("");
                geocodeResults.hidden = false;
                geocodeResults._results = results;

                geocodeResults.querySelectorAll(".geocode-item").forEach(function (el) {
                    el.addEventListener("click", function () {
                        var r = geocodeResults._results[parseInt(el.dataset.idx, 10)];
                        destSelect.value = "";
                        setDestination(r.lat, r.lng, r.displayName.split(",")[0]);
                        setGpsStatus("Destination set: " + r.displayName);
                    });
                });

                if (results.length === 1) {
                    var r = results[0];
                    destSelect.value = "";
                    setDestination(r.lat, r.lng, r.displayName.split(",")[0]);
                    setGpsStatus("Destination set: " + r.displayName);
                } else {
                    setGpsStatus("Select a destination from the list.");
                }
            })
            .catch(function () {
                setGpsStatus("Search failed. Check your connection or pick on the map.", true);
            });
    }

    if (originSelect) {
        originSelect.addEventListener("change", function () {
            if (this.value) {
                applyOriginFromSelect();
            } else {
                delete originInput.dataset.lat;
                delete originInput.dataset.lng;
                originInput.value = "Detecting GPS...";
                acquireGps();
            }
        });
    }

    destSelect.addEventListener("change", function () {
        var opt = this.options[this.selectedIndex];
        if (opt.value) {
            setDestination(opt.dataset.lat, opt.dataset.lng, opt.value);
            var depth = parseFloat(opt.dataset.depth || "0");
            var maxDepth = parseInt(vehicleSelect.options[vehicleSelect.selectedIndex].dataset.maxDepth, 10);
            if (depth >= maxDepth) {
                setGpsStatus("Warning: " + opt.value + " has " + depth + " cm flood — not passable for your vehicle. Route will attempt to avoid this area.");
            } else if (depth >= maxDepth * 0.8) {
                setGpsStatus("Caution: " + opt.value + " has " + depth + " cm flood — close to your vehicle's " + maxDepth + " cm limit.");
            }
        } else {
            destInput.value = "";
            delete destInput.dataset.lat;
            delete destInput.dataset.lng;
            if (window.clearDestinationMarker) window.clearDestinationMarker();
        }
        updateFindButton();
    });

    vehicleSelect.addEventListener("change", function () {
        updateVehicleHint();
        if (originInput.dataset.lat && destInput.dataset.lat && window.__activeRoute) {
            setGpsStatus("Vehicle changed — recalculating route...");
            document.dispatchEvent(new CustomEvent("findSafeRoute", {
                detail: {
                    origin: { lat: originInput.dataset.lat, lng: originInput.dataset.lng },
                    destination: { lat: destInput.dataset.lat, lng: destInput.dataset.lng },
                    vehicleType: vehicleSelect.value
                }
            }));
        }
    });

    if (pickMapBtn) {
        pickMapBtn.addEventListener("click", function () {
            window.__isPickingDestination = !window.__isPickingDestination;
            var mapEl = document.getElementById("floodMap");
            if (mapEl) mapEl.style.cursor = window.__isPickingDestination ? "crosshair" : "";
            pickMapBtn.style.color = window.__isPickingDestination ? "#dc2626" : "#666";
            if (window.__isPickingDestination) {
                setGpsStatus("Tap anywhere on the map to set your destination.");
            }
        });
    }

    // Demo route button: populate origin/destination from sensors or fallback coordinates
    var demoBtn = document.getElementById('btn-demo-route');
    if (demoBtn) {
        demoBtn.addEventListener('click', function () {
            setGpsStatus('Demo loaded: attempting demo route...');
            var originSet = false, destSet = false;
            if (window.__sensorData && window.__sensorData.length >= 2) {
                var o = window.__sensorData[0];
                var d = window.__sensorData[1];
                setOrigin(o.lat, o.lng, o.location || 'Demo origin', false);
                setDestination(d.lat, d.lng, d.location || 'Demo destination');
                originSet = destSet = true;
            } else {
                // fallback coordinates in Davao
                setOrigin(7.0731, 125.6121, 'Davao center (demo)', false);
                setDestination(7.0850, 125.6400, 'Demo destination',);
                originSet = destSet = true;
            }

            if (originSet && destSet) {
                // trigger find route
                document.dispatchEvent(new CustomEvent('findSafeRoute', {
                    detail: {
                        origin: { lat: originInput.dataset.lat, lng: originInput.dataset.lng },
                        destination: { lat: destInput.dataset.lat, lng: destInput.dataset.lng },
                        vehicleType: vehicleSelect ? vehicleSelect.value : 'sedan'
                    }
                }));
            }
        });
    }

    if (searchDestBtn) {
        searchDestBtn.addEventListener("click", searchDestination);
    }

    destInput.addEventListener("keydown", function (e) {
        if (e.key === "Enter" && searchDestBtn) {
            e.preventDefault();
            searchDestination();
        }
    });

    destInput.addEventListener("input", function () {
        delete destInput.dataset.lat;
        delete destInput.dataset.lng;
        updateFindButton();
    });

    document.addEventListener("mapPointSelected", function (e) {
        destSelect.value = "";
        setDestination(e.detail.lat, e.detail.lng, "Selected on map");
        window.__isPickingDestination = false;
        if (pickMapBtn) pickMapBtn.style.color = "#666";
        var mapEl = document.getElementById("floodMap");
        if (mapEl) mapEl.style.cursor = "";
        setGpsStatus("Destination set on map. Press Find Safe Route.");
        // Also ensure route calculation is triggered if user is in navigation mode
        if (window.__navigation && window.__navigation.isActive && window.__navigation.isActive()) {
            document.dispatchEvent(new CustomEvent('findSafeRoute', {
                detail: {
                    origin: { lat: originInput.dataset.lat, lng: originInput.dataset.lng },
                    destination: { lat: e.detail.lat, lng: e.detail.lng },
                    vehicleType: vehicleSelect ? vehicleSelect.value : 'sedan'
                }
            }));
        }
    });

    var refreshGpsBtn = document.getElementById("btn-refresh-gps");
    if (refreshGpsBtn) {
        refreshGpsBtn.addEventListener("click", acquireGps);
    }

    findRouteBtn.addEventListener("click", function () {
        if (!originInput.dataset.lat || !destInput.dataset.lat) return;

        var oLat = parseFloat(originInput.dataset.lat);
        var oLng = parseFloat(originInput.dataset.lng);
        var dLat = parseFloat(destInput.dataset.lat);
        var dLng = parseFloat(destInput.dataset.lng);

        if (Math.abs(oLat - dLat) < 0.0001 && Math.abs(oLng - dLng) < 0.0001) {
            setGpsStatus("Starting point and destination are the same. Pick two different Davao locations.", true);
            return;
        }

        document.dispatchEvent(new CustomEvent("findSafeRoute", {
            detail: {
                origin: { lat: originInput.dataset.lat, lng: originInput.dataset.lng },
                destination: { lat: destInput.dataset.lat, lng: destInput.dataset.lng },
                vehicleType: vehicleSelect.value
            }
        }));
    });

    updateVehicleHint();
    if (window.__driveWiseDemo && window.__driveWiseDemo.enabled &&
        typeof window.__runDriveWiseDemo === "function") {
        window.__runDriveWiseDemo();
    } else {
        acquireGps();
    }
})();
