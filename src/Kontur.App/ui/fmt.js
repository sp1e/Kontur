// Display formatting only. Nothing here computes a response.

export function hz(f) {
  if (f == null || !isFinite(f)) return '—';
  if (f >= 1000) return (f / 1000).toFixed(f >= 10000 ? 1 : 2) + ' kHz';
  return f.toFixed(f < 100 ? 1 : 0) + ' Hz';
}

export function hzShort(f) {
  if (f >= 1000) return +(f / 1000).toFixed(2) + 'k';
  return String(+f.toFixed(1));
}

export function db(v, digits = 1) {
  if (v == null || !isFinite(v)) return '—';
  const s = v.toFixed(digits);
  return (v > 0 && s !== (0).toFixed(digits) ? '+' : '') + s;
}

export function q(v) {
  return v == null ? '—' : v.toFixed(v < 10 ? 2 : 1);
}

export const TYPES = ['Bell', 'LowShelf', 'HighShelf', 'LowCut', 'HighCut', 'Notch', 'BandPass', 'Tilt', 'AllPass'];
export const TYPE_LABEL = {
  Bell: 'Bell', LowShelf: 'Low shelf', HighShelf: 'High shelf', LowCut: 'Low cut', HighCut: 'High cut',
  Notch: 'Notch', BandPass: 'Band pass', Tilt: 'Tilt', AllPass: 'All pass',
};
export const ROUTINGS = ['Stereo', 'Left', 'Right', 'Mid', 'Side'];
export const SLOPES = [6, 12, 18, 24, 36, 48, 72, 96];

/** Types whose gain does nothing: dragging them vertically must not pretend otherwise. */
export function hasGain(type) {
  return type === 'Bell' || type === 'LowShelf' || type === 'HighShelf' || type === 'Tilt';
}

export function hasSlope(type) {
  return type === 'LowCut' || type === 'HighCut';
}

export function hasQ(type) {
  return !hasSlope(type) && type !== 'Tilt';
}

export function el(tag, attrs = {}, ...children) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs)) {
    if (k === 'class') e.className = v;
    else if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
    else if (v === true) e.setAttribute(k, '');
    else if (v !== false && v != null) e.setAttribute(k, v);
  }
  for (const c of children) {
    if (c == null) continue;
    e.append(c instanceof Node ? c : document.createTextNode(String(c)));
  }
  return e;
}
