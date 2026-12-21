// Notifications page: sign up for e-mail alerts (double opt-in; the server mails a confirmation link).
const form = document.getElementById('email-form');
const text = JSON.parse(document.getElementById('email-text').textContent);
const status = form.querySelector('.push-status');
const consent = form.elements.emailConsent;
const submit = form.querySelector('button[type=submit]');
const minSelect = form.elements.min;
const picker = form.querySelector('.email-provinces');
const lang = form.dataset.lang;
const maxProvinces = 20;

const say = (msg, isError) => { status.textContent = msg || ''; status.classList.toggle('error', !!isError); };
const region = () => form.elements.region.value;
const picked = () => [...form.querySelectorAll('input[name=provinces]:checked')].map(i => i.value);

function sync() {
  picker.hidden = region() !== 'province';
  const values = (region() === 'world' ? minSelect.dataset.world : minSelect.dataset.tr).split(',');
  const current = minSelect.value;
  minSelect.replaceChildren(...values.map(v => new Option(`M${v}+`, v)));
  minSelect.value = values.includes(current) ? current : (region() === 'world' ? '6.0' : '4.0');
}

form.addEventListener('change', e => {
  if (e.target.name === 'region') sync();
  submit.disabled = !consent.checked;
});

form.addEventListener('submit', async e => {
  e.preventDefault();
  if (!consent.checked) { say(text.consent, true); return; }
  if (!form.elements.email.checkValidity()) { say(text.invalid, true); return; }
  const provinces = region() === 'province' ? picked() : [];
  if (region() === 'province' && provinces.length === 0) { say(text.provinces, true); return; }
  if (provinces.length > maxProvinces) { say(text.many, true); return; }
  submit.disabled = true;
  try {
    const res = await fetch('/api/alerts/email/subscribe', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email: form.elements.email.value.trim(), region: region(), provinces, minMagnitude: Number(minSelect.value), lang, consent: true }),
    });
    if (res.ok) {
      say(text.sent);
      form.elements.email.value = '';
      consent.checked = false;
    } else {
      const key = res.status === 429 ? 'wait' : res.status === 503 ? 'unavailable' : res.status === 400 ? 'invalid' : 'error';
      say(text[key], true);
    }
  } catch {
    say(text.error, true);
  }
  submit.disabled = !consent.checked;
});
