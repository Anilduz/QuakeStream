// Notifications page: subscribe this browser to earthquake alerts (Web Push) and manage it.
const form = document.getElementById('push-form');
const text = JSON.parse(document.getElementById('push-text').textContent);
const status = form.querySelector('.push-status');
const btn = name => form.querySelector(`[data-action="${name}"]`);
const consent = form.elements.consent;
const minSelect = form.elements.min;
const provinceField = form.querySelector('.push-province');
const lang = form.dataset.lang;

const say = (msg, isError) => { status.textContent = msg || ''; status.classList.toggle('error', !!isError); };

const supported = 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
const ios = /iPad|iPhone|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
const standalone = window.matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;

let registration = null;
let subscription = null;

function region() { return form.elements.region.value; }
function picked() { return [...form.querySelectorAll('input[name=provinces]:checked')].map(i => i.value); }

function fillThresholds(keep) {
  const values = (region() === 'world' ? minSelect.dataset.world : minSelect.dataset.tr).split(',');
  const current = keep ?? minSelect.value;
  minSelect.replaceChildren(...values.map(v => new Option(`M${v}+`, v)));
  minSelect.value = values.includes(current) ? current : (region() === 'world' ? '6.0' : '4.0');
}

function syncForm() {
  provinceField.hidden = region() !== 'province';
  fillThresholds();
}

function render() {
  const on = !!subscription;
  btn('on').hidden = on;
  btn('save').hidden = !on;
  btn('test').hidden = !on;
  btn('off').hidden = !on;
  consent.closest('label').hidden = on;
  btn('on').disabled = !consent.checked;
}

async function post(path, body) {
  return fetch(`/api/push/${path}`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
}

function keyBytes(base64) {
  const s = (base64 + '='.repeat((4 - base64.length % 4) % 4)).replace(/-/g, '+').replace(/_/g, '/');
  return Uint8Array.from(atob(s), c => c.charCodeAt(0));
}

async function save(sub) {
  const json = sub.toJSON();
  const provinces = region() === 'province' ? picked() : [];
  const res = await post('subscribe', {
    endpoint: json.endpoint, keys: json.keys, region: region(), province: provinces[0] ?? null, provinces,
    minMagnitude: Number(minSelect.value), lang, consent: true,
  });
  if (res.status === 503) throw new Error('unavailable');
  if (!res.ok) throw new Error('error');
}

async function turnOn() {
  if (!consent.checked) { say(text.consent, true); return; }
  if (region() === 'province' && picked().length === 0) { say(text.provinces, true); return; }
  const permission = await Notification.requestPermission();
  if (permission !== 'granted') { say(text.denied, true); return; }
  const keyRes = await fetch('/api/push/key');
  if (!keyRes.ok) { say(text.unavailable, true); return; }
  const { publicKey } = await keyRes.json();
  subscription = await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: keyBytes(publicKey) });
  await save(subscription);
  say(text.on);
}

async function turnOff() {
  const endpoint = subscription?.endpoint;
  try { await subscription?.unsubscribe(); } catch { /* already gone */ }
  subscription = null;
  if (endpoint) await post('unsubscribe', { endpoint });
  consent.checked = false;
  say(text.off);
}

async function init() {
  if (ios && !standalone) form.querySelector('.push-ios').hidden = false;
  if (!supported) {
    say(text.unsupported, true);
    form.querySelectorAll('button, input, select').forEach(el => { el.disabled = true; });
    return;
  }

  registration = await navigator.serviceWorker.register('/sw.js');
  subscription = await registration.pushManager.getSubscription();
  if (subscription) {
    const res = await post('status', { endpoint: subscription.endpoint });
    const s = res.ok ? await res.json() : { subscribed: false };
    if (s.subscribed) {
      form.querySelector(`input[name=region][value="${s.region}"]`).checked = true;
      const chosen = s.provinces?.length ? s.provinces : (s.province ? [s.province] : []);
      form.querySelectorAll('input[name=provinces]').forEach(i => { i.checked = chosen.includes(i.value); });
      provinceField.hidden = s.region !== 'province';
      fillThresholds(Number(s.minMagnitude).toFixed(1));
    } else {
      // Subscribed in the browser but unknown to the server (deleted or failed): start over.
      try { await subscription.unsubscribe(); } catch { /* ignore */ }
      subscription = null;
    }
  }
  render();
}

form.addEventListener('change', e => {
  if (e.target.name === 'region') syncForm();
  render();
});

form.addEventListener('submit', async e => {
  e.preventDefault();
  try {
    if (subscription) {
      if (region() === 'province' && picked().length === 0) { say(text.provinces, true); return; }
      await save(subscription); say(text.saved);
    } else { await turnOn(); }
  } catch (err) {
    say(text[err.message] || text.error, true);
  }
  render();
});

btn('off').addEventListener('click', async () => {
  try { await turnOff(); } catch { say(text.error, true); }
  render();
});

btn('test').addEventListener('click', async () => {
  const res = await post('test', { endpoint: subscription.endpoint });
  say(res.ok ? text.test : res.status === 429 ? text.wait : text.error, !res.ok);
});

init().catch(() => say(text.error, true));
