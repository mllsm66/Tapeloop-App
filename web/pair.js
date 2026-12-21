'use strict';
const $ = (id) => document.getElementById(id);
let tick = 0;

async function load() {
  clearInterval(tick);
  const r = await fetch('/api/pairinfo', { cache: 'no-store' });
  if (!r.ok) return;
  const info = await r.json();
  $('warn').hidden = info.lan;
  $('publicNet').hidden = info.publicNet !== true;
  $('url').textContent = info.url;
  const qr = qrcode(0, 'M');
  qr.addData(info.url);
  qr.make();
  $('qr').src = qr.createDataURL(6, 4);
  $('pin').textContent = info.code.slice(0, 3) + ' ' + info.code.slice(3);
  $('devices').textContent = info.devices === 1 ? '1 iPhone gekoppelt' : info.devices + ' iPhones gekoppelt';
  let left = info.seconds;
  const show = () => {
    $('expires').textContent = left > 0 ? 'Gültig noch ' + Math.floor(left / 60) + ':' + String(left % 60).padStart(2, '0') : 'Abgelaufen';
    $('pin').classList.toggle('expired', left <= 0);
    left--;
  };
  show();
  tick = setInterval(show, 1000);
}

$('renew').addEventListener('click', load);
load();
