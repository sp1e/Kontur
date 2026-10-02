// Correction screen: measured response, target, and what measured + EQ becomes. With no
// measurement it says so plainly - Kontur never shows a headphone curve it was not given.
import * as F from './fmt.js';

const $ = id => document.getElementById(id);

let ctx = null;

export function mount(c) {
  ctx = c;
}

export function render(s) {
  const panel = $('scr-correction');
  panel.replaceChildren(...(s.measurement ? withMeasurement(s) : empty(s)));
}

function empty(s) {
  const drop = F.el('button', { class: 'drop', onclick: () => ctx.send({ type: 'importMeasurement' }) },
    F.el('div', { class: 'lbl' }, 'Drop a measurement'),
    F.el('div', { class: 'num', style: 'font-size:11px;color:#78849B' }, 'or browse…'));
  return [
    F.el('div', { class: 'lbl', style: 'padding-bottom:8px;border-bottom:1px solid #25324B' }, 'Correction'),
    drop,
    F.el('p', { class: 'prose' },
      'Kontur corrects against a measured response, and no verified measurement of the Momentum 5 Wireless exists in any public database yet.'),
    F.el('p', { class: 'prose', style: 'font-size:13.5px;color:#78849B' },
      'A consensus that it sounds warm is not a measurement, so there is nothing here to load. Drop a file in when you have one. An AutoEq ParametricEQ.txt for another headphone can be loaded as a preset on the Parametric screen.'),
    F.el('div', {},
      F.el('div', { class: 'lbl', style: 'margin-bottom:8px' }, 'Formats read'),
      F.el('div', { class: 'fmt' },
        fmtRow('AutoEq CSV', 'auto-detected'),
        fmtRow('REW export', 'auto-detected'),
        fmtRow('Generic 2-column', 'Hz, dB'),
        fmtRow('Semicolon, decimal comma', 'accepted'))),
    targetSection(s),
  ];
}

function withMeasurement(s) {
  const m = s.measurement;
  const prov = F.el('div', { class: 'prov' },
    pv('File', m.file), pv('Format', m.format), pv('Modified', m.imported), pv('Points', String(m.points)),
    pv('Span', `${F.hz(m.minHz)} – ${F.hz(m.maxHz)}`), pv('SHA-256', m.hash));
  const actions = F.el('div', { class: 'row' },
    F.el('button', { class: 'chip', onclick: () => ctx.send({ type: 'importMeasurement' }) }, 'Replace…'),
    F.el('button', { class: 'chip', onclick: () => ctx.send({ type: 'clearMeasurement' }) }, 'Remove'));

  const res = F.el('div', { class: 'res' },
    stat('RMS error', F.q(m.rms), ' dB'),
    stat('Worst', F.db(m.worst), ' dB'),
    stat('At', m.worstHz != null ? F.hz(m.worstHz) : '—', ''),
    stat('EQ peak', F.db(s.peak), ' dB'));

  return [
    F.el('div', { class: 'sec' }, F.el('div', { class: 'lbl' }, 'Measurement'), prov, actions),
    targetSection(s),
    F.el('div', { class: 'sec' }, F.el('div', { class: 'lbl' }, 'Residual, 20 Hz – 10 kHz'), res,
      F.el('p', { class: 'prose', style: 'font-size:12.5px;color:#78849B' },
        'Measured + EQ against the target, aligned over 300 Hz – 3 kHz. Above 10 kHz a measurement moves with seating more than any EQ should chase.')),
    F.el('div', { class: 'sec' }, F.el('div', { class: 'lbl' }, 'Bands'), fitRow(),
      F.el('p', { class: 'prose', style: 'font-size:12.5px' },
        `${s.bandCount} parametric band${s.bandCount === 1 ? '' : 's'} active. Fitting replaces them in one undo step, sets the preamp so nothing clips, and leaves the top octave alone – above 8 kHz a measurement is mostly the coupler. Edit the result on the Parametric screen; this plot follows.`)),
  ];
}

function fitRow() {
  const n = ctx.ui.fitBands ?? 8;
  const input = F.el('input', { class: 'tiltin num', value: String(n), title: 'Bands to fit, 1 to 20' });
  input.addEventListener('change', () => {
    const v = Math.round(parseFloat(input.value));
    ctx.ui.fitBands = isFinite(v) ? Math.max(1, Math.min(20, v)) : 8;
    input.value = String(ctx.ui.fitBands);
  });
  return F.el('div', { class: 'row' },
    F.el('button', { class: 'chip on', onclick: () => ctx.send({ type: 'autoFit', n: ctx.ui.fitBands ?? 8 }) }, 'Fit bands'),
    input,
    F.el('span', { class: 'num', style: 'font-size:11px;color:#78849B' }, 'bands; from 3 the first and last are shelves'));
}

function targetSection(s) {
  const t = s.target;
  const chips = F.el('div', { class: 'row' },
    chip('Flat', t.kind === 'Flat', () => ctx.send({ type: 'setTarget', kind: 'Flat' })),
    chip('Tilt', t.kind === 'Tilt', () => ctx.send({ type: 'setTarget', kind: 'Tilt', tilt: t.kind === 'Tilt' ? t.tilt : -0.8 })),
    chip(t.kind === 'Imported' ? t.file : 'Import…', t.kind === 'Imported', () => ctx.send({ type: 'importTarget' })));
  const children = [F.el('div', { class: 'lbl' }, 'Target'), chips];
  if (t.kind === 'Tilt') {
    const input = F.el('input', { class: 'tiltin num', value: t.tilt.toFixed(2) });
    input.addEventListener('change', () => {
      const v = parseFloat(input.value.replace(',', '.'));
      if (isFinite(v)) ctx.send({ type: 'setTarget', kind: 'Tilt', tilt: v });
    });
    children.push(F.el('div', { class: 'row' }, F.el('span', { class: 'lbl' }, 'dB / octave'), input,
      F.el('span', { class: 'num', style: 'font-size:11px;color:#78849B' }, 'through 0 dB at 1 kHz')));
  }
  return F.el('div', { class: 'sec' }, ...children);
}

export function layers(s) {
  const curves = [{ data: s.target.curve, color: '#5FBFA4', width: 1.5, dash: '5 4' }];
  const fills = [];
  if (s.measurement) {
    curves.push({ data: s.measurement.raw, color: '#E08A55', width: 1.5, opacity: 0.55 });
    curves.push({ data: s.measurement.predicted, color: '#E8EDF7', width: 1.5 });
    fills.push({ a: s.measurement.predicted, b: s.target.curve, color: '#E08A55', opacity: 0.18 });
  }
  curves.push({ data: s.composite, color: '#5C89FF', width: 2 });
  return { curves, fills };
}

function pv(k, v) {
  return F.el('div', {}, F.el('span', { class: 'pk' }, k), F.el('span', { class: 'pv', title: v }, v));
}

function stat(k, v, u) {
  return F.el('div', {}, F.el('div', { class: 'k' }, k), F.el('div', { class: 'v' }, v, F.el('span', { class: 'u' }, u)));
}

function fmtRow(a, b) {
  return F.el('div', {}, F.el('span', { class: 'a' }, a), F.el('span', { class: 'b' }, b));
}

function chip(text, on, onclick) {
  return F.el('button', { class: `chip ${on ? 'on' : ''}`, onclick }, text);
}
