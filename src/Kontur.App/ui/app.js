// Page entry: bar, tabs, meters, keyboard, drop target. Screens draw from the latest state.
import * as B from './bridge.js';
import * as F from './fmt.js';
import { createPlot } from './plot.js';
import * as parametric from './parametric.js';
import * as graphic from './graphic.js';
import * as correction from './correction.js';

const $ = id => document.getElementById(id);
const SCREENS = { parametric, graphic, correction };

const ctx = {
  plotSvg: $('plot'),
  plot: createPlot($('plot')),
  send: B.send,
  sendLive: B.sendLive,
  flush: B.flush,
  hello: null,
  ui: { screen: 'parametric', selected: 0, range: 30 },
};
let state = null;
let toastTimer = 0;

for (const s of Object.values(SCREENS)) s.mount(ctx);

// ---- inbound ----

B.on('hello', m => { ctx.hello = m; });

B.on('state', s => {
  state = s;
  if (!ctx.ui.screenChosen) ctx.ui.screen = s.screen;
  renderBar(s);
  renderScreen();
});

B.on('devices', m => {
  const sel = $('device');
  const current = state ? state.player.deviceId : '';
  sel.replaceChildren(F.el('option', { value: '' }, 'System default'),
    ...m.devices.map(d => F.el('option', { value: d.id, selected: d.id === current },
      d.name + (d.best ? ` · excl. ${d.best}` : ' · shared only'))));
});

B.on('meters', m => {
  meter('mIn', 'vIn', m.inDb);
  meter('mOut', 'vOut', m.outDb);
});

B.on('error', m => toast(m.message, true));
B.on('notice', m => toast(m.message, false));

// ---- rendering ----

function renderScreen() {
  if (!state || !ctx.hello) return;
  const name = ctx.ui.screen;
  document.querySelectorAll('.tab').forEach(t => t.classList.toggle('on', t.dataset.screen === name));
  document.querySelectorAll('[data-range]').forEach(c => c.classList.toggle('on', +c.dataset.range === ctx.ui.range));
  $('scr-parametric').classList.toggle('hidden', name !== 'parametric');
  $('scr-graphic').classList.toggle('hidden', name !== 'graphic');
  $('scr-correction').classList.toggle('hidden', name !== 'correction');
  $('plotwrap').classList.toggle('compact', name === 'graphic');

  const screen = SCREENS[name];
  screen.render(state);
  const layers = screen.layers(state);
  if (state.bypass) layers.notes = [{ text: 'BYPASSED — you are hearing the source unprocessed', color: '#E08A55' }];
  ctx.plot.draw(ctx.hello.grid, { ...layers, range: ctx.ui.range });
  renderLegend(name);
}

function renderLegend(name) {
  const key = (color, text, dash) => F.el('span', {}, F.el('i', { class: `key ${dash ? 'dash' : ''}`, style: `border-top-color:${color}` }), text);
  const items = {
    parametric: [key('#5C89FF', 'EQ curve (as heard)'), key('#5C89FF80', 'Single band'), key('#AAB6CC', 'Graphic bank', true)],
    graphic: [key('#5C89FF', 'EQ curve (as heard)'), key('#5C89FF90', 'Graphic bank alone'), key('#AAB6CC', 'Parametric', true)],
    correction: [key('#E08A55', 'Measured'), key('#5FBFA4', 'Target', true), key('#E8EDF7', 'Measured + EQ'), key('#5C89FF', 'EQ curve')],
  }[name];
  const sr = state.sampleRate ? `${(state.sampleRate / 1000).toFixed(1)} kHz` : '';
  $('legend').replaceChildren(...items, F.el('span', { class: 'right num' }, `curves computed by the engine at ${sr}`));
}

function renderBar(s) {
  const p = s.player;
  const playing = p.playing;
  $('link').textContent = playing ? `${(p.sampleRate / 1000).toFixed(1)} kHz · ${p.format} · ${p.file}` : 'not playing';
  $('mode').textContent = p.mode.toUpperCase();
  $('modeDot').className = 'dot ' + (p.mode === 'Exclusive' ? 'ok' : p.mode === 'Shared' ? 'warn' : '');
  $('buffer').textContent = playing ? `${p.bufferMs} ms` : '—';
  $('preamp').textContent = `${F.db(s.preamp)} dB`;
  const clip = s.peak != null && s.peak > 0.05;
  $('peak').textContent = clip ? `${F.db(s.peak)} dB · clips` : `${F.db(s.peak)} dB`;
  $('peak').style.color = clip ? '#E08A55' : '';
  $('preampStat').title = `Drag or scroll to change. Double-click for ${F.db(s.suggestedPreamp)} dB, the value that keeps the peak at 0 dB.`;
  $('play').textContent = playing ? 'Stop' : 'Play';
  $('play').classList.toggle('on', playing);
  $('loop').classList.toggle('on', p.loop);
  $('undo').disabled = !s.canUndo;
  $('redo').disabled = !s.canRedo;
  $('ab').textContent = `A / B · ${s.slot}`;
  $('bypass').classList.toggle('warn', s.bypass);
  const sel = $('device');
  if (document.activeElement !== sel) sel.value = p.deviceId || '';
  if (!playing) { meter('mIn', 'vIn', null); meter('mOut', 'vOut', null); }
}

