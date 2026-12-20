// Cookie consent for Google Tag Manager (Consent Mode v2).
// Nothing from Google loads until the visitor accepts analytics; "Reject" is as easy as "Accept",
// and the choice can be changed at any time from the "Cookie settings" link.
(function () {
    'use strict';
    var KEY = 'qs-consent';
    var VERSION = 1;
    var meta = document.querySelector('meta[name="qs-gtm"]');
    var gtmId = meta && meta.content;
    var loaded = false;

    window.dataLayer = window.dataLayer || [];
    function gtag() { window.dataLayer.push(arguments); }
    gtag('consent', 'default', {
        ad_storage: 'denied', ad_user_data: 'denied', ad_personalization: 'denied',
        analytics_storage: 'denied', functionality_storage: 'granted', security_storage: 'granted',
        wait_for_update: 500
    });

    function read() {
        try {
            var v = JSON.parse(localStorage.getItem(KEY) || 'null');
            return v && v.v === VERSION ? v : null;
        } catch (e) { return null; }
    }

    function loadGtm() {
        if (loaded || !gtmId) return;
        loaded = true;
        window.dataLayer.push({ 'gtm.start': Date.now(), event: 'gtm.js' });
        var s = document.createElement('script');
        s.async = true;
        s.src = 'https://www.googletagmanager.com/gtm.js?id=' + encodeURIComponent(gtmId);
        document.head.appendChild(s);
    }

    function clearGoogleCookies() {
        var host = location.hostname, parts = host.split('.');
        var domains = ['', host, '.' + host];
        if (parts.length > 2) domains.push('.' + parts.slice(-2).join('.'));
        document.cookie.split(';').forEach(function (c) {
            var name = c.split('=')[0].trim();
            if (/^(_ga|_gid|_gat|_gcl)/.test(name)) {
                domains.forEach(function (d) {
                    document.cookie = name + '=; Max-Age=0; path=/' + (d ? '; domain=' + d : '');
                });
            }
        });
    }

    function apply(choice, fromUser) {
        var granted = !!(choice && choice.analytics);
        gtag('consent', 'update', { analytics_storage: granted ? 'granted' : 'denied' });
        if (granted) {
            loadGtm();
        } else if (fromUser && loaded) {
            // Already-loaded tags cannot be unloaded: drop their cookies and start clean.
            clearGoogleCookies();
            location.reload();
        } else {
            clearGoogleCookies();
        }
    }

    function save(analytics) {
        var choice = { v: VERSION, analytics: analytics, at: new Date().toISOString() };
        try { localStorage.setItem(KEY, JSON.stringify(choice)); } catch (e) { }
        hide();
        apply(choice, true);
    }

    function banner() { return document.getElementById('qs-consent'); }

    function show(withDetails) {
        var b = banner();
        if (!b) return;
        var current = read();
        var box = b.querySelector('[data-consent-analytics]');
        if (box) box.checked = !!(current && current.analytics);
        b.classList.toggle('show-details', !!withDetails);
        b.hidden = false;
    }

    function hide() {
        var b = banner();
        if (b) b.hidden = true;
    }

    document.addEventListener('click', function (e) {
        var t = e.target.closest && e.target.closest('[data-consent]');
        if (!t) return;
        var action = t.getAttribute('data-consent');
        if (action === 'open') { e.preventDefault(); show(true); }
        else if (action === 'accept') save(true);
        else if (action === 'reject') save(false);
        else if (action === 'details') banner().classList.add('show-details');
        else if (action === 'save') {
            var box = banner().querySelector('[data-consent-analytics]');
            save(!!(box && box.checked));
        }
    });

    if (!gtmId) return; // No tags configured: nothing to consent to, no banner.

    var choice = read();
    if (choice) apply(choice, false);
    else if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', function () { show(false); });
    else show(false);
})();
