'use strict';
const $ = (id) => document.getElementById(id);
const post = (url) => fetch(url, { method: 'POST', body: '', headers: { 'X-BetterRemote': '1' } });

let state = null;
let artKey;
let timer = 0;
let seeking = false;
const dragging = { vol: false, appVol: false };

function fmt(s) {
  s = Math.max(0, Math.floor(s || 0));
  return Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0');
}

async function poll() {
  clearTimeout(timer);
  if (document.hidden) return;
  try {
    const r = await fetch('/api/state', { cache: 'no-store' });
    if (r.status === 401) return show('pair');
    if (!r.ok) throw new Error(r.status);
    state = await r.json();
    $('offline').hidden = true;
    show('player');
    render();
  } catch (e) {
    $('offline').hidden = false;
  }
  timer = setTimeout(poll, 1000);
}

function show(view) {
  $('player').hidden = view !== 'player';
  $('pair').hidden = view !== 'pair';
}

function render() {
  const s = state;
  const has = s.hasMedia;
  document.body.classList.toggle('playing', has && s.playing);
  $('source').textContent = has ? s.app : '';
  $('title').textContent = has ? (s.title || 'Unbekannter Titel') : 'Gerade läuft nichts';
  $('artist').textContent = has ? [s.artist, s.album].filter(Boolean).join(' – ') : 'Starte die Wiedergabe am PC.';
  $('toggle').setAttribute('aria-label', has && s.playing ? 'Pause' : 'Wiedergabe');
  $('toggle').disabled = !has || !s.canToggle;
  $('prev').disabled = !has || !s.canPrev;
  $('next').disabled = !has || !s.canNext;

  $('timeline').classList.toggle('inactive', !has || !s.dur);
  $('seek').disabled = !has || !s.canSeek;
  if (!seeking) {
    $('seek').max = Math.max(1, Math.round(s.dur || 0));
    $('seek').value = Math.round(s.pos || 0);
    $('pos').textContent = fmt(s.pos);
  }
  $('dur').textContent = fmt(s.dur);
  fill($('seek'));

  const key = has ? s.art : null;
  if (key !== artKey) {
    artKey = key;
    const url = key ? '/api/art?k=' + encodeURIComponent(key) : '';
    $('art').hidden = !key;
    $('artPlaceholder').hidden = !!key;
    if (key) $('art').src = url;
    $('glow').style.backgroundImage = key ? 'url("' + url + '")' : '';
  }

  setVol('vol', s.vol);
  $('appRow').hidden = s.appVol == null;
  setVol('appVol', s.appVol);
}

function setVol(id, v) {
  if (dragging[id] || v == null) return;
  $(id).value = Math.round(v * 100);
  fill($(id));
}

// iOS Safari has no styled range track fill; paint it with a CSS variable.
function fill(el) {
  const max = Number(el.max) || 1;
  el.style.setProperty('--p', (100 * Number(el.value) / max) + '%');
}

async function command(action, value) {
  try {
    await post('/api/cmd?a=' + action + (value != null ? '&v=' + value : ''));
  } catch (e) { /* the next poll shows the real state */ }
  setTimeout(poll, 200);
}

$('toggle').addEventListener('click', () => {
  if (state) { state.playing = !state.playing; render(); }
  command('toggle');
});
$('prev').addEventListener('click', () => command('prev'));
$('next').addEventListener('click', () => command('next'));

$('seek').addEventListener('input', (e) => {
  seeking = true;
  $('pos').textContent = fmt(e.target.value);
  fill(e.target);
});
$('seek').addEventListener('change', (e) => {
  seeking = false;
  command('seek', e.target.value);
});

for (const [id, target] of [['vol', 'sys'], ['appVol', 'app']]) {
  let last = 0;
  const send = (el) => post('/api/vol?t=' + target + '&v=' + (el.value / 100)).catch(() => {});
  $(id).addEventListener('input', (e) => {
    dragging[id] = true;
    fill(e.target);
    const now = Date.now();
    if (now - last > 120) { last = now; send(e.target); }
  });
  $(id).addEventListener('change', (e) => {
    send(e.target).then(() => { dragging[id] = false; });
  });
}

$('pairForm').addEventListener('submit', async (e) => {
  e.preventDefault();
  $('pairError').textContent = '';
  const code = $('code').value.replace(/\D/g, '');
  try {
    const r = await post('/api/pair?code=' + encodeURIComponent(code));
    if (r.status === 204) { $('code').value = ''; return poll(); }
    $('pairError').textContent = 'Code falsch oder abgelaufen. Am PC einen neuen Code holen.';
  } catch (err) {
    $('pairError').textContent = 'PC nicht erreichbar.';
  }
});

document.addEventListener('visibilitychange', () => { if (!document.hidden) poll(); });
poll();
