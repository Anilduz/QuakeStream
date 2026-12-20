// Light view of the map page, used during traffic spikes. The page was rendered once on the server
// (and cached); this script draws the map and refreshes list and map from the cached JSON API
// every minute, so no live server connection is held per visitor.
import * as map from './quakeMap.js';

const dataEl = document.getElementById('qs-lite');
const data = dataEl ? JSON.parse(dataEl.textContent) : null;

// A shared cache (browser or CDN) may have served this page without the visitor's saved filters:
// when the address has no filters but a saved choice exists, open the address that carries it.
(() => {
  const keys = ['aralik', 'min', 'ulke', 'derinlik', 'il', 'tarih'];
  const here = new URLSearchParams(location.search);
  const saved = document.cookie.split('; ').find(c => c.startsWith('qs-filtre='));
  if (!saved || keys.some(k => here.has(k))) return;
  const wanted = new URLSearchParams(decodeURIComponent(saved.slice('qs-filtre='.length)));
  for (const [k, v] of here) if (!keys.includes(k)) wanted.set(k, v);
  if ([...wanted.keys()].some(k => keys.includes(k)) && !data?.savedApplied) location.replace(location.pathname + '?' + wanted);
})();
const REFRESH_MS = 60_000;

const listEl = document.querySelector('[data-list]');
const panel = document.querySelector('.panel');
const known = new Set();

const severity = (m) => m >= 6 ? 'major' : m >= 4.5 ? 'strong' : m >= 3 ? 'light' : 'minor';
const fmtTime = (iso) => {
    const d = new Date(iso);
    if (data.lang === 'en') {
        return d.toLocaleString('en-GB', { timeZone: 'UTC', day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }).replace(',', '') + ' UTC';
    }
    return d.toLocaleString('tr-TR', { timeZone: 'Europe/Istanbul', day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }).replace(',', '');
};

function item(q) {
    const li = document.createElement('li');
    li.className = 'sev-' + severity(q.magnitude);
    li.dataset.id = q.id;
    const mag = document.createElement('span'); mag.className = 'mag'; mag.textContent = q.magnitude.toFixed(1);
    const where = document.createElement('span'); where.className = 'where'; where.textContent = q.location;
    const when = document.createElement('span'); when.className = 'when';
    when.textContent = `${fmtTime(q.occurredAt)} · ${(Math.round(q.depthKm * 10) / 10).toString()} km`;
    const a = document.createElement('a'); a.className = 'share'; a.href = map.pathFor(q.id); a.textContent = '↗';
    a.title = data.text.details; a.setAttribute('data-enhance-nav', 'false');
    li.append(mag, where, when, a);
    return li;
}

function render(quakes) {
    if (!listEl) return;
    listEl.replaceChildren(...quakes.slice(0, 100).map(item));
}

async function refresh() {
    // A chosen day is a fixed window; otherwise the last N hours.
    const p = data.query.from
        ? new URLSearchParams({ from: data.query.from, to: data.query.to, minMagnitude: data.query.minMagnitude, limit: 500 })
        : new URLSearchParams({ hours: data.query.hours, minMagnitude: data.query.minMagnitude, limit: 500 });
    for (const k of ['country', 'province', 'minDepth', 'maxDepth']) {
        if (data.query[k] !== null && data.query[k] !== undefined && data.query[k] !== '') p.set(k, data.query[k]);
    }
    try {
        const res = await fetch('/api/quakes?' + p, { headers: { accept: 'application/json' } });
        if (!res.ok) return;
        const quakes = await res.json();
        for (const q of [...quakes].reverse()) {
            map.upsert(q, known.has(q.id), !known.has(q.id), true);
            known.add(q.id);
        }
        render(quakes);
    } catch {
        // Offline or overloaded: keep what is on screen and try again next minute.
    }
}

if (data) {
    try {
        map.init('map', data.quakes, null, data.tiles, data.lang);
        data.quakes.forEach(q => known.add(q.id));
        if (!data.country) map.fitVisible(false);
    } catch {
        // No map (script blocked): the list still works.
    }

    document.addEventListener('click', (e) => {
        if (e.target.closest('[data-sheet-toggle]')) {
            panel?.classList.toggle('open');
            return;
        }
        const li = e.target.closest('[data-list] li');
        if (li && !e.target.closest('a')) {
            map.focus(li.dataset.id);
            panel?.classList.remove('open');
        }
    });

    // Filters apply on change, without a separate click.
    const filterForm = document.querySelector('form.filters');
    // Remember the choice (same cookie as the live view); the defaults are left out.
    filterForm?.addEventListener('submit', () => {
      const defaults = { aralik: '7d', min: '2', derinlik: 'all' };
      const parts = [];
      for (const [k, v] of new FormData(filterForm)) {
        if (v && k !== 'tarih' && defaults[k] !== v && !(k === 'min' && Number(v) === 2)) parts.push(`${k}=${encodeURIComponent(v)}`);
      }
      map.saveFilters(parts.join('&'));
    });
    filterForm?.addEventListener('change', (e) => {
      // Picking a range leaves the chosen day; picking a day overrides the range.
      if (e.target.name === 'aralik' && filterForm.elements.tarih) filterForm.elements.tarih.value = '';
      e.currentTarget.requestSubmit();
    });
    document.querySelector('[data-reset-filters]')?.addEventListener('click', (e) => {
      map.saveFilters('');
      location.href = e.currentTarget.dataset.home;
    });

    setInterval(() => { if (!document.hidden) refresh(); }, REFRESH_MS);
}
