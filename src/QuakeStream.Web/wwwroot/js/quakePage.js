// Event page: small static map and share buttons. Runs after Leaflet (this script is deferred).
(function () {
    const el = document.getElementById('quake-map');
    if (el && window.L) {
        const lat = parseFloat(el.dataset.lat), lon = parseFloat(el.dataset.lon), mag = parseFloat(el.dataset.mag);
        const map = L.map(el, { zoomControl: true, scrollWheelZoom: false, preferCanvas: true }).setView([lat, lon], 8);
        L.tileLayer(el.dataset.tiles, {
            attribution: el.dataset.attribution, maxZoom: 18,
            className: el.dataset.darken === 'true' ? 'tiles-darken' : '',
        }).addTo(map);
        const color = mag >= 6 ? '#ff3b30' : mag >= 4.5 ? '#ff9500' : mag >= 3 ? '#ffd60a' : '#64d2ff';
        L.circleMarker([lat, lon], { radius: Math.max(6, Math.pow(1.8, mag)), color, fillColor: color, fillOpacity: 0.5, weight: 2 }).addTo(map);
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
