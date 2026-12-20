// QuakeStream service worker: shows earthquake alerts sent with Web Push, even when the site is closed.
// Also makes the site installable as an app; only a small offline page is cached, live data never is.
const CACHE = 'qs-offline-v1';

self.addEventListener('install', event => {
  event.waitUntil(caches.open(CACHE).then(c => c.add(new Request('/offline.html', { cache: 'reload' }))).then(() => self.skipWaiting()));
});

self.addEventListener('activate', event => event.waitUntil((async () => {
  for (const key of await caches.keys()) if (key !== CACHE) await caches.delete(key);
  await self.clients.claim();
})()));

// Page loads go to the network as usual; only when that fails is the offline page shown.
self.addEventListener('fetch', event => {
  const req = event.request;
  if (req.mode !== 'navigate' || req.method !== 'GET' || new URL(req.url).pathname.startsWith('/cms')) return;
  event.respondWith(fetch(req).catch(async () => (await caches.match('/offline.html')) || Response.error()));
});

self.addEventListener('push', event => {
  let data = {};
  try { data = event.data ? event.data.json() : {}; } catch { data = { title: 'QuakeStream', body: event.data?.text() }; }
  event.waitUntil(self.registration.showNotification(data.title || 'QuakeStream', {
    body: data.body || '',
    tag: data.tag,
    icon: '/icons/icon-192.png',
    badge: '/icons/badge-96.png',
    data: { url: data.url || '/' },
  }));
});

self.addEventListener('notificationclick', event => {
  event.notification.close();
  const url = new URL(event.notification.data?.url || '/', self.location.origin).href;
  event.waitUntil((async () => {
    const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
    const open = windows.find(w => w.url === url);
    if (open) return open.focus();
    return self.clients.openWindow(url);
  })());
});
