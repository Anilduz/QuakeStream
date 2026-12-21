// Event page: small static map and share buttons. Runs after Leaflet (this script is deferred).
(function () {
    const el = document.getElementById('quake-map');
    if (el && window.L) {
        const lat = parseFloat(el.dataset.lat), lon = parseFloat(el.dataset.lon), mag = parseFloat(el.dataset.mag);
        const map = L.map(el, { zoomControl: true, scrollWheelZoom: false, preferCanvas: true }).setView([lat, lon], 8);
        const dark = () => document.documentElement.getAttribute('data-theme') === 'dark';
        const layer = L.tileLayer(dark() ? el.dataset.tilesDark : el.dataset.tilesLight, {
            attribution: el.dataset.attribution, maxZoom: 18,
            className: el.dataset.osm === 'true' ? 'tiles-osm' : '',
        }).addTo(map);
        document.addEventListener('qs-theme', () => layer.setUrl(dark() ? el.dataset.tilesDark : el.dataset.tilesLight));
        const css = getComputedStyle(document.documentElement);
        const color = (mag >= 6 ? css.getPropertyValue('--m-major') : mag >= 4.5 ? css.getPropertyValue('--m-strong')
            : mag >= 3 ? css.getPropertyValue('--m-light') : css.getPropertyValue('--m-minor')).trim();
        L.circleMarker([lat, lon], { radius: Math.max(6, Math.pow(1.8, mag)), color, fillColor: color, fillOpacity: 0.5, weight: 2 }).addTo(map);
        // Optional fault lines; js/faults.js loads their data only when the switch is turned on.
        import('/js/faults.js').then(f => f.addToggle(map, document.documentElement.lang)).catch(() => { });
    }

    const bar = document.querySelector('.share-bar');
    if (!bar) return;
    const url = bar.dataset.url, title = bar.dataset.title;
    const status = bar.querySelector('.copied');
    const native = bar.querySelector('[data-share="native"]');
    if (navigator.share) {
        native.hidden = false;
        native.addEventListener('click', () => navigator.share({ title, url }).catch(() => { }));
    }
    bar.querySelector('[data-share="copy"]').addEventListener('click', async () => {
        try {
            await navigator.clipboard.writeText(url);
            status.textContent = bar.dataset.copied || 'OK';
        } catch {
            status.textContent = url;
        }
    });
})();
