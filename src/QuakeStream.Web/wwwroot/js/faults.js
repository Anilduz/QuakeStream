// Active fault traces (GEM Global Active Faults Database, CC BY-SA 4.0) as an optional map layer.
// The GeoJSON (data/faults-tr.geojson, about 110 KB) is fetched the first time the layer is switched on.
const TEXT = {
    tr: {
        label: 'Fay hatları', unnamed: 'Aktif fay', slip: 'Hareket türü',
        attribution: 'Fay hatları: <a href="https://github.com/GEMScienceTools/gem-global-active-faults" target="_blank" rel="noopener">GEM GAF-DB</a> (<a href="https://creativecommons.org/licenses/by-sa/4.0/" target="_blank" rel="noopener">CC BY-SA 4.0</a>)',
        types: { Normal: 'Normal', Reverse: 'Ters', Dextral: 'Sağ yanal doğrultu atımlı', Sinistral: 'Sol yanal doğrultu atımlı',
                 'Dextral-Normal': 'Sağ yanal, normal bileşenli', 'Sinistral-Normal': 'Sol yanal, normal bileşenli',
                 'Dextral-Reverse': 'Sağ yanal, ters bileşenli', 'Sinistral-Reverse': 'Sol yanal, ters bileşenli',
                 Subduction_Thrust: 'Dalma-batma bindirmesi', Blind_Thrust: 'Kör bindirme', Strike_Slip: 'Doğrultu atımlı' },
        note: 'Kaynak: GEM GAF-DB. Gösterim amaçlıdır, konumlar yaklaşıktır.',
    },
    en: {
        label: 'Fault lines', unnamed: 'Active fault', slip: 'Slip type',
        attribution: 'Faults: <a href="https://github.com/GEMScienceTools/gem-global-active-faults" target="_blank" rel="noopener">GEM GAF-DB</a> (<a href="https://creativecommons.org/licenses/by-sa/4.0/" target="_blank" rel="noopener">CC BY-SA 4.0</a>)',
        types: { Normal: 'Normal', Reverse: 'Reverse', Dextral: 'Right-lateral strike-slip', Sinistral: 'Left-lateral strike-slip',
                 'Dextral-Normal': 'Right-lateral, normal component', 'Sinistral-Normal': 'Left-lateral, normal component',
                 'Dextral-Reverse': 'Right-lateral, reverse component', 'Sinistral-Reverse': 'Left-lateral, reverse component',
                 Subduction_Thrust: 'Subduction thrust', Blind_Thrust: 'Blind thrust', Strike_Slip: 'Strike-slip' },
        note: 'Source: GEM GAF-DB. For illustration; positions are approximate.',
    },
};

let data;          // shared by every map on the page
const states = new WeakMap();   // map -> { layer, on, lang }

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const text = (lang) => TEXT[lang] ?? TEXT.tr;

function load() {
    data ??= fetch('/data/faults-tr.geojson').then(r => {
        if (!r.ok) throw new Error('faults ' + r.status);
        return r.json();
    }).catch(e => { data = undefined; throw e; });
    return data;
}

const style = () => {
    const css = getComputedStyle(document.documentElement);
    // Slate, not red: red is the strong-earthquake colour on this map.
    return { color: css.getPropertyValue('--ink-2').trim() || '#53636e', weight: 1.3, opacity: 0.7 };
};

function popup(feature, lang) {
    const tx = text(lang);
    const p = feature.properties ?? {};
    const type = p.slip_type ? (tx.types[p.slip_type] ?? p.slip_type.replace(/_/g, ' ')) : null;
    return `<div class="fault-pop"><strong>${esc(p.name || tx.unnamed)}</strong>` +
        (type ? `<div>${tx.slip}: ${esc(type)}</div>` : '') +
        `<small>${esc(tx.note)}</small></div>`;
}

function stateOf(map, lang) {
    let s = states.get(map);
    if (!s) {
        s = { layer: null, on: false, lang, attr: null };
        states.set(map, s);
        document.addEventListener('qs-theme', () => s.layer?.setStyle(style()));
    }
    s.lang = lang === 'en' ? 'en' : 'tr';
    return s;
}

/** Shows or hides the fault layer on a Leaflet map; the data is loaded on the first call with on = true. */
export async function setFaults(map, on, lang) {
    if (!map) return;
    const s = stateOf(map, lang);
    s.on = on;
    if (!on) {
        s.layer?.remove();
        if (s.attr) map.attributionControl?.removeAttribution(s.attr);
        s.attr = null;
        return;
    }
    const geojson = await load();
    if (!s.on) return;   // switched off again while loading
    if (!map.getPane('faults')) {
        // Below the earthquake markers (overlay pane, z-index 400), above the tiles.
        map.createPane('faults').style.zIndex = 350;
    }
    s.layer ??= L.geoJSON(geojson, {
        style,
        // Thin lines are hard to tap: the canvas tolerance widens the hit area.
        renderer: L.canvas({ pane: 'faults', tolerance: 6 }),
        onEachFeature: (f, layer) => layer.bindPopup(() => popup(f, s.lang), { maxWidth: 260 }),
    });
    if (!map.hasLayer(s.layer)) s.layer.addTo(map);
    if (!s.attr) {
        s.attr = text(s.lang).attribution;
        map.attributionControl?.addAttribution(s.attr);
    }
}

/** A small on/off switch inside the map (event page mini-map). */
export function addToggle(map, lang) {
    const tx = text(lang);
    const Toggle = L.Control.extend({
        options: { position: 'topright' },
        onAdd() {
            const box = L.DomUtil.create('label', 'leaflet-bar fault-toggle');
            box.innerHTML = `<input type="checkbox" /> <span>${esc(tx.label)}</span>`;
            L.DomEvent.disableClickPropagation(box);
            const input = box.querySelector('input');
            input.addEventListener('change', () => {
                setFaults(map, input.checked, lang).catch(() => { input.checked = false; });
            });
            return box;
        },
    });
    new Toggle().addTo(map);
}
