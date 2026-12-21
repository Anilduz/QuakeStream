// Widget builder on /gomulebilir and /en/embed: turns the form into an iframe address, refreshes the preview
// and the code to copy. Nothing is stored or sent anywhere.
(() => {
    'use strict';
    const form = document.getElementById('embed-form');
    if (!form) return;
    const frame = document.getElementById('embed-frame');
    const code = document.getElementById('embed-code');
    const copy = document.getElementById('embed-copy');
    const status = document.getElementById('embed-status');
    const base = form.dataset.base || location.origin;
    const titles = JSON.parse(form.dataset.titles || '{}');
    const province = form.elements.province;

    const value = (name) => form.elements[name]?.value ?? '';
    const clamp = (v, lo, hi, d) => { const n = parseInt(v, 10); return Number.isFinite(n) ? Math.min(hi, Math.max(lo, n)) : d; };

    function build() {
        const kind = value('kind');
        const p = new URLSearchParams();
        p.set('min', value('min'));
        const prov = value('province');
        if (prov) p.set('province', prov);
        else if (value('region') === 'world') p.set('region', 'world');
        p.set('count', String(clamp(value('count'), 5, 50, 10)));
        if (value('theme') !== 'auto') p.set('theme', value('theme'));
        if (value('lang') === 'en') p.set('lang', 'en');
        const src = `${base}/embed/${kind}?${p}`;
        const height = clamp(value('height'), 200, 1200, 420);
        const t = titles[value('lang')] || {};
        const title = `${kind === 'harita' ? t.map : t.list} · ${t.brand}`.replace(/"/g, '&quot;');
        const max = kind === 'harita' ? 640 : 480;
        return {
            src, height,
            html: `<iframe src="${src}" title="${title}" width="100%" height="${height}" style="border:0;max-width:${max}px" loading="lazy"></iframe>`,
        };
    }

    let timer = 0;
    function update() {
        // A province only makes sense in Türkiye.
        const world = value('region') === 'world';
        province.disabled = world;
        if (world) province.value = '';
        const b = build();
        code.value = b.html;
        clearTimeout(timer);
        timer = setTimeout(() => {
            if (frame.src !== b.src) frame.src = b.src;
            frame.height = String(b.height);
        }, 300);
    }

    form.addEventListener('input', update);
    form.addEventListener('change', update);
    form.addEventListener('submit', (e) => e.preventDefault());
    code.addEventListener('focus', () => code.select());
    copy?.addEventListener('click', async () => {
        try {
            await navigator.clipboard.writeText(code.value);
        } catch {
            code.select();
            document.execCommand?.('copy');
        }
        status.textContent = copy.dataset.copied || '';
        setTimeout(() => { status.textContent = ''; }, 2500);
    });
    update();
})();