function meter(barId, valId, dbfs) {
  const pct = dbfs == null ? 0 : Math.max(0, Math.min(100, (dbfs + 60) / 60 * 100));
  const bar = $(barId);
  bar.style.width = pct + '%';
  bar.classList.toggle('hot', dbfs != null && dbfs > -1);
  $(valId).textContent = dbfs == null || dbfs <= -120 ? '—' : dbfs.toFixed(1);
}

function toast(text, error) {
  const t = $('toast');
  t.textContent = text;
  t.className = 'toast show' + (error ? ' err' : '');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { t.className = 'toast' + (error ? ' err' : ''); }, error ? 6000 : 3500);
}

// ---- bar controls ----

function setScreen(name) {
  ctx.ui.screen = name;
  ctx.ui.screenChosen = true;
  B.send({ type: 'setScreen', name });
  renderScreen();
}

document.querySelectorAll('.tab').forEach(t => t.addEventListener('click', () => setScreen(t.dataset.screen)));
document.querySelectorAll('[data-range]').forEach(c => c.addEventListener('click', () => {
  ctx.ui.range = +c.dataset.range;
  renderScreen();
}));

$('open').addEventListener('click', () => B.send({ type: 'openAudio' }));
$('play').addEventListener('click', () => B.send({ type: state && state.player.playing ? 'stop' : 'play' }));
$('loop').addEventListener('click', () => B.send({ type: 'setLoop', on: !(state && state.player.loop) }));
$('undo').addEventListener('click', () => B.send({ type: 'undo' }));
$('redo').addEventListener('click', () => B.send({ type: 'redo' }));
$('ab').addEventListener('click', () => B.send({ type: 'switchSlot' }));
$('bypass').addEventListener('click', () => B.send({ type: 'setBypass', on: !(state && state.bypass) }));
$('device').addEventListener('change', e => B.send({ type: 'setDevice', id: e.target.value }));

// Preamp: drag vertically, scroll, double-click for the clip-safe value.
(() => {
  const el = $('preampStat');
  let drag = null;
  el.addEventListener('pointerdown', e => {
    if (!state) return;
    B.send({ type: 'beginGesture' });
    drag = { y: e.clientY, start: state.preamp, id: e.pointerId };
    el.setPointerCapture(e.pointerId);
  });
  el.addEventListener('pointermove', e => {
    if (!drag || e.pointerId !== drag.id) return;
    const db = Math.round((drag.start + (drag.y - e.clientY) * 0.1) * 10) / 10;
    B.sendLive('preamp', { type: 'setPreamp', db, live: true });
  });
  el.addEventListener('pointerup', () => { B.flush(); drag = null; });
  el.addEventListener('dblclick', () => B.send({ type: 'autoPreamp' }));
  el.addEventListener('wheel', e => {
    if (!state) return;
    e.preventDefault();
    const step = e.shiftKey ? 0.1 : 0.5;
    B.send({ type: 'setPreamp', db: Math.round((state.preamp + (e.deltaY < 0 ? step : -step)) * 10) / 10 });
  }, { passive: false });
})();

// ---- keyboard ----

document.addEventListener('keydown', e => {
  const typing = ['INPUT', 'SELECT', 'TEXTAREA'].includes(document.activeElement.tagName);
  const mod = e.ctrlKey || e.metaKey;
  if (mod && e.key.toLowerCase() === 'z') { e.preventDefault(); B.send({ type: e.shiftKey ? 'redo' : 'undo' }); return; }
  if (mod && e.key.toLowerCase() === 'y') { e.preventDefault(); B.send({ type: 'redo' }); return; }
  if (typing) return;
  if (e.key === ' ') { e.preventDefault(); $('play').click(); }
  else if (e.key === 'b' || e.key === 'B') $('bypass').click();
  else if (e.key === '1') setScreen('parametric');
  else if (e.key === '2') setScreen('graphic');
  else if (e.key === '3') setScreen('correction');
  else if ((e.key === 'Delete' || e.key === 'Backspace') && ctx.ui.screen === 'parametric') parametric.deleteSelected();
});

// ---- drop target ----

let dragDepth = 0;
document.addEventListener('dragenter', e => { e.preventDefault(); dragDepth++; document.body.classList.add('dropping'); });
document.addEventListener('dragleave', () => { if (--dragDepth <= 0) { dragDepth = 0; document.body.classList.remove('dropping'); } });
document.addEventListener('dragover', e => e.preventDefault());
document.addEventListener('drop', e => {
  e.preventDefault();
  dragDepth = 0;
  document.body.classList.remove('dropping');
  B.sendFiles(e.dataTransfer.files);
});

new ResizeObserver(() => renderScreen()).observe($('plotwrap'));

// Outside the Kontur host there is no engine, and the page will not invent curves to fill in.
if (!B.hosted) toast('This page needs the Kontur engine. Start Kontur.exe.', true);
B.send({ type: 'ready' });
