// Parametric screen: draggable nodes on the plot, the selected band's strip, the band table.
import * as F from './fmt.js';

const $ = id => document.getElementById(id);

let ctx = null;
let state = null;
let drag = null;
let wheelTimer = 0;

export function mount(c) {
  ctx = c;
  const svg = ctx.plotSvg;

  svg.addEventListener('pointerdown', e => {
    if (!active()) return;
    const node = e.target.closest('.node');
    if (!node) return;
    const index = +node.dataset.index;
    select(index);
    ctx.send({ type: 'beginGesture' });
    drag = { index, id: e.pointerId, fine: e.shiftKey };
    svg.setPointerCapture(e.pointerId);
    e.preventDefault();
  });

  svg.addEventListener('pointermove', e => {
    if (!drag || e.pointerId !== drag.id || !state) return;
    const b = state.bands[drag.index];
    if (!b) return;
    const p = point(e);
    const band = { freq: +ctx.plot.xToF(p.x).toFixed(2) };
    if (F.hasGain(b.type)) band.gain = +ctx.plot.yToDb(p.y).toFixed(2);
    ctx.sendLive('band' + drag.index, { type: 'setBand', index: drag.index, band, live: true });
  });

  const end = e => {
    if (!drag || e.pointerId !== drag.id) return;
    ctx.flush();
    drag = null;
  };
  svg.addEventListener('pointerup', end);
  svg.addEventListener('pointercancel', end);

  svg.addEventListener('dblclick', e => {
    if (!active() || !state) return;
    if (e.target.closest('.node')) {
      const i = +e.target.closest('.node').dataset.index;
      const b = state.bands[i];
      if (b && F.hasGain(b.type)) ctx.send({ type: 'setBand', index: i, band: { gain: 0 } });
      return;
    }
    const p = point(e);
    ctx.ui.selected = state.bandCount;
    ctx.send({ type: 'addBand', freq: +ctx.plot.xToF(p.x).toFixed(1), gain: +ctx.plot.yToDb(p.y).toFixed(1) });
  });

  // Scroll on the plot changes the selected band's Q (or slope, for cuts).
  svg.addEventListener('wheel', e => {
    if (!active() || !state) return;
    const node = e.target.closest('.node');
    const i = node ? +node.dataset.index : ctx.ui.selected;
    const b = state.bands[i];
    if (!b) return;
    e.preventDefault();
    if (!wheelTimer) ctx.send({ type: 'beginGesture' });
    clearTimeout(wheelTimer);
    wheelTimer = setTimeout(() => { wheelTimer = 0; }, 450);
    const up = e.deltaY < 0;
    if (F.hasSlope(b.type)) {
      const k = F.SLOPES.indexOf(b.slope);
      const next = F.SLOPES[Math.max(0, Math.min(F.SLOPES.length - 1, k + (up ? 1 : -1)))];
      ctx.sendLive('band' + i, { type: 'setBand', index: i, band: { slope: next }, live: true });
    } else {
      const factor = e.shiftKey ? 1.02 : 1.1;
      const q = up ? b.q * factor : b.q / factor;
      ctx.sendLive('band' + i, { type: 'setBand', index: i, band: { q: +q.toFixed(3) }, live: true });
    }
  }, { passive: false });

  $('addBand').addEventListener('click', () => {
    if (state) ctx.ui.selected = state.bandCount;
    ctx.send({ type: 'addBand' });
  });
  $('loadPreset').addEventListener('click', () => ctx.send({ type: 'importPreset' }));
  $('exportPreset').addEventListener('click', () => ctx.send({ type: 'exportPreset' }));
  $('resetParam').addEventListener('click', () => ctx.send({ type: 'resetParametric' }));
}

function active() {
  return ctx.ui.screen === 'parametric';
}

function point(e) {
  const r = ctx.plotSvg.getBoundingClientRect();
  return { x: e.clientX - r.left, y: e.clientY - r.top };
}

function select(i) {
  ctx.ui.selected = i;
  if (state) render(state);
}

export function deleteSelected() {
  if (!state || ctx.ui.selected >= state.bandCount) return;
  ctx.send({ type: 'removeBand', index: ctx.ui.selected });
  ctx.ui.selected = Math.max(0, ctx.ui.selected - 1);
}

export function render(s) {
  state = s;
  if (ctx.ui.selected >= s.bandCount) ctx.ui.selected = Math.max(0, s.bandCount - 1);
  renderTable(s);
  renderStrip(s);
}

export function layers(s) {
  const curves = s.bands.map((b, i) => ({
    data: b.curve, color: '#5C89FF', width: i === ctx.ui.selected ? 1.5 : 1,
    opacity: !b.enabled || b.bypassed ? 0.12 : i === ctx.ui.selected ? 0.9 : 0.32,
  }));
  if (s.graphic.some(v => v !== 0)) curves.push({ data: s.graphic, color: '#AAB6CC', opacity: 0.45, dash: '3 3' });
  curves.push({ data: s.composite, color: '#5C89FF', width: 2 });
  const nodes = s.bands.map((b, i) => ({
    index: i, freq: b.freq, db: F.hasGain(b.type) ? b.gain : 0,
    selected: i === ctx.ui.selected, dim: !b.enabled || b.bypassed,
  }));
  return { curves, nodes };
}

