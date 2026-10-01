// Graphic screen: a bank of constant-Q faders. The plot above shows what the bank actually
// does - overlapping bells sum, so the curve is not the line through the fader caps.
import * as F from './fmt.js';

const $ = id => document.getElementById(id);

let ctx = null;
let state = null;
let built = '';
let drag = null;

export function mount(c) {
  ctx = c;
  $('gReset').addEventListener('click', () => ctx.send({ type: 'graphicReset' }));
  $('gFromParam').addEventListener('click', () => ctx.send({ type: 'graphicFromParametric' }));

  const bank = $('bank');
  bank.addEventListener('pointerdown', e => {
    const fader = e.target.closest('.fader');
    if (!fader) return;
    ctx.send({ type: 'beginGesture' });
    drag = { index: +fader.dataset.index, id: e.pointerId, track: fader.querySelector('.track') };
    bank.setPointerCapture(e.pointerId);
    move(e);
    e.preventDefault();
  });
  bank.addEventListener('pointermove', e => { if (drag && e.pointerId === drag.id) move(e); });
  const end = e => {
    if (!drag || e.pointerId !== drag.id) return;
    ctx.flush();
    drag = null;
  };
  bank.addEventListener('pointerup', end);
  bank.addEventListener('pointercancel', end);
  bank.addEventListener('dblclick', e => {
    const fader = e.target.closest('.fader');
    if (fader) ctx.send({ type: 'setGraphicGain', index: +fader.dataset.index, gain: 0 });
  });
  bank.addEventListener('wheel', e => {
    const fader = e.target.closest('.fader');
    if (!fader || !state) return;
    e.preventDefault();
    const i = +fader.dataset.index;
    const step = e.shiftKey ? 0.1 : 0.5;
    const g = state.graphicGains[i] + (e.deltaY < 0 ? step : -step);
    ctx.send({ type: 'setGraphicGain', index: i, gain: +g.toFixed(1) });
  }, { passive: false });
}

function move(e) {
  const r = drag.track.getBoundingClientRect();
  const range = ctx.hello.graphicRange;
  const t = Math.max(0, Math.min(1, (e.clientY - r.top) / r.height));
  const gain = Math.round((range - t * 2 * range) * 10) / 10;
  ctx.sendLive('fader' + drag.index, { type: 'setGraphicGain', index: drag.index, gain, live: true });
}

export function render(s) {
  state = s;
  const res = s.graphicRes;
  $('resChips').replaceChildren(...Object.keys(ctx.hello.graphicLayouts).map(n =>
    F.el('button', { class: `chip ${+n === res ? 'on' : ''}`, onclick: () => ctx.send({ type: 'setGraphicResolution', n: +n }) },
      +n === 31 ? '31 ISO' : n)));
  $('gFromParam').disabled = s.bandCount === 0;

  const layout = ctx.hello.graphicLayouts[res];
  const bank = $('bank');
  if (built !== String(res)) {
    bank.replaceChildren(...layout.labels.map((label, i) => F.el('div', { class: 'fader', 'data-index': i, title: label + ' Hz' },
      F.el('div', { class: 'track' }, F.el('b'), F.el('i')),
      F.el('div', { class: 'fv' }, ''),
      F.el('div', { class: 'ff' }, label))));
    built = String(res);
  }
  const range = ctx.hello.graphicRange;
  bank.querySelectorAll('.fader').forEach((el, i) => {
    const g = s.graphicGains[i] ?? 0;
    el.querySelector('.track i').style.bottom = (50 + (g / range) * 50) + '%';
    el.querySelector('.fv').textContent = F.db(g);
    el.classList.toggle('zero', g === 0);
  });
}

export function layers(s) {
  const curves = [];
  if (s.bandCount > 0) curves.push({ data: s.parametric, color: '#AAB6CC', opacity: 0.45, dash: '3 3' });
  curves.push({ data: s.graphic, color: '#5C89FF', width: 1.5, opacity: 0.55 });
  curves.push({ data: s.composite, color: '#5C89FF', width: 2 });
  return { curves };
}
