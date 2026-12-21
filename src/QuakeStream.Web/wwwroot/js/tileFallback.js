// If the CARTO tiles keep failing (for example a key restricted to another domain answers 403),
// every map on the page switches to OpenStreetMap tiles instead of staying blank.
(function () {
    if (!window.L || !L.TileLayer) return;
    var OSM = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
    var OSM_ATTR = '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>';
    var isCarto = function (url) { return typeof url === 'string' && url.indexOf('cartocdn.com') !== -1; };
    var setUrl = L.TileLayer.prototype.setUrl;
    L.TileLayer.prototype.setUrl = function (url, noRedraw) {
        return setUrl.call(this, this._qsFallback && isCarto(url) ? OSM : url, noRedraw);
    };
    L.TileLayer.addInitHook(function () {
        if (!isCarto(this._url)) return;
        var errors = 0, loaded = 0;
        this.on('tileload', function () { loaded++; });
        this.on('tileerror', function () {
            if (this._qsFallback || loaded > 0 || ++errors < 3) return;
            this._qsFallback = true;
            var map = this._map, old = this.options.attribution;
            this.options.attribution = OSM_ATTR;
            if (map && map.attributionControl) {
                if (old) map.attributionControl.removeAttribution(old);
                map.attributionControl.addAttribution(OSM_ATTR);
            }
            if (this._container) this._container.classList.add('tiles-osm');
            setUrl.call(this, OSM);
        });
    });
})();
