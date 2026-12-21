// "Hissettim": felt map and the optional "use my location" button. The form works without this script.
(function () {
    const css = getComputedStyle(document.documentElement);
    const color = mmi => css.getPropertyValue(mmi >= 6.5 ? '--m-major' : mmi >= 5.5 ? '--m-strong' : mmi >= 4 ? '--m-light' : '--m-minor').trim();
    const roman = n => ['I', 'II', 'III', 'IV', 'V', 'VI', 'VII', 'VIII', 'IX', 'X', 'XI', 'XII'][Math.min(12, Math.max(1, Math.round(n))) - 1];

    const el = document.getElementById('felt-map');
    if (el && window.L) {
        const lat = parseFloat(el.dataset.lat), lon = parseFloat(el.dataset.lon), half = parseFloat(el.dataset.size) / 2;
        const cells = JSON.parse(el.dataset.cells || '[]');
        const source = document.getElementById('quake-map');
        const dark = () => document.documentElement.getAttribute('data-theme') === 'dark';
        const tiles = () => source ? (dark() ? source.dataset.tilesDark : source.dataset.tilesLight) : 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
        const map = L.map(el, { scrollWheelZoom: false, preferCanvas: true });
        const layer = L.tileLayer(tiles(), {
            attribution: source ? source.dataset.attribution : '© OpenStreetMap', maxZoom: 14,
            className: source && source.dataset.osm === 'true' ? 'tiles-osm' : '',
        }).addTo(map);
        document.addEventListener('qs-theme', () => layer.setUrl(tiles()));

        const bounds = L.latLngBounds([[lat, lon], [lat, lon]]);
        for (const c of cells) {
            const b = [[c.lat - half, c.lon - half], [c.lat + half, c.lon + half]];
            const fill = color(c.mmi);
            L.rectangle(b, { color: fill, weight: 1, fillColor: fill, fillOpacity: 0.55 })
                .bindTooltip((el.dataset.cellLabel || '{0} · {1}').replace('{0}', c.n).replace('{1}', roman(c.mmi)))
                .addTo(map);
            bounds.extend(b);
        }
        L.circleMarker([lat, lon], { radius: 7, color: css.getPropertyValue('--ink').trim(), weight: 2, fillOpacity: 0 }).addTo(map);
        map.fitBounds(bounds.pad(0.15), { maxZoom: 10 });
    }

    const form = document.getElementById('felt-form');
    if (!form || !('geolocation' in navigator)) return;
    const latInput = form.querySelector('[name="lat"]'), lonInput = form.querySelector('[name="lon"]');
    const province = form.querySelector('[name="province"]');
    const status = form.querySelector('.felt-geo-status');
    const locate = form.querySelector('[data-action="locate"]'), clear = form.querySelector('[data-action="clear"]');
    form.querySelectorAll('[data-geo]').forEach(e => e.hidden = false);

    const reset = () => { latInput.value = ''; lonInput.value = ''; clear.hidden = true; status.textContent = ''; };
    // Rounded here so only the ~10 km square leaves the browser; the server rounds again.
    const round = v => (Math.round(v * 10) / 10).toFixed(1);

    locate.addEventListener('click', () => {
        locate.disabled = true;
        navigator.geolocation.getCurrentPosition(pos => {
            latInput.value = round(pos.coords.latitude);
            lonInput.value = round(pos.coords.longitude);
            province.value = '';
            clear.hidden = false;
            status.textContent = form.dataset.locateOk;
            locate.disabled = false;
        }, () => {
            reset();
            status.textContent = form.dataset.locateFail;
            locate.disabled = false;
        }, { enableHighAccuracy: false, timeout: 15000, maximumAge: 600000 });
    });
    clear.addEventListener('click', reset);
    province.addEventListener('change', () => { if (province.value) reset(); });
})();
