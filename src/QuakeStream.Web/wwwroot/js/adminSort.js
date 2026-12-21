// Admin panel: click a table column header to sort its rows; click again to reverse.
(function () {
    'use strict';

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
        sortable(document);
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
    window.addEventListener('load', function () {
        if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', init);
    });
})();
