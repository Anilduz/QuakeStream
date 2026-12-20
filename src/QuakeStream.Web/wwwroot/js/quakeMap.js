// Thin Leaflet wrapper driven from Blazor via JS interop.
// Location and notification features run only after the visitor opts in (see /aydinlatma-metni).
const markers = new Map();
let map;
let dotnetRef;
let heatLayer;
let heatOn = false;
let meLayer;
let me;              // { lat, lon } rounded, only after explicit consent
let notify = null;   // { minMagnitude, radiusKm } while notifications are on
let lang = 'tr';

const TEXT = {
    tr: { depth: 'Derinlik', details: 'Ayrıntı ve paylaş →', me: 'Yaklaşık konumunuz', unsupported: 'Tarayıcınız konum özelliğini desteklemiyor.',
          denied: 'Konum izni verilmedi.', failed: 'Konum alınamadı.', quake: (m, km) => `M${m} deprem, ${km} km uzakta` },
    en: { depth: 'Depth', details: 'Details and share →', me: 'Your approximate location', unsupported: 'Your browser does not support location.',
          denied: 'Location permission was not granted.', failed: 'Could not get your location.', quake: (m, km) => `M${m} earthquake, ${km} km away` },
};
const t = () => TEXT[lang] ?? TEXT.tr;

// Magnitude ramp from the theme tokens (css/theme.css), so markers follow light and dark.
const ramp = {};
function readRamp() {
    const css = getComputedStyle(document.documentElement);
    for (const k of ['minor', 'light', 'strong', 'major']) ramp[k] = css.getPropertyValue('--m-' + k).trim();
}
readRamp();
const color = (m) => m >= 6 ? ramp.major : m >= 4.5 ? ramp.strong : m >= 3 ? ramp.light : ramp.minor;
let tileLayer;
let tileSet;
const isDark = () => document.documentElement.getAttribute('data-theme') === 'dark';
const radius = (m) => Math.max(4, Math.pow(1.8, m));

const escapeHtml = (s) => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

export function pathFor(id) {
    const i = id.indexOf(':');
    const rest = i < 0 ? `x/${encodeURIComponent(id)}` : `${encodeURIComponent(id.slice(0, i))}/${encodeURIComponent(id.slice(i + 1))}`;
    return lang === 'en' ? `/en/earthquake/${rest}` : `/deprem/${rest}`;
}

function popup(q) {
    // The visitor's own time zone: the map is used worldwide.
    const when = new Date(q.occurredAt).toLocaleString(lang === 'en' ? 'en-GB' : 'tr-TR', { timeZoneName: 'short' });
    return `<strong>M${q.magnitude.toFixed(1)} ${escapeHtml(q.magnitudeType)}</strong><br>${escapeHtml(q.location)}<br>` +
        `${when}<br>${t().depth}: ${q.depthKm.toFixed(1)} km<br><small>${escapeHtml(q.provider)}</small><br>` +
        `<a href="${pathFor(q.id)}" data-enhance-nav="false">${t().details}</a>`;
}

export function init(elementId, quakes, ref, tiles, language) {
    dotnetRef = ref;
    lang = language === 'en' ? 'en' : 'tr';
    // Turkish visitors start on Türkiye, English visitors on the whole world.
    map = L.map(elementId, { zoomControl: true, preferCanvas: true, worldCopyJump: true, minZoom: 2 })
        .setView(lang === 'en' ? [25, 20] : [39.0, 35.2], lang === 'en' ? 2 : 6);
    // Tile URL comes from server config: CARTO dark with an API key, otherwise OpenStreetMap.
    tileSet = tiles;
    tileLayer = L.tileLayer(isDark() ? tiles.dark : tiles.light, {
        attribution: tiles.attribution,
        maxZoom: 18,
        className: tiles.osm ? 'tiles-osm' : '',
    }).addTo(map);
    document.addEventListener('qs-theme', onTheme);
    // Draw oldest first so the newest markers end up on top.
    [...quakes].reverse().forEach(q => upsert(q, false, false, true));
}

function onTheme() {
    if (!map) return;
    readRamp();
    tileLayer?.setUrl(isDark() ? tileSet.dark : tileSet.light);
    markers.forEach((m) => {
        const c = color(m.quake?.magnitude ?? 0);
        m.setStyle({ color: c, fillColor: c });
    });
}

export function upsert(q, isRevision, animate = true, visible = true) {
    if (!map) return;
    markers.get(q.id)?.remove();
    const marker = L.circleMarker([q.latitude, q.longitude], {
        radius: radius(q.magnitude),
        color: color(q.magnitude),
        fillColor: color(q.magnitude),
        fillOpacity: 0.45,
        weight: 1.5,
        className: animate && !isRevision ? 'quake-pulse' : '',
    }).bindPopup(popup(q));
    marker.quake = q;
    marker.visible = visible;
    marker.on('click', () => dotnetRef?.invokeMethodAsync('Select', q.id));
    if (visible && !heatOn) marker.addTo(map);
    markers.set(q.id, marker);
    if (animate && !isRevision) maybeNotify(q);
    if (heatOn) drawHeat();
}

/** Shows exactly the given ids (the server applies time, magnitude, depth and province filters). */
export function setVisible(ids) {
    const show = new Set(ids);
    markers.forEach((marker, id) => {
        marker.visible = show.has(id);
        const want = marker.visible && !heatOn;
        if (want && !map.hasLayer(marker)) marker.addTo(map);
        if (!want && map.hasLayer(marker)) marker.remove();
    });
    if (heatOn) drawHeat();
}

