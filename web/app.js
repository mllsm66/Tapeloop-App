'use strict';
const $ = (id) => document.getElementById(id);
const post = (url) => fetch(url, { method: 'POST', body: '', headers: { 'X-Tapeloop': '1' } });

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
  const silence = $('silence');
  if (document.hidden && silence.paused) return; // keep polling only for the lock screen
  try {
    const r = await fetch('/api/state', { cache: 'no-store' });
    if (r.status === 401) return show('pair');
    if (!r.ok) throw new Error(r.status);
    state = await r.json();
    $('offline').hidden = true;
    show('player');
    render();
    syncLockScreen();
  } catch (e) {
    $('offline').hidden = false;
  }
  timer = setTimeout(poll, document.hidden ? 2000 : 1000);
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

// ---- Settings sheet ----
const store = {
  get: (k) => { try { return localStorage.getItem(k); } catch (e) { return null; } },
  set: (k, v) => { try { localStorage.setItem(k, v); } catch (e) { /* private mode */ } },
};
let lockOn = store.get('tapeloop.lockscreen') === '1';
$('lockscreen').checked = lockOn;

function openSettings() {
  $('pcName').textContent = (state && state.pc) || '–';
  $('backdrop').hidden = false;
  $('settings').hidden = false;
  requestAnimationFrame(() => { document.body.classList.add('sheet-open'); });
}
function closeSettings() {
  document.body.classList.remove('sheet-open');
  $('settings').style.transform = '';
  setTimeout(() => { $('settings').hidden = true; $('backdrop').hidden = true; }, 350);
}
$('openSettings').addEventListener('click', openSettings);
$('closeSettings').addEventListener('click', closeSettings);
$('backdrop').addEventListener('click', closeSettings);

// Swipe the sheet down to close it.
let dragY = null;
$('sheetHandle').addEventListener('touchstart', (e) => { dragY = e.touches[0].clientY; }, { passive: true });
$('sheetHandle').addEventListener('touchmove', (e) => {
  if (dragY == null) return;
  const dy = Math.max(0, e.touches[0].clientY - dragY);
  $('settings').style.transition = 'none';
  $('settings').style.transform = 'translateY(' + dy + 'px)';
}, { passive: true });
$('sheetHandle').addEventListener('touchend', (e) => {
  if (dragY == null) return;
  const dy = e.changedTouches[0].clientY - dragY;
  dragY = null;
  $('settings').style.transition = '';
  if (dy > 90) closeSettings(); else $('settings').style.transform = '';
});

$('lockscreen').addEventListener('change', (e) => {
  lockOn = e.target.checked;
  store.set('tapeloop.lockscreen', lockOn ? '1' : '0');
  lastMeta = '';
  if (lockOn) {
    $('silence').play().catch(() => { // must start inside a tap
      lockOn = false;
      e.target.checked = false;
      store.set('tapeloop.lockscreen', '0');
      alert('Die Sperrbildschirm-Steuerung konnte nicht gestartet werden.');
    });
  }
  syncLockScreen();
});

$('unpair').addEventListener('click', async () => {
  if (!confirm('Vom PC entkoppeln? Zum erneuten Koppeln brauchst du einen neuen Code vom PC.')) return;
  try { await post('/api/unpair'); } catch (e) { /* cookie is cleared server-side; show pairing anyway */ }
  closeSettings();
  $('silence').pause();
  show('pair');
});

// ---- Lock screen / Control Center via Media Session ----
// iOS shows these controls only while the page plays audio, hence the silent loop.
let lastMeta = '';
function syncLockScreen() {
  if (!('mediaSession' in navigator)) return;
  const a = $('silence');
  const s = state;
  if (!lockOn || !s || !s.hasMedia) {
    if (!a.paused) a.pause();
    navigator.mediaSession.metadata = null;
    lastMeta = '';
    return;
  }
  const meta = [s.title, s.artist, s.album, s.art].join('|');
  if (meta !== lastMeta) {
    lastMeta = meta;
    const artwork = s.art
      ? [{ src: location.origin + '/api/art?k=' + encodeURIComponent(s.art), sizes: '600x600', type: 'image/jpeg' }]
      : [{ src: location.origin + '/icon-512.png', sizes: '512x512', type: 'image/png' }];
    navigator.mediaSession.metadata = new MediaMetadata({ title: s.title || 'Tapeloop', artist: s.artist || '', album: s.album || '', artwork });
  }
  navigator.mediaSession.playbackState = s.playing ? 'playing' : 'paused';
  if (s.playing && a.paused) a.play().catch(() => {});
  if (!s.playing && !a.paused) a.pause();
  try {
    if (s.dur > 0) navigator.mediaSession.setPositionState({ duration: s.dur, position: Math.min(s.pos || 0, s.dur), playbackRate: 1 });
  } catch (e) { /* not supported */ }
}

if ('mediaSession' in navigator) {
  const ms = navigator.mediaSession;
  const set = (action, fn) => { try { ms.setActionHandler(action, fn); } catch (e) { /* unsupported action */ } };
  set('play', () => { if (state && !state.playing) command('toggle'); $('silence').play().catch(() => {}); });
  set('pause', () => { if (state && state.playing) command('toggle'); $('silence').pause(); });
  set('nexttrack', () => command('next'));
  set('previoustrack', () => command('prev'));
  set('seekto', (d) => command('seek', Math.round(d.seekTime)));
}

// Audio can only start after a tap: resume the silent loop on the first touch.
document.addEventListener('pointerdown', () => {
  if (lockOn && state && state.playing && $('silence').paused) $('silence').play().catch(() => {});
});

// ---- No scrolling, no zooming ----
for (const ev of ['gesturestart', 'gesturechange', 'gestureend']) {
  document.addEventListener(ev, (e) => e.preventDefault(), { passive: false });
}
document.addEventListener('touchmove', (e) => {
  const range = e.target.closest && e.target.closest('input[type="range"], #sheetHandle');
  if (e.touches.length > 1 || !range) e.preventDefault();
}, { passive: false });

document.addEventListener('visibilitychange', () => { if (!document.hidden) poll(); });
poll();
