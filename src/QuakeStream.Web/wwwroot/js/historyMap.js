// Map for the fault and historic-earthquake pages: approximate fault traces, recent quakes and/or an epicentre.
// Data comes from a JSON block inside the map element; nothing is fetched. Runs after Leaflet (deferred).
(function () {
    const el = document.getElementById('history-map');
    if (!el || !window.L) return;
    let data = {};
    try { data = JSON.parse(el.querySelector('script[type="application/json"]')?.textContent || '{}'); } catch { return; }
    el.querySelector('script[type="application/json"]')?.remove();

    const map = L.map(el, { zoomControl: true, scrollWheelZoom: false, preferCanvas: true });
    const dark = () => document.documentElement.getAttribute('data-theme') === 'dark';
    const tiles = L.tileLayer(dark() ? el.dataset.tilesDark : el.dataset.tilesLight, {
        attribution: el.dataset.attribution, maxZoom: 18,
        className: el.dataset.osm === 'true' ? 'tiles-osm' : '',
    }).addTo(map);
    const css = () => getComputedStyle(document.documentElement);
    const colour = (mag) => {
        const c = css();
        return (mag >= 6 ? c.getPropertyValue('--m-major') : mag >= 4.5 ? c.getPropertyValue('--m-strong')
            : mag >= 3 ? c.getPropertyValue('--m-light') : c.getPropertyValue('--m-minor')).trim();
    };
    const traceStyle = () => ({ color: css().getPropertyValue('--trace').trim() || '#1f4f7a', weight: 2.2, opacity: 0.85 });
    const esc = (s) => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

    const bounds = L.latLngBounds([]);
    const traces = (data.traces || []).map(t => t.map(([lon, lat]) => [lat, lon]));
    const lines = traces.length ? L.polyline(traces, traceStyle()).addTo(map) : null;
    if (lines) bounds.extend(lines.getBounds());
    if (data.attribution) map.attributionControl.addAttribution(data.attribution);

    const markers = [];
    for (const q of data.quakes || []) {
        const col = colour(q.mag);
        const m = L.circleMarker([q.lat, q.lon], { radius: Math.max(3, Math.min(12, Math.pow(1.6, q.mag))), color: col, fillColor: col, fillOpacity: 0.55, weight: 1 })
            .bindPopup(`<a href="${esc(q.href)}">${esc(q.label)}</a>`)
            .addTo(map);
        markers.push([m, q.mag]);
        if (!lines) bounds.extend([q.lat, q.lon]);
    }

    const epi = data.epicentre;
    let epiMarker = null;
    if (epi) {
        const col = colour(epi.mag);
        epiMarker = L.circleMarker([epi.lat, epi.lon], { radius: 12, color: col, fillColor: col, fillOpacity: 0.45, weight: 2 })
            .bindTooltip(esc(epi.label)).addTo(map);
    }

    if (epi) map.setView([epi.lat, epi.lon], 7);
    else if (bounds.isValid()) map.fitBounds(bounds, { padding: [16, 16], maxZoom: 9 });
    else map.setView([39, 35], 5);

    document.addEventListener('qs-theme', () => {
        tiles.setUrl(dark() ? el.dataset.tilesDark : el.dataset.tilesLight);
        lines?.setStyle(traceStyle());
        for (const [m, mag] of markers) { const c = colour(mag); m.setStyle({ color: c, fillColor: c }); }
        if (epiMarker) { const c = colour(epi.mag); epiMarker.setStyle({ color: c, fillColor: c }); }
    });
})();
