// Thin Leaflet wrapper driven from Blazor via JS interop.
const markers = new Map();
let map;
let dotnetRef;

const color = (m) => m >= 6 ? '#ff3b30' : m >= 4.5 ? '#ff9500' : m >= 3 ? '#ffd60a' : '#64d2ff';
const radius = (m) => Math.max(4, Math.pow(1.8, m));

function popup(q) {
    const when = new Date(q.occurredAt).toLocaleString('tr-TR');
    return `<strong>M${q.magnitude.toFixed(1)} ${q.magnitudeType}</strong><br>${q.location}<br>` +
        `${when}<br>Derinlik / depth: ${q.depthKm.toFixed(1)} km<br><small>${q.provider}</small>`;
}

export function init(elementId, quakes, ref, tiles) {
    dotnetRef = ref;
    map = L.map(elementId, { zoomControl: true, preferCanvas: true }).setView([39.0, 35.2], 6);
    // Tile URL comes from server config: CARTO dark with an API key, otherwise OpenStreetMap.
    L.tileLayer(tiles.url, {
        attribution: tiles.attribution,
        maxZoom: 18,
        className: tiles.darken ? 'tiles-darken' : '',
    }).addTo(map);
    // Draw oldest first so the newest markers end up on top.
    [...quakes].reverse().forEach(q => upsert(q, false, false));
}

export function upsert(q, isRevision, animate = true) {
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
    marker.magnitude = q.magnitude;
    marker.on('click', () => dotnetRef?.invokeMethodAsync('Select', q.id));
    marker.addTo(map);
    markers.set(q.id, marker);
}

export function focus(id) {
    const marker = markers.get(id);
    if (!marker || !map) return;
    map.flyTo(marker.getLatLng(), Math.max(map.getZoom(), 8), { duration: 0.6 });
    marker.openPopup();
}

export function setMinMagnitude(min) {
    markers.forEach((marker) => {
        const visible = marker.magnitude >= min;
        if (visible && !map.hasLayer(marker)) marker.addTo(map);
        if (!visible && map.hasLayer(marker)) marker.remove();
    });
}

export function dispose() {
    map?.remove();
    map = undefined;
    markers.clear();
    dotnetRef = undefined;
}
