// Admin panel: drag and drop order for menus and cards, and click-to-sort table columns.
// Lists are containers with data-order="name"; their children carry data-key and a server-rendered
// style="order:N". "Sırala" in the top bar switches reorder mode on: each item gets a handle that can be
// dragged (mouse or touch) or moved with the arrow keys. The new order is posted to /cms/sira.
(function () {
    'use strict';

    var live;

    function say(text) {
        if (!live) {
            live = document.createElement('p');
            live.className = 'sr-only';
            live.setAttribute('role', 'status');
            document.body.appendChild(live);
        }
        live.textContent = text;
    }

    function items(list) {
        return Array.prototype.filter.call(list.children, function (c) { return c.hasAttribute('data-key'); });
    }

    // Put the DOM in the order the page shows, so dragging and keyboard moves start from what is visible.
    function normalise(list) {
        items(list)
            .map(function (el, i) { return { el: el, o: parseInt(el.style.order, 10) || 0, i: i }; })
            .sort(function (a, b) { return a.o - b.o || a.i - b.i; })
            .forEach(function (x) { list.appendChild(x.el); });
        renumber(list);
    }

    function renumber(list) {
        items(list).forEach(function (el, i) { el.style.order = i; });
    }

    function save(list) {
        var token = document.querySelector('input[name="__RequestVerificationToken"]');
        var body = new URLSearchParams();
        body.append('list', list.getAttribute('data-order'));
        items(list).forEach(function (el) { body.append('keys', el.getAttribute('data-key')); });
        if (token) body.append('__RequestVerificationToken', token.value);
        fetch('/cms/sira', { method: 'POST', body: body, credentials: 'same-origin' })
            .then(function (r) { say(r.ok ? 'Sıralama kaydedildi.' : 'Sıralama kaydedilemedi.'); })
            .catch(function () { say('Sıralama kaydedilemedi.'); });
    }

    function label(el) {
        var h = el.querySelector('h2, span:first-child, b');
        return ((h || el).textContent || '').trim().slice(0, 60);
    }

    function addHandles(root) {
        root.querySelectorAll('[data-order]').forEach(function (list) {
            // Enhanced navigation can keep these elements but drop the handles: check each item.
            normalise(list);
            items(list).forEach(function (el) {
                if (el.firstElementChild && el.firstElementChild.classList.contains('adm-handle')) return;
                var h = document.createElement('button');
                h.type = 'button';
                h.className = 'adm-handle';
                h.setAttribute('aria-label', 'Taşı: ' + label(el) + ' (ok tuşlarıyla)');
                h.title = 'Sürükleyerek taşı';
                h.textContent = '⠿';
                el.insertBefore(h, el.firstChild);
            });
        });
    }

    function reordering() {
        return document.documentElement.classList.contains('adm-reordering');
    }

    function setMode(on) {
        document.documentElement.classList.toggle('adm-reordering', on);
        document.querySelectorAll('[data-reorder-toggle]').forEach(function (b) {
            b.setAttribute('aria-pressed', on ? 'true' : 'false');
            b.textContent = on ? '✓ Bitti' : '↕ Sırala';
        });
        if (on) say('Sıralama modu açık. Tutamaçları sürükleyin ya da ok tuşlarıyla taşıyın.');
    }

    document.addEventListener('click', function (e) {
        var t = e.target.closest && e.target.closest('[data-reorder-toggle]');
        if (t) {
            setMode(!reordering());
            return;
        }

        // While reordering, items are not links: a tap should not navigate away.
        if (reordering() && e.target.closest && e.target.closest('[data-order] > [data-key]')) {
            e.preventDefault();
        }
    }, true);

    // Keyboard: arrows on a handle move its item.
    document.addEventListener('keydown', function (e) {
        var h = e.target.closest && e.target.closest('.adm-handle');
        if (!h) return;
        var el = h.parentElement, list = el.parentElement;
        var back = e.key === 'ArrowUp' || e.key === 'ArrowLeft';
        var fwd = e.key === 'ArrowDown' || e.key === 'ArrowRight';
        if (!back && !fwd) return;
        e.preventDefault();
        var all = items(list), i = all.indexOf(el);
        var j = back ? i - 1 : i + 1;
        if (j < 0 || j >= all.length) return;
        list.insertBefore(el, back ? all[j] : all[j].nextSibling);
        renumber(list);
        h.focus();
        say(label(el) + ': ' + (j + 1) + '. sıra');
        save(list);
    });

    // Pointer drag (mouse, pen and touch).
    var drag = null;

    document.addEventListener('pointerdown', function (e) {
        var h = e.target.closest && e.target.closest('.adm-handle');
        if (!h || !reordering()) return;
        var el = h.parentElement;
        drag = { el: el, list: el.parentElement, id: e.pointerId, moved: false };
        h.setPointerCapture(e.pointerId);
        el.classList.add('adm-dragging');
        e.preventDefault();
    });

    document.addEventListener('pointermove', function (e) {
        if (!drag || e.pointerId !== drag.id) return;
        var under = document.elementFromPoint(e.clientX, e.clientY);
        var target = under && under.closest && under.closest('[data-key]');
        while (target && target.parentElement !== drag.list) {
            target = target.parentElement && target.parentElement.closest('[data-key]');
        }
        if (!target || target === drag.el) return;
        var r = target.getBoundingClientRect();
        // Before the middle of the target (in reading order) goes in front of it, otherwise after it.
        var before = e.clientY < r.top + r.height / 2 && (e.clientY < r.top + r.height / 4 || e.clientX < r.left + r.width / 2);
        drag.list.insertBefore(drag.el, before ? target : target.nextSibling);
        renumber(drag.list);
        drag.moved = true;
    });

    function end(e) {
        if (!drag || e.pointerId !== drag.id) return;
        drag.el.classList.remove('adm-dragging');
        if (drag.moved) {
            say(label(drag.el) + ' taşındı.');
            save(drag.list);
        }
        drag = null;
    }

    document.addEventListener('pointerup', end);
    document.addEventListener('pointercancel', end);

    // Tables: click a column header to sort its rows; click again to reverse.
    function key(td) {
        var given = td.getAttribute('data-sort');
        if (given !== null && given !== '' && !isNaN(Number(given))) return Number(given);
        var time = td.querySelector('time[datetime]');
        if (time) return time.getAttribute('datetime');
        var text = (td.textContent || '').trim();
        var d = /^(\d{2})\.(\d{2})\.(\d{4})(?:\s+(\d{2}):(\d{2})(?::(\d{2}))?)?/.exec(text);
        if (d) return d[3] + d[2] + d[1] + (d[4] || '00') + (d[5] || '00') + (d[6] || '00');
        var n = text.replace(/\s/g, '').replace(',', '.');
        if (/^-?\d+(\.\d+)?$/.test(n)) return parseFloat(n);
        return text;
    }

    function compare(a, b) {
        if (typeof a === 'number' && typeof b === 'number') return a - b;
        return String(a).localeCompare(String(b), 'tr', { numeric: true, sensitivity: 'base' });
    }

    function sortable(root) {
        root.querySelectorAll('table.adm-table').forEach(function (table) {
            if (!table.tHead || !table.tBodies[0] || table.tHead.querySelector('.adm-sort')) return;
            Array.prototype.forEach.call(table.tHead.rows[0].cells, function (th, col) {
                if (!th.textContent.trim()) return;
                var b = document.createElement('button');
                b.type = 'button';
                b.className = 'adm-sort';
                while (th.firstChild) b.appendChild(th.firstChild);
                th.appendChild(b);
                b.addEventListener('click', function () {
                    var asc = th.getAttribute('aria-sort') !== 'ascending';
                    Array.prototype.forEach.call(th.parentElement.cells, function (c) { c.removeAttribute('aria-sort'); });
                    th.setAttribute('aria-sort', asc ? 'ascending' : 'descending');
                    var body = table.tBodies[0];
                    Array.prototype.slice.call(body.rows)
                        .filter(function (r) { return r.cells.length > col; })
                        .map(function (r, i) { return { r: r, k: key(r.cells[col]), i: i }; })
                        .sort(function (x, y) { return (asc ? 1 : -1) * compare(x.k, y.k) || x.i - y.i; })
                        .forEach(function (x) { body.appendChild(x.r); });
                });
            });
        });
    }

    function init() {
        addHandles(document);
        sortable(document);
        setMode(reordering());
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
    window.addEventListener('load', function () {
        if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', init);
    });
})();