/** Zooms to the visible events (after a country change); the whole world when none is selected. */
export function fitVisible(world) {
    if (!map) return;
    if (world) { map.setView([25, 20], 2); return; }
    const pts = [];
    markers.forEach(m => m.visible && pts.push(m.getLatLng()));
    if (pts.length === 1) map.setView(pts[0], 7);
    else if (pts.length > 1) map.fitBounds(L.latLngBounds(pts), { padding: [30, 30], maxZoom: 8 });
}

export function focus(id) {
    const marker = markers.get(id);
    if (!marker || !map) return;
    if (!map.hasLayer(marker)) marker.addTo(map);
    map.flyTo(marker.getLatLng(), Math.max(map.getZoom(), 8), { duration: 0.6 });
    marker.openPopup();
}

// ---- Heatmap (vendored Leaflet.heat, loaded on first use) ----
function loadHeat() {
    if (L.heatLayer) return Promise.resolve();
    return new Promise((resolve, reject) => {
        const s = document.createElement('script');
        s.src = '/lib/leaflet-heat/leaflet-heat.js';
        s.onload = resolve;
        s.onerror = reject;
        document.head.appendChild(s);
    });
}

function drawHeat() {
    if (!map || !L.heatLayer) return;
    const points = [];
    markers.forEach(m => {
        if (m.visible) points.push([m.quake.latitude, m.quake.longitude, Math.min(1, Math.max(0.15, m.quake.magnitude / 6))]);
    });
    if (!heatLayer) heatLayer = L.heatLayer(points, { radius: 22, blur: 18, maxZoom: 9 });
    else heatLayer.setLatLngs(points);
    if (!map.hasLayer(heatLayer)) heatLayer.addTo(map);
}

export async function setHeatmap(on) {
    heatOn = on;
    if (on) {
        await loadHeat();
        markers.forEach(m => map.hasLayer(m) && m.remove());
        drawHeat();
    } else {
        heatLayer?.remove();
        markers.forEach(m => m.visible && !map.hasLayer(m) && m.addTo(map));
    }
}

// ---- Location: asked only after the visitor ticks the consent box and presses the button ----
export function requestLocation() {
    return new Promise((resolve) => {
        if (!('geolocation' in navigator)) { resolve({ error: t().unsupported }); return; }
        navigator.geolocation.getCurrentPosition(
            (pos) => {
                // Rounded to ~1 km before it leaves this function; never stored by the browser or the server.
                const lat = Math.round(pos.coords.latitude * 100) / 100;
                const lon = Math.round(pos.coords.longitude * 100) / 100;
                me = { lat, lon };
                showMe();
                resolve({ lat, lon });
            },
            (err) => resolve({ error: err.code === 1 ? t().denied : t().failed }),
            { enableHighAccuracy: false, timeout: 15000, maximumAge: 600000 });
    });
}

function showMe() {
    if (!map || !me) return;
    meLayer?.remove();
    meLayer = L.layerGroup([
        L.circleMarker([me.lat, me.lon], { radius: 7, color: '#30d158', fillColor: '#30d158', fillOpacity: 0.9, weight: 2 }).bindPopup(t().me),
    ]).addTo(map);
}

export function setRadius(km) {
    if (!map || !me) return;
    showMe();
    meLayer.addLayer(L.circle([me.lat, me.lon], { radius: km * 1000, color: '#30d158', weight: 1, fill: false, dashArray: '4 6', interactive: false }));
}

export function forgetLocation() {
    me = undefined;
    notify = null;
    meLayer?.remove();
    meLayer = undefined;
}

// ---- Notifications: browser-only, while this page is open; nothing is sent to a push service ----
export async function enableNotifications(minMagnitude, radiusKm) {
    if (!('Notification' in window)) return 'unsupported';
    const permission = Notification.permission === 'granted' ? 'granted' : await Notification.requestPermission();
    notify = permission === 'granted' ? { minMagnitude, radiusKm } : null;
    return permission;
}

export function updateNotifications(minMagnitude, radiusKm) {
    if (notify) notify = { minMagnitude, radiusKm };
}

export function disableNotifications() { notify = null; }

function distanceKm(a, b, c, d) {
    const r = (x) => x * Math.PI / 180;
    const h = Math.sin(r(c - a) / 2) ** 2 + Math.cos(r(a)) * Math.cos(r(c)) * Math.sin(r(d - b) / 2) ** 2;
    return 2 * 6371 * Math.asin(Math.min(1, Math.sqrt(h)));
}

function maybeNotify(q) {
    if (!notify || !me || Notification.permission !== 'granted' || q.magnitude < notify.minMagnitude) return;
    const km = distanceKm(me.lat, me.lon, q.latitude, q.longitude);
    if (km > notify.radiusKm) return;
    const n = new Notification(t().quake(q.magnitude.toFixed(1), Math.round(km)), {
        body: q.location,
        tag: q.id,
        icon: '/favicon.png',
    });
    n.onclick = () => { window.focus(); window.location.href = pathFor(q.id); };
}

export function dispose() {
    document.removeEventListener("qs-theme", onTheme);
    map?.remove();
    map = undefined;
    heatLayer = undefined;
    meLayer = undefined;
    markers.clear();
    dotnetRef = undefined;
}
