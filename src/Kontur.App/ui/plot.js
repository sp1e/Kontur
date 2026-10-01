// The frequency plot. It maps (frequency, dB) pairs the engine computed onto pixels and back;
// it never evaluates a filter. 20 Hz - 20 kHz on a log axis.

const F_LO = 20;
const F_HI = 20000;
const LOG_SPAN = Math.log(F_HI / F_LO);
const PAD_B = 22;
const C = {
  rule: '#25324B', ruleStrong: '#3A4A69', ink3: '#78849B', ground: '#0B1220',
};
const X_MAJOR = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000];
const X_MINOR = [30, 40, 60, 70, 80, 90, 300, 400, 600, 700, 800, 900, 3000, 4000, 6000, 7000, 8000, 9000];

export function createPlot(svg) {
  let W = 0;
  let H = 0;
  let range = 30;

  const fToX = f => (Math.log(f / F_LO) / LOG_SPAN) * W;
  const xToF = x => F_LO * Math.exp((Math.max(0, Math.min(W, x)) / W) * LOG_SPAN);
  const dbToY = d => (H / 2) - (d / range) * (H / 2);
  const yToDb = y => ((H / 2) - Math.max(0, Math.min(H, y))) / (H / 2) * range;

  function measure() {
    const r = svg.getBoundingClientRect();
    W = Math.max(100, r.width);
    H = Math.max(80, r.height - PAD_B);
    svg.setAttribute('viewBox', `0 0 ${W} ${H + PAD_B}`);
  }

  function axes() {
    let s = `<rect class="plot-bg" x="0" y="0" width="${W}" height="${H}"/>`;
    for (const f of X_MINOR) s += vline(fToX(f), 0.3);
    for (const f of X_MAJOR) {
      const x = fToX(f);
      s += vline(x, 0.9);
      const label = f >= 1000 ? f / 1000 + 'k' : String(f);
      const anchor = f === F_LO ? 'start' : f === F_HI ? 'end' : 'middle';
      s += `<text x="${x.toFixed(1)}" y="${H + 16}" fill="${C.ink3}" font-size="10" font-family="IBM Plex Mono,monospace" text-anchor="${anchor}">${label}</text>`;
    }
    const step = range > 12 ? 10 : 3;
    for (let d = -range; d <= range; d += step) {
      const y = dbToY(d);
      const zero = d === 0;
      s += `<line x1="0" y1="${y.toFixed(1)}" x2="${W}" y2="${y.toFixed(1)}" stroke="${zero ? C.ruleStrong : C.rule}" stroke-width="1" opacity="${zero ? 1 : 0.6}"/>`;
      if (d > -range) {
        s += `<text x="6" y="${(y - 4).toFixed(1)}" fill="${C.ink3}" font-size="9.5" font-family="IBM Plex Mono,monospace">${d > 0 ? '+' : ''}${d}</text>`;
      }
    }
    return s;
  }

  function vline(x, opacity) {
    return `<line x1="${x.toFixed(1)}" y1="0" x2="${x.toFixed(1)}" y2="${H}" stroke="${C.rule}" stroke-width="1" opacity="${opacity}"/>`;
  }

  /** Path through the grid, broken wherever the data is null (no measurement there). */
  function path(grid, data) {
    let d = '';
    let pen = false;
    for (let i = 0; i < grid.length; i++) {
      const v = data[i];
      if (v == null) { pen = false; continue; }
      const x = fToX(grid[i]).toFixed(1);
      const y = dbToY(Math.max(-range * 1.2, Math.min(range * 1.2, v))).toFixed(1);
      d += (pen ? 'L' : 'M') + x + ' ' + y;
      pen = true;
    }
    return d;
  }

  /** Filled area between two curves, for residuals and shortfalls. */
  function band(grid, a, b) {
    let s = '';
    let run = [];
    const flushRun = () => {
      if (run.length > 1) {
        const top = run.map(i => `${fToX(grid[i]).toFixed(1)} ${dbToY(a[i]).toFixed(1)}`);
        const bot = run.slice().reverse().map(i => `${fToX(grid[i]).toFixed(1)} ${dbToY(b[i]).toFixed(1)}`);
        s += 'M' + top.join('L') + 'L' + bot.join('L') + 'Z';
      }
      run = [];
    };
    for (let i = 0; i < grid.length; i++) {
      if (a[i] == null || b[i] == null) flushRun();
      else run.push(i);
    }
    flushRun();
    return s;
  }

  function draw(grid, layers) {
    measure();
    range = layers.range || 30;
    let s = axes();
    for (const f of layers.fills || []) {
      s += `<path d="${band(grid, f.a, f.b)}" fill="${f.color}" opacity="${f.opacity ?? 0.16}"/>`;
    }
    for (const c of layers.curves || []) {
      if (!c.data) continue;
      const dash = c.dash ? ` stroke-dasharray="${c.dash}"` : '';
      s += `<path d="${path(grid, c.data)}" fill="none" stroke="${c.color}" stroke-width="${c.width ?? 1}" opacity="${c.opacity ?? 1}" stroke-linejoin="round"${dash}/>`;
    }
    for (const n of layers.nodes || []) {
      const x = fToX(n.freq).toFixed(1);
      const y = dbToY(Math.max(-range, Math.min(range, n.db))).toFixed(1);
      const sel = n.selected;
      const color = n.dim ? C.ink3 : '#5C89FF';
      s += `<g class="node" data-index="${n.index}">`
        + `<circle cx="${x}" cy="${y}" r="13" fill="transparent"/>`
        + `<circle cx="${x}" cy="${y}" r="${sel ? 7 : 5.5}" fill="${sel ? color : C.ground}" stroke="${color}" stroke-width="${sel ? 2 : 1.5}"/>`
        + `<text x="${x}" y="${(+y + 3.2).toFixed(1)}" text-anchor="middle" font-size="8.5" font-family="IBM Plex Mono,monospace" font-weight="500" fill="${sel ? '#06101F' : color}" pointer-events="none">${n.index + 1}</text>`
        + `</g>`;
    }
    for (const t of layers.notes || []) {
      s += `<text x="${(W - 6).toFixed(1)}" y="${t.y ?? 14}" fill="${t.color ?? C.ink3}" font-size="10" font-family="IBM Plex Mono,monospace" text-anchor="end">${t.text}</text>`;
    }
    svg.innerHTML = s;
  }

  return { draw, fToX, xToF, dbToY, yToDb, get range() { return range; } };
}