function renderTable(s) {
  $('bandCount').textContent = `${s.bandCount} of ${ctx.hello.maxBands} bands`;
  $('noBands').classList.toggle('hidden', s.bandCount > 0);
  $('addBand').disabled = s.bandCount >= ctx.hello.maxBands;
  const rows = s.bands.map((b, i) => {
    const off = !b.enabled || b.bypassed;
    const tr = F.el('tr', { class: i === ctx.ui.selected ? 'on' : off ? 'off' : '', onclick: () => select(i) },
      F.el('td', {}, String(i + 1)),
      F.el('td', {}, F.TYPE_LABEL[b.type] + (b.soloed ? ' · solo' : '')),
      F.el('td', {}, F.hz(b.freq)),
      F.el('td', {}, F.hasGain(b.type) ? F.db(b.gain) + ' dB' : '—'),
      F.el('td', {}, F.hasQ(b.type) ? F.q(b.q) : '—'),
      F.el('td', {}, F.hasSlope(b.type) ? b.slope + ' dB/oct' : '—'),
      F.el('td', {}, b.routing.toUpperCase()));
    return tr;
  });
  $('bandRows').replaceChildren(...rows);
}

function renderStrip(s) {
  const strip = $('strip');
  const i = ctx.ui.selected;
  const b = s.bands[i];
  if (!b) {
    strip.replaceChildren(F.el('div', { class: 'striphead' }, F.el('b', {}, 'No band selected')),
      F.el('p', { class: 'prose' }, 'Kontur starts flat. Add a band, load an AutoEq or Equalizer APO preset, or import a measurement on the Correction screen.'));
    return;
  }

  const set = (band, live = false) => ctx.send({ type: 'setBand', index: i, band, live });

  const head = F.el('div', { class: 'striphead' }, F.el('b', {}, `Band ${i + 1}`),
    F.el('span', { class: 'lbl' }, `of ${s.bandCount} · ${ctx.hello.maxBands} max`));

  const typeSel = select_(F.TYPES.map(t => [t, F.TYPE_LABEL[t]]), b.type, v => set({ type: v }));
  const row1 = F.el('div', { class: 'fields' },
    fld('Type', typeSel),
    fld('Frequency', numInput(b.freq, 'Hz', v => set({ freq: v }), parseHz, x => x.toFixed(x < 100 ? 2 : 1))),
    fld('Gain', numInput(b.gain, 'dB', v => set({ gain: v }), parseNum, x => x.toFixed(1), !F.hasGain(b.type))),
    fld('Q', numInput(b.q, '', v => set({ q: v }), parseNum, x => x.toFixed(2), !F.hasQ(b.type))));

  const slopeSel = select_(F.SLOPES.map(v => [String(v), v + ' dB/oct']), String(b.slope), v => set({ slope: +v }), !F.hasSlope(b.type));
  const routeSel = select_(F.ROUTINGS.map(r => [r, r]), b.routing, v => set({ routing: v }));
  const row2 = F.el('div', { class: 'fields three' },
    fld('Slope', slopeSel), fld('Routing', routeSel),
    fld('Response at f', F.el('div', { class: 'val num' }, F.db(b.curve[nearest(s.grid ?? ctx.hello.grid, b.freq)]), F.el('span', { class: 'u' }, 'dB'))));

  const chips = F.el('div', { class: 'row' },
    chip(b.enabled ? 'On' : 'Off', b.enabled, () => set({ enabled: !b.enabled })),
    chip('Bypass', b.bypassed, () => set({ bypassed: !b.bypassed })),
    chip('Solo', b.soloed, () => set({ soloed: !b.soloed }), 'solo'),
    F.el('span', { class: 'spacer' }),
    F.el('button', { class: 'chip', onclick: deleteSelected, title: 'Delete band (Del)' }, 'Remove'));

  const hint = F.el('p', { class: 'prose', style: 'font-size:12.5px;color:#78849B' },
    'Drag a node to move it, scroll for Q (Shift for fine), double-click a node to zero its gain, double-click the plot to add a band.');

  strip.replaceChildren(head, row1, row2, chips, hint);
}

function nearest(grid, f) {
  let best = 0;
  for (let k = 1; k < grid.length; k++) if (Math.abs(Math.log(grid[k] / f)) < Math.abs(Math.log(grid[best] / f))) best = k;
  return best;
}

function fld(k, control) {
  return F.el('div', { class: 'fld' }, F.el('div', { class: 'k' }, k), control);
}

function chip(text, on, onclick, extra = '') {
  return F.el('button', { class: `chip ${on ? 'on' : ''} ${on && extra ? extra : ''}`, onclick }, text);
}

function select_(options, value, onchange, disabled = false) {
  const s = F.el('select', { disabled, onchange: e => onchange(e.target.value) },
    ...options.map(([v, label]) => F.el('option', { value: v, selected: v === value }, label)));
  return s;
}

function numInput(value, unit, commit, parse, show, disabled = false) {
  const input = F.el('input', { class: 'num', value: show(value), disabled, spellcheck: 'false' });
  const done = () => {
    const v = parse(input.value);
    if (v == null) input.value = show(value);
    else commit(v);
  };
  input.addEventListener('change', done);
  input.addEventListener('keydown', e => {
    if (e.key === 'Enter') { e.preventDefault(); input.blur(); }
    if (e.key === 'Escape') { input.value = show(value); input.blur(); }
  });
  return F.el('div', { class: 'val' }, input, unit ? F.el('span', { class: 'u' }, unit) : null);
}

function parseNum(text) {
  const v = parseFloat(String(text).replace(',', '.'));
  return isFinite(v) ? v : null;
}

/** "1k", "1.5 kHz", "250" - the ways people type a frequency. */
function parseHz(text) {
  const t = String(text).trim().toLowerCase().replace(',', '.').replace(/\s+/g, '');
  const m = t.match(/^([0-9]*\.?[0-9]+)(k|khz|hz)?$/);
  if (!m) return null;
  const v = parseFloat(m[1]) * (m[2] === 'k' || m[2] === 'khz' ? 1000 : 1);
  return isFinite(v) ? v : null;
}
