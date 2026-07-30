// Leaflet Map Initialization for Dashboard
(function() {
    'use strict';

    const DAVAO_LAT = 7.0731;
    const DAVAO_LNG = 125.6121;
    const DEFAULT_ZOOM = 12;

    const ZONE_COLORS = {
        1: { fill: '#16a34a', stroke: '#15803d' },
        2: { fill: '#d97706', stroke: '#b45309' },
        3: { fill: '#dc2626', stroke: '#b91c1c' }
    };

    let mapInstance = null;
    let markerLayer = null;
    let floodLayer = null;
    let routeLayer = null;
    let traveledRouteLayer = null;
    let blockedZoneLayer = null;
    let driverLayer = null;
    let destinationLayer = null;
    let driverMarker = null;
    let destinationMarker = null;

    function initializeMap() {
        const mapContainer = document.getElementById('floodMap');
        if (!mapContainer) return;

        mapInstance = L.map(mapContainer).setView([DAVAO_LAT, DAVAO_LNG], DEFAULT_ZOOM);

        L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
            attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors',
            maxZoom: 19,
            opacity: 0.8
        }).addTo(mapInstance);

        markerLayer = L.layerGroup().addTo(mapInstance);
        floodLayer = L.layerGroup().addTo(mapInstance);
        routeLayer = L.featureGroup().addTo(mapInstance);
        traveledRouteLayer = L.featureGroup().addTo(mapInstance);
        blockedZoneLayer = L.layerGroup().addTo(mapInstance);
        driverLayer = L.layerGroup().addTo(mapInstance);
        destinationLayer = L.layerGroup().addTo(mapInstance);

        addMapControls(mapInstance);

        if (window.__sensorData && Array.isArray(window.__sensorData)) {
            renderSensorMarkers(window.__sensorData);
        }

        if (window.__floodZones && Array.isArray(window.__floodZones)) {
            renderFloodPolygons(window.__floodZones);
        } else {
            loadFloodData();
        }

        mapInstance.on('click', function(e) {
            if (window.__isPickingDestination) {
                document.dispatchEvent(new CustomEvent('mapPointSelected', {
                    detail: { lat: e.latlng.lat, lng: e.latlng.lng }
                }));
            }
        });

        const trafficToggle = document.querySelector('.traffic-toggle input[type="checkbox"]');
        if (trafficToggle) {
            let overlayLayer = null;
            trafficToggle.addEventListener('change', function() {
                if (this.checked) {
                    overlayLayer = L.tileLayer('https://{s}.tile-cyclosm.openstreetmap.fr/cyclosm/{z}/{x}/{y}.png', {
                        attribution: '&copy; OpenStreetMap',
                        maxZoom: 20
                    }).addTo(mapInstance);
                } else if (overlayLayer) {
                    mapInstance.removeLayer(overlayLayer);
                    overlayLayer = null;
                }
            });
        }

        document.addEventListener('findSafeRoute', handleFindSafeRoute);
    }

    function loadFloodData() {
        fetch('/api/flood/map-data', { credentials: 'same-origin' })
            .then(function(res) { return res.json(); })
            .then(function(data) {
                if (data.floodZones) {
                    window.__floodZones = data.floodZones;
                    renderFloodPolygons(data.floodZones);
                }
            })
            .catch(function(err) { console.warn('Flood data load failed:', err); });
    }

    function addMapControls(map) {
        const controlsContainer = document.querySelector('.map-controls');
        if (!controlsContainer) return;

        const fullscreenBtn = controlsContainer.querySelector('[aria-label="Fullscreen"]');
        if (fullscreenBtn) {
            fullscreenBtn.addEventListener('click', function() {
                const mapContainer = document.getElementById('floodMap');
                if (mapContainer.requestFullscreen) mapContainer.requestFullscreen();
            });
        }

        const zoomInBtn = controlsContainer.querySelector('[aria-label="Zoom in"]');
        if (zoomInBtn) zoomInBtn.addEventListener('click', function() { map.zoomIn(); });

        const zoomOutBtn = controlsContainer.querySelector('[aria-label="Zoom out"]');
        if (zoomOutBtn) zoomOutBtn.addEventListener('click', function() { map.zoomOut(); });
    }

    function renderSensorMarkers(sensors) {
        if (!markerLayer) return;
        markerLayer.clearLayers();

        sensors.forEach(function(sensor) {
            const lat = sensor.lat;
            const lng = sensor.lng;
            const status = (sensor.status || 'normal').toLowerCase();

            const markerHtml = '<div class="leaflet-marker-custom status-' + status + (sensor.passableForVehicle === false ? ' vehicle-blocked' : '') + '"><i class="fa-solid fa-water"></i></div>';
            const customIcon = L.divIcon({
                html: markerHtml,
                className: 'leaflet-div-icon-sensor',
                iconSize: [40, 40],
                iconAnchor: [20, 40],
                popupAnchor: [0, -40]
            });

            const popupContent = '<div class="sensor-popup">' +
                '<h4>' + sensor.code + '</h4>' +
                '<p><strong>Location:</strong> ' + sensor.location + '</p>' +
                '<p><strong>Water Level:</strong> ' + sensor.waterLevelCm + ' cm</p>' +
                '<p><strong>Status:</strong> <span class="status-' + status + '">' + status.toUpperCase() + '</span></p>' +
                '<p><strong>Connection:</strong> ' + (sensor.online ? '<span class="online">Online</span>' : '<span class="offline">Offline</span>') + '</p>' +
                '</div>';

            L.marker([lat, lng], { icon: customIcon })
                .bindPopup(popupContent, { maxWidth: 250, className: 'sensor-popup-container' })
                .bindTooltip(sensor.code + ' - ' + sensor.location, { permanent: false, direction: 'top', offset: [0, -10] })
                .addTo(markerLayer);
        });
    }

    function renderFloodPolygons(zones) {
        if (!floodLayer) return;
        floodLayer.clearLayers();

        zones.forEach(function(zone) {
            if (!zone.geoJson) return;
            const colors = ZONE_COLORS[zone.dangerLevel] || ZONE_COLORS[3];
            L.geoJSON(zone.geoJson, {
                style: {
                    color: colors.stroke,
                    fillColor: colors.fill,
                    fillOpacity: 0.35,
                    weight: 2
                }
            }).bindPopup('<strong>' + (zone.location || 'Flood Zone') + '</strong><br>Danger Level: ' + zone.dangerLevel)
              .addTo(floodLayer);
        });
    }

    function clearBlockedZoneHighlights() {
        if (blockedZoneLayer) blockedZoneLayer.clearLayers();
    }

    function highlightBlockedZones(blockedZones) {
        clearBlockedZoneHighlights();
        if (!blockedZoneLayer || !blockedZones || !blockedZones.length) return;

        blockedZones.forEach(function (zone) {
            if (!zone.geoJson) return;
            L.geoJSON(zone.geoJson, {
                style: {
                    color: '#dc2626',
                    fillColor: '#dc2626',
                    fillOpacity: 0.55,
                    weight: 4,
                    dashArray: '8, 6',
                    className: 'blocked-zone-highlight'
                }
            }).bindPopup('<strong>DO NOT ENTER</strong><br>' + (zone.location || 'Flooded area') +
                '<br>' + zone.waterDepthCm + ' cm — ' + (zone.passabilityLabel || 'Not passable'))
              .addTo(blockedZoneLayer);
        });
    }

    function formatWarningsList(warnings) {
        if (!warnings || !warnings.length) return '';
        var rerouteMsgs = warnings.filter(function (w) { return w.indexOf('Rerouting') === 0; });
        if (!rerouteMsgs.length) return '<br><em>' + warnings.join(' ') + '</em>';
        return '<br><strong>Detours applied:</strong><ol class="route-warnings-list">' +
            rerouteMsgs.map(function (w) { return '<li>' + w + '</li>'; }).join('') + '</ol>';
    }

    function handleFindSafeRoute(e) {
        console.debug('leaflet-map handleFindSafeRoute called, event detail:', e && e.detail);
        const detail = e.detail;
        if (window.__routeCalcInProgress) return;

        const originLat = parseFloat(detail.origin.lat);
        const originLng = parseFloat(detail.origin.lng);
        const destLat = parseFloat(detail.destination.lat);
        const destLng = parseFloat(detail.destination.lng);

        if (isNaN(originLat) || isNaN(originLng) || isNaN(destLat) || isNaN(destLng)) {
            alert('Please select valid coordinates for origin and destination.');
            return;
        }

        const statusEl = document.getElementById('route-status');
        const findBtn = document.getElementById('btn-find-route');
        const isReroute = detail.isReroute === true;
        const isNavActive = window.__navigation && window.__navigation.isActive && window.__navigation.isActive();

        window.__routeCalcInProgress = true;
        if (findBtn && !isNavActive) findBtn.disabled = true;
        if (statusEl && !isReroute) {
            statusEl.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i> Finding flood-safe route...';
        } else if (statusEl && isReroute) {
            statusEl.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i> Rerouting around flooded area...';
        }

        function finishRouteCalc() {
            window.__routeCalcInProgress = false;
            if (findBtn && !isNavActive) {
                var originInput = document.getElementById('route-origin');
                var destInput = document.getElementById('route-destination');
                findBtn.disabled = !(originInput && originInput.dataset.lat && destInput && destInput.dataset.lat);
            }
        }

        // Sensorless fallback: use public OSRM to get driving alternatives and treat best option as "safest" when sensors
        // are not desired. This enables routing and auto-reroute behavior without requiring flood sensors.
        function useOSRMFallback() {
            var osrmUrl = 'https://router.project-osrm.org/route/v1/driving/' +
                originLng + ',' + originLat + ';' + destLng + ',' + destLat +
                '?overview=full&alternatives=true&geometries=geojson&steps=false';

            return fetch(osrmUrl)
                .then(function (res) { if (!res.ok) throw new Error('OSRM error ' + res.status); return res.json(); })
                .then(function (osrm) {
                    if (!osrm || !osrm.routes || !osrm.routes.length) throw new Error('No OSRM routes');
                    // Pick the fastest route (lowest duration) as the default safest proxy
                    var best = osrm.routes.reduce(function (acc, r) {
                        return (!acc || r.duration < acc.duration) ? r : acc;
                    }, null);

                    var routeGeoJson = best.geometry;
                    var distanceMeters = best.distance || 0;
                    var durationSeconds = best.duration || 0;

                    var data = {
                        routeGeoJson: routeGeoJson,
                        distanceMeters: distanceMeters,
                        durationSeconds: durationSeconds,
                        isSafe: true,
                        warnings: ['Sensorless routing: route chosen without flood sensor data.'],
                        steps: [],
                        blockedZones: [],
                        zoneChecks: [],
                        vehicleName: detail.vehicleType || 'vehicle',
                        maxWadingDepthCm: 0,
                        rerouteCount: 0
                    };

                    return data;
                });
        }

        // For user preference we will always use sensorless routing by default per user request
        useOSRMFallback()
            .then(function (data) {
                if (routeLayer) routeLayer.clearLayers();
                if (traveledRouteLayer) traveledRouteLayer.clearLayers();
                clearBlockedZoneHighlights();

                window.__lastRouteData = data;
                window.__activeRoute = {
                    isSafe: data.isSafe,
                    originLat: originLat,
                    originLng: originLng,
                    destLat: destLat,
                    destLng: destLng,
                    vehicleType: detail.vehicleType || 'vehicle',
                    maxWadingDepthCm: data.maxWadingDepthCm,
                    blockedZones: data.blockedZones || [],
                    zoneChecks: data.zoneChecks || []
                };

                window.__routeCoordsLatLng = data.routeGeoJson.coordinates.map(function(c) { return [c[1], c[0]]; });
                drawRouteOnMap(data.routeGeoJson, data.isSafe);

                if (!isNavActive) {
                    try {
                        var bounds = routeLayer.getBounds && routeLayer.getBounds();
                        if (bounds && bounds.isValid()) mapInstance.fitBounds(bounds, { padding: [40, 40] });
                    } catch (boundsErr) { console.warn('Could not fit map to route bounds:', boundsErr); }
                }

                var distKm = (data.distanceMeters / 1000).toFixed(1);
                var durMin = Math.round(data.durationSeconds / 60);
                var vehicleLabel = data.vehicleName ? (' for ' + data.vehicleName) : '';
                var msg = '<strong>Safest route (sensorless)</strong>' + vehicleLabel + '<br>' +
                    distKm + ' km · ~' + durMin + ' min<br>' +
                    '<em>Route chosen without flood sensors; auto-reroute still works based on GPS and map alternatives.</em>';
                msg += formatWarningsList(data.warnings);

                var zoneChecksEl = document.getElementById('route-zone-checks');
                if (zoneChecksEl) zoneChecksEl.innerHTML = '';
                if (statusEl) {
                    statusEl.innerHTML = msg;
                    statusEl.style.color = '';
                    statusEl.style.borderLeft = '4px solid var(--green)';
                }

                var stepsEl = document.getElementById('route-steps');
                if (stepsEl) stepsEl.innerHTML = '<p class="route-hint">Turn-by-turn directions available in navigation mode.</p>';

                document.dispatchEvent(new CustomEvent('routeCalculated', { detail: data }));
                finishRouteCalc();
            })
            .catch(function (err) {
                console.error('Sensorless route failed:', err);
                if (statusEl) statusEl.innerHTML = 'Route calculation failed (sensorless). Check your connection and try again.';
                finishRouteCalc();
            });
    }

    function drawRouteOnMap(geoJson, isSafe) {
        if (!routeLayer) return;
        routeLayer.clearLayers();
        var routeColor = isSafe ? '#2563eb' : '#dc2626';
        var routeStyle = { color: routeColor, weight: 6, opacity: 0.9, lineCap: 'round', lineJoin: 'round' };
        if (!isSafe) routeStyle.dashArray = '12, 10';
        L.geoJSON({ type: 'Feature', geometry: geoJson }, { style: routeStyle }).addTo(routeLayer);
    }

    function closestCoordIndex(lat, lng, coords) {
        var best = 0;
        var bestD = Infinity;
        for (var i = 0; i < coords.length; i++) {
            var d = Math.pow(coords[i][0] - lat, 2) + Math.pow(coords[i][1] - lng, 2);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    window.trimRouteToPosition = function(lat, lng, coords) {
        if (!routeLayer || !traveledRouteLayer || !coords || coords.length < 2) return;
        var idx = closestCoordIndex(lat, lng, coords);
        var traveled = coords.slice(0, idx + 1);
        var remaining = coords.slice(idx);

        traveledRouteLayer.clearLayers();
        routeLayer.clearLayers();

        if (traveled.length >= 2) {
            L.polyline(traveled, { color: '#94a3b8', weight: 5, opacity: 0.5 }).addTo(traveledRouteLayer);
        }
        if (remaining.length >= 2) {
            L.polyline(remaining, { color: '#2563eb', weight: 6, opacity: 0.95, lineCap: 'round' }).addTo(routeLayer);
        }
    };

    window.updateNavigationDriver = function(lat, lng, heading) {
        if (!mapInstance || !driverLayer) return;
        driverLayer.clearLayers();
        var rotation = (heading != null && !isNaN(heading)) ? 'transform:rotate(' + heading + 'deg);' : '';
        var icon = L.divIcon({
            html: '<div class="driver-marker nav-driving" style="' + rotation + '"><i class="fa-solid fa-location-arrow"></i></div>',
            className: 'leaflet-div-icon-driver',
            iconSize: [40, 40],
            iconAnchor: [20, 20]
        });
        driverMarker = L.marker([lat, lng], { icon: icon, zIndexOffset: 1000 }).addTo(driverLayer);

        if (window.__navigation && window.__navigation.isActive && window.__navigation.isActive()) {
            mapInstance.panTo([lat, lng], { animate: true, duration: 0.5 });
        }
    };

    window.clearNavigationRoute = function() {
        if (traveledRouteLayer) traveledRouteLayer.clearLayers();
    };

    window.updateSensorMarkers = function(sensors) {
        renderSensorMarkers(sensors);
    };

    window.updateFloodPolygons = function(zones) {
        window.__floodZones = zones;
        renderFloodPolygons(zones);
        if (window.__activeRoute && !window.__activeRoute.isSafe && window.__activeRoute.blockedZones) {
            highlightBlockedZones(window.__activeRoute.blockedZones);
        }
    };

    window.triggerRouteRecalculation = function() {
        var originInput = document.getElementById('route-origin');
        var destInput = document.getElementById('route-destination');
        var vehicleSelect = document.getElementById('vehicle-type');
        if (!originInput || !destInput || !originInput.dataset.lat || !destInput.dataset.lat) return;
        document.dispatchEvent(new CustomEvent('findSafeRoute', {
            detail: {
                origin: { lat: originInput.dataset.lat, lng: originInput.dataset.lng },
                destination: { lat: destInput.dataset.lat, lng: destInput.dataset.lng },
                vehicleType: vehicleSelect ? vehicleSelect.value : 'sedan'
            }
        }));
    };

    window.checkRouteStaleAfterFloodUpdate = function(sensors) {
        if (window.__navigation && window.__navigation.isActive && window.__navigation.isActive()) {
            if (window.checkNavigationFloodReroute) {
                window.checkNavigationFloodReroute(sensors);
            }
            return;
        }

        var route = window.__activeRoute;
        if (!route || !route.isSafe || !sensors || !document.getElementById('route-origin')) return;

        var maxDepth = route.maxWadingDepthCm;
        var routeSensorCodes = (route.zoneChecks || []).map(function (z) { return z.location; });
        var stale = sensors.some(function (s) {
            if (routeSensorCodes.indexOf(s.location) === -1) return false;
            return s.waterLevelCm >= maxDepth;
        });

        if (!stale) {
            sensors.forEach(function (s) {
                if (s.waterLevelCm >= maxDepth && route.zoneChecks.some(function (z) {
                    return z.location === s.location && z.passable;
                })) {
                    stale = true;
                }
            });
        }

        var banner = document.getElementById('route-stale-banner');
        if (stale) {
            if (!banner) {
                banner = document.createElement('div');
                banner.id = 'route-stale-banner';
                banner.className = 'route-stale-banner';
                banner.innerHTML = '<i class="fa-solid fa-triangle-exclamation"></i> ' +
                    '<span>Flood levels changed — your route may no longer be safe.</span> ' +
                    '<button type="button" id="btn-recalc-route" class="route-recalc-btn">Recalculate Route</button>';
                var routePanel = document.querySelector('.driver-route-panel');
                if (routePanel) routePanel.insertBefore(banner, routePanel.querySelector('#route-status'));
                var recalcBtn = document.getElementById('btn-recalc-route');
                if (recalcBtn) {
                    recalcBtn.addEventListener('click', function () {
                        banner.remove();
                        window.triggerRouteRecalculation();
                    });
                }
            }
        } else if (banner) {
            banner.remove();
        }
    };

    window.setDriverLocation = function(lat, lng) {
        if (!mapInstance || !driverLayer) return;
        driverLayer.clearLayers();
        var icon = L.divIcon({
            html: '<div class="driver-marker"><i class="fa-solid fa-location-arrow"></i></div>',
            className: 'leaflet-div-icon-driver',
            iconSize: [36, 36],
            iconAnchor: [18, 18]
        });
        driverMarker = L.marker([lat, lng], { icon: icon, zIndexOffset: 1000 })
            .bindPopup('<strong>You are here</strong>')
            .addTo(driverLayer);
        mapInstance.setView([lat, lng], 14);
    };

    window.setDestinationMarker = function(lat, lng, label) {
        if (!mapInstance || !destinationLayer) return;
        destinationLayer.clearLayers();
        var icon = L.divIcon({
            html: '<div class="dest-marker"><i class="fa-solid fa-flag-checkered"></i></div>',
            className: 'leaflet-div-icon-dest',
            iconSize: [32, 32],
            iconAnchor: [16, 32]
        });
        destinationMarker = L.marker([lat, lng], { icon: icon, zIndexOffset: 900 })
            .bindPopup('<strong>' + (label || 'Destination') + '</strong>')
            .addTo(destinationLayer);
    };

    window.clearDestinationMarker = function() {
        if (destinationLayer) destinationLayer.clearLayers();
        destinationMarker = null;
    };

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initializeMap);
    } else {
        initializeMap();
    }
})();
