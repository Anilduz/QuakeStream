// Light / dark theme. The choice ("system", "light" or "dark") is kept in this browser only.
// An inline snippet in <head> applies it before the first paint; this file handles the switch.
(function () {
    'use strict';
    var KEY = 'qs-theme';
    var media = window.matchMedia('(prefers-color-scheme: dark)');

    function choice() {
        try { return localStorage.getItem(KEY) || 'system'; } catch (e) { return 'system'; }
    }

    function apply(c) {
        var root = document.documentElement;
        var dark = c === 'dark' || (c === 'system' && media.matches);
        root.setAttribute('data-theme', dark ? 'dark' : 'light');
        root.setAttribute('data-theme-choice', c);
        var label = { system: 'Tema: sistem', light: 'Tema: açık', dark: 'Tema: koyu' };
        var labelEn = { system: 'Theme: system', light: 'Theme: light', dark: 'Theme: dark' };
        var en = root.lang === 'en';
        document.querySelectorAll('[data-theme-toggle]').forEach(function (b) {
            b.setAttribute('aria-label', (en ? labelEn : label)[c]);
            b.title = (en ? labelEn : label)[c];
        });
        document.dispatchEvent(new CustomEvent('qs-theme', { detail: { dark: dark } }));
    }

    document.addEventListener('click', function (e) {
        var t = e.target.closest && e.target.closest('[data-theme-toggle]');
        if (!t) return;
        var next = { system: 'light', light: 'dark', dark: 'system' }[choice()];
        try { localStorage.setItem(KEY, next); } catch (err) { }
        apply(next);
    });

    media.addEventListener('change', function () { if (choice() === 'system') apply('system'); });
    apply(choice());
    // Blazor enhanced navigation replaces the page body: label the new buttons too.
    document.addEventListener('DOMContentLoaded', function () { apply(choice()); });
    window.addEventListener('load', function () {
        if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', function () { apply(choice()); });
    });
})();
