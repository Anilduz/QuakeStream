// Embeddable widgets (/embed/son-depremler, /embed/harita). The server rendered the first view;
// this script refreshes it from the cached JSON API once a minute. No cookies, no storage, no analytics.
(() => {
    'use strict';
    const dataEl = document.getElementById('qe-data');
    if (!dataEl) return;
    const cfg = JSON.parse(dataEl.textContent);
    const en = cfg.lang === 'en';

    const severity = (m) => m >= 6 ? 'major' : m >= 4.5 ? 'strong' : m >= 3 ? 'light' : 'minor';
    const colors = { minor: '#7a8f9f', light: '#c99512', strong: '#d9621a', major: '#c4302b' };
    const pathFor = (id) => {
        const i = id.indexOf(':');
        return cfg.detailBase + (i < 0 ? `/x/${encodeURIComponent(id)}` : `/${encodeURIComponent(id.slice(0, i))}/${encodeURIComponent(id.slice(i + 1))}`);
    };
    const pad = (n) => String(n).padStart(2, '0');
    const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    // Turkish widgets show Türkiye time (UTC+3, no daylight saving), English ones UTC, like the site.
    const fmtTime = (iso) => {
        const d = new Date(Date.parse(iso) + (en ? 0 : 3 * 3600_000));
        const hm = `${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}`;
        return (en ? `${pad(d.getUTCDate())} ${months[d.getUTCMonth()]} ${hm}` : `${pad(d.getUTCDate())}.${pad(d.getUTCMonth() + 1)} ${hm}`) + ' ' + cfg.text.tz;
    };
    let regionNames = null;
    try { regionNames = new Intl.DisplayNames([cfg.lang], { type: 'region' }); } catch { /* old browser: no country names */ }
    const place = (q) => {
        if (!q.country || q.country === 'TR' || !regionNames) return q.location;
        const name = regionNames.of(q.country);
        return name && !q.location.toLowerCase().includes(name.toLowerCase()) ? `${q.location} · ${name}` : q.location;
    };
    const depth = (km) => (Math.round(km * 10) / 10).toString();

    // List widget.
    const listEl = document.querySelector('[data-list]');
    function item(q) {
        const li = document.createElement('li');
        li.className = 'sev-' + severity(q.magnitude);
        const a = document.createElement('a');
        a.href = pathFor(q.id); a.target = '_blank'; a.rel = 'noopener';
        const mag = document.createElement('span'); mag.className = 'qe-mag'; mag.textContent = q.magnitude.toFixed(1);
        const where = document.createElement('span'); where.className = 'qe-where'; where.textContent = place(q);
        const when = document.createElement('span'); when.className = 'qe-when';
        const time = document.createElement('time'); time.dateTime = q.occurredAt; time.textContent = fmtTime(q.occurredAt);
        when.append(time, ` · ${depth(q.depthKm)} km`);
        a.append(mag, where, when);
        li.append(a);
        return li;
    }
    function renderList(quakes) {
        if (!listEl) return;
        if (quakes.length === 0) {
            const li = document.createElement('li'); li.className = 'qe-empty'; li.textContent = cfg.text.empty;
            listEl.replaceChildren(li);
            return;
        }
        listEl.replaceChildren(...quakes.map(item));
    }

    // Map widget.
    let map = null, layer = null, tiles = null;
    const isDark = () => {
        const t = document.documentElement.getAttribute('data-theme');
        return t ? t === 'dark' : matchMedia('(prefers-color-scheme: dark)').matches;
    };
    function setTiles() {
        if (!map) return;
        const url = isDark() ? cfg.tiles.dark : cfg.tiles.light;
        if (tiles && tiles._url === url) return;
        if (tiles) tiles.remove();
        tiles = L.tileLayer(url, { maxZoom: 12, attribution: cfg.tiles.attribution }).addTo(map);
    }
    function popup(q) {
        const div = document.createElement('div');
        const b = document.createElement('b'); b.textContent = 'M' + q.magnitude.toFixed(1) + ' ';
        const where = document.createElement('span'); where.textContent = place(q);
        const meta = document.createElement('div'); meta.textContent = `${fmtTime(q.occurredAt)} · ${cfg.text.depth} ${depth(q.depthKm)} km`;
        const a = document.createElement('a'); a.href = pathFor(q.id); a.target = '_blank'; a.rel = 'noopener'; a.textContent = cfg.text.details + ' ↗';
        div.append(b, where, meta, a);
        return div;
    }
    function renderMap(quakes, fit) {
        if (!map) return;
        layer.clearLayers();
        // Oldest first so the newest marker is drawn on top.
        for (const q of [...quakes].reverse()) {
            const sev = severity(q.magnitude);
            L.circleMarker([q.latitude, q.longitude], {
                radius: Math.max(4, q.magnitude * 2.4), color: '#fff', weight: 1, fillColor: colors[sev], fillOpacity: .85,
            }).bindPopup(() => popup(q)).addTo(layer);
        }
        if (fit && cfg.region === 'province' && quakes.length > 0) {
            map.fitBounds(L.latLngBounds(quakes.map(q => [q.latitude, q.longitude])).pad(0.3), { maxZoom: 8 });
        }
    }
    const mapEl = document.getElementById('qe-map');
    if (mapEl && window.L) {
        const world = cfg.region === 'world';
        map = L.map(mapEl, { zoomControl: true, scrollWheelZoom: false, worldCopyJump: true, attributionControl: true })
            .setView(world ? [25, 20] : [39.0, 35.3], world ? 1 : 5);
        map.attributionControl.setPrefix(false);
        layer = L.layerGroup().addTo(map);
        setTiles();
        matchMedia('(prefers-color-scheme: dark)').addEventListener?.('change', setTiles);
    }

    function render(quakes, fit) {
        renderList(quakes);
        renderMap(quakes, fit);
    }
    render(cfg.quakes, true);

    let last = Date.now();
    async function refresh() {
        // Hidden tabs skip a round; coming back refreshes once, at most every 30 seconds.
        if (document.hidden || Date.now() - last < 30_000) return;
        last = Date.now();
        try {
            const res = await fetch(cfg.api, { headers: { Accept: 'application/json' }, credentials: 'omit' });
            if (!res.ok) return;
            render(await res.json(), false);
        } catch { /* offline or rate limited: keep what is shown */ }
    }
    setInterval(refresh, cfg.refreshMs);
    document.addEventListener('visibilitychange', () => { if (!document.hidden) refresh(); });
})();
