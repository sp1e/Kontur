# Kontur — UI design handover

**For:** Claude Design
**From:** Simon Pettersson, with Claude
**Date:** 2026-09-05
**Authoritative source:** this file, in the Kontur repo at `docs/design/UI-HANDOVER.md`.
A copy sits in the handover folder for convenience; if the two disagree, the repo wins.

**Companion document:** `docs/superpowers/specs/2026-08-29-kontur-eq-design.md` — the
engineering spec. It defines what the app *does*. This file defines what it *looks and feels
like*. Read the spec's Sections 4.2 (band parameters), 4.4 (linear phase), 6 (the solver) and 7
(the two views) before designing; everything in Section 5 below assumes them.

---

## 1. What you are designing

Kontur is a desktop equaliser for Windows. It does two jobs with one engine:

- **Correction** — fix a headphone's frequency response against a measured target curve.
- **Production** — a parametric EQ good enough to mix and master through.

Its organising principle, and the thing the UI exists to serve: **an EQ should never lie about
what it is doing.** It shows the curve you asked for, the curve it actually achieved, and the
difference. Most of the hard design problems below are consequences of that promise.

**The user** is one person who knows audio: he reads a frequency-response plot fluently, knows
what Q means, and will be irritated by hand-holding. He uses this at a desk, headphones on,
often for hours, often at night. He is not a beginner and this is not a consumer product.

**The hardware** initially in view is the Sennheiser Momentum 5 Wireless over USB-C.

---

## 2. What to deliver

1. **The main window**, in its two view modes (parametric and graphic), at 1440x900 and at
   1920x1080. This is the bulk of the work.
2. **The correction panel** — measurement import, target selection, band-count solve, residual.
3. **A component sheet** — every control listed in Section 6 with all its states.
4. **The empty and error states** listed in Section 9. These are not an afterthought here; two
   of them carry the product's central promise.

Deliver as HTML/CSS. The app renders in WebView2, so what you build is close to what ships.

---

## 3. Hard technical constraints

| Constraint | What it means for you |
|---|---|
| Renders in WebView2 (Chromium), full-window, no browser chrome | Design for an app window, not a document. No page scroll on the main view. |
| The curve display is a `<canvas>`, redrawn at 60 fps | Anything inside the plot is drawn by code, not CSS. Specify it as geometry and colour, not as markup. |
| Everything outside the canvas is DOM | Normal HTML/CSS applies there. |
| Google Fonts is the only permitted external host | Everything else inline or `data:` URI. No CDN, no icon font, no image host. |
| Window is resizable, minimum 1280x800 | The canvas grows; the control furniture does not. |
| Dark-first | See Section 4.3. |

---

## 4. The design language

### 4.1 What carries over from Simon's artefact language, as law

These are not preferences. They come from `HANDOVER-designsprak-artefakter-html.md` and the
`bi-dashboard-design` gate, and they hold here without modification:

1. **Colour is never decoration.** Every colour carries meaning or is neutral. Nothing gets a hue
   to look livelier. This constraint does most of the work in Section 5.
2. **No hardcoded hex outside the token block.** Including inside canvas drawing code — read the
   tokens from CSS custom properties at draw time.
3. **No gradients, no glassmorphism, no drop shadows, no textures, no emoji.** Structure comes
   from hairline rules (`1px solid var(--rule)`), not from floating cards.
4. **`border-radius: 2px`.** Near-flat throughout.
5. **All numerics are IBM Plex Mono with `font-variant-numeric: tabular-nums`,** right-aligned in
   columns, consistent decimal places. A gain readout that jitters in width as it changes is a
   defect. This matters more here than in a report — these numbers update in real time.
6. **Labels name, they do not explain.** No em-dash subtitle after a heading.
7. **Two independently-scaled axes on one plot is a quality defect, not a setting.** See 5.4 —
   this is the rule most likely to be violated on the curve canvas.

### 4.2 What does NOT carry over

The artefact language is an *editorial report* aesthetic. Kontur is a dense real-time
application. Applying the report language wholesale would be wrong. Specifically:

- **Body text is not Source Serif 4 at 17px/1.62.** Kontur has almost no prose. See 4.4.
- **No `.wrap { max-width: 1340px }`.** The app fills the window.
- **The report component vocabulary does not apply** — `.answer`, `.call`, `.tw`, `.foot`,
  `details.ref`. Kontur needs faders, nodes, a canvas and a band list.
- **Section rhythm (`gap: 46px`) is far too loose.** See 4.5 for the app spacing scale.

### 4.3 Theme

**Dark is the design target.** The user works at night with headphones on; a bright interface
behind a frequency plot is hostile. Design dark first and design it well.

A light theme is not required for the first delivery. If you produce one, follow the three-state
pattern from the artefact handover (bare `:root` light, `@media (prefers-color-scheme: dark)`
guarded with `:root:not([data-theme="light"])`, and `:root[data-theme="dark"]`) and never give a
colour its only definition inside a media block.

Starting ground, from the artefact language's dark palette:

```
--ground     #0B1220      --ink      #E8EDF7      --rule         #25324B
--surface    #111A2B      --ink-2    #AAB6CC      --rule-strong  #3A4A69
--raised     #16223A      --ink-3    #78849B
```

Signal colours, mapped to roles rather than to objects:

```
--sig-eq        #5C89FF    the EQ curve — the thing the user controls
--sig-measured  #E08A55    the headphone's measured response — the problem
--sig-target    #5FBFA4    the target curve — the goal
```

Three signal hues is the budget. Section 5.3 explains why that is enough.

### 4.4 Typography

Same three families as the artefact language, with the proportions inverted:

| Family | Use in Kontur | Notes |
|---|---|---|
| **IBM Plex Mono** 400/500 | **All numerics.** Frequency, gain, Q, slope, dB, Hz, ms, latency, residual, preamp. Also filter-type codes and device names. | The dominant typeface here, unlike in a report. `tabular-nums` always. |
| **Jost** 400/500/600 | Labels, section headers, buttons, tab names, band type names, menus. | Uppercase with `letter-spacing: .12em` for small labels, as in the artefact language. |
| **Source Serif 4** 400/600 | The app's few real sentences only — empty states, the latency warning, provenance notes, the "no measurement" state. | Deliberate. It makes Kontur's handful of statements read as authored rather than system-generated. Never in a control, never in a table cell, never in a tooltip. |

Suggested app scale, tighter than the report scale: micro-label 10.5px · label 11.5px ·
control value 13px · readout 15px · primary readout 22px · the one prose block 15px/1.5.

### 4.5 Spacing

4 · 8 · 12 · 16 · 24 · 32. Control furniture is dense; the canvas gets the room.

---

## 5. The curve canvas — the hard problem

This is where the design is won or lost. Read this section twice.

### 5.1 What can appear in the plot

| Layer | What it is | When visible |
|---|---|---|
| Grid | Log frequency 20 Hz to 20 kHz, dB gain | Always |
| Analyser | Real-time spectrum, pre and/or post | Always, user-toggleable |
| **Composite EQ curve** | The sum of all bands. The primary object. | Always |
| Band ghosts | Each band's individual contribution | When more than one band is active |
| Selected band | The band currently being edited | On selection |
| Band nodes | Draggable handles, one per band, up to 20 | Always |
| Measurement | The headphone's measured response | Correction mode only |
| Target | The curve we are aiming for | Correction mode only |
| Residual | What the solve could not fix | Correction mode only, after a solve |
| Requested vs achieved | Two curves, when linear phase cannot deliver | Linear phase with a binding latency cap only |

**Ten layers, but never ten at once.** The last four are modal. Design **layer sets per mode**,
not one canvas that tries to hold everything. The worst realistic case is correction mode:
analyser fill + measurement + target + composite + residual, which is four lines and one fill.
That is inside a workable budget. If your design needs more than four simultaneous line
identities, the mode split is wrong, not the palette.

### 5.2 Band identity must not be carried by hue

Twenty bands cannot have twenty meaningful colours. Giving them twenty colours violates
"colour is never decoration" outright, and the rainbow that results is the visual signature of
amateur EQ software.

**Bands are identified by number and position, not by hue.** All band ghosts share the EQ hue at
low alpha; the selected band is raised by weight and opacity, not by changing colour. Each node
carries its index. If a band needs a semantic colour it is because of its *state* — bypassed,
soloed, dynamic, or undeliverable — never its identity.

### 5.3 Distinguishability

Every overlaid layer must be separable by **at least two channels**, never hue alone. Available
channels: hue, line weight, dash pattern, opacity, fill-versus-stroke, and label.

Proposed assignment. Change it if you have something better, but keep the two-channel rule:

| Layer | Hue | Second channel |
|---|---|---|
| Composite EQ | `--sig-eq` | Heaviest stroke, 2px |
| Band ghosts | `--sig-eq` | 1px, 35% opacity |
| Selected band ghost | `--sig-eq` | 1.5px, 100% opacity |
| Measurement | `--sig-measured` | 1.5px, solid |
| Target | `--sig-target` | 1.5px, dashed |
| Residual | `--sig-measured` | **Filled area around zero, not a line** |
| Analyser pre | `--ink-3` | Filled area, 20% opacity, behind everything |
| Analyser post | `--ink-2` | Stroke only, 1px |
| Requested but unachieved | `--sig-eq` | Dashed, 40% opacity |
| Achieved | `--sig-eq` | Solid, full |

Residual as a *filled band* rather than a line is deliberate: it distinguishes by form, reads
correctly as "how much error is left" at a glance, and frees a hue.

### 5.4 The axis rule

The plot carries two different quantities: **EQ gain in dB** (roughly plus/minus 30) and
**spectrum magnitude in dBFS** (roughly -100 to 0). Letting these auto-scale independently is
precisely the defect that once made a dashboard show actual above budget when actual was 6.2 %
below.

Requirements:

- The **gain axis is the primary axis**, labelled, on the left. It is the one the user
  manipulates.
- The analyser is mapped into that same vertical space by an **explicit, stated, fixed
  relationship** — not by auto-fitting to whatever happens to be playing.
- If the analyser gets its own axis it must be **labelled on the right and visibly secondary**,
  and its scale must not move on its own.
- Zoom changes the gain axis. The analyser follows it. Never the reverse.

### 5.5 Canvas legibility

- The grid must be readable but never compete with the curves. Octave lines stronger than
  intermediate ones; 0 dB stronger than the rest.
- Frequency labels at the ISO decades and octaves, in Plex Mono, in `--ink-3`.
- Nodes must be reliably grabbable — target roughly 20 px of hit area even if drawn smaller.
- Two overlapping nodes must remain individually selectable. Say how you solve this.

---

## 6. Component inventory

Every one of these needs all its states drawn.

### 6.1 Transport and status bar (top)

Device name · sample rate · bit depth · stream mode (exclusive / shared / loopback / offline) ·
current latency in ms · preamp in dB · global bypass · A/B compare · undo/redo · preset name.

The **latency readout is not decoration** — in linear-phase mode it is the number that tells the
user what their curve costs. Give it real weight.

States: streaming · stopped · device lost · exclusive mode refused · sample-rate mismatch.

### 6.2 View switch

Parametric and Graphic. Two tabs. Per the spec's Section 7.2, switching is **not** destructive —
the graphic view holds its own band set. If a switch would run a solve, the UI must say so and
show the fit error before committing. Design that confirmation.

### 6.3 Band strip

Full parameter set for the selected band: type · frequency · gain · Q · slope (cut types only) ·
channel routing (Stereo/L/R/M/S) · enable · bypass · solo · dynamic mode · drive.

Numeric fields must be **type-in-able as well as draggable**. A producer who wants exactly
1 000 Hz will type it.

**Solo needs to be visually unmistakable when active** — it changes what you are hearing, and
forgetting it is on is the classic EQ mistake.

### 6.4 Band list

Up to 20 rows: index · type glyph · frequency · gain · Q · enable · bypass · solo. Sortable by
frequency. Selecting a row selects the node, and the reverse.

Twenty rows of numbers is exactly where `tabular-nums` and consistent decimals earn their keep.

### 6.5 Graphic view

10 / 15 / 20 / 31 fixed ISO bands. Vertical faders, gain only. Centre detent at 0 dB. A visible
reset. Fader labels in Plex Mono.

### 6.6 Correction panel

Import measurement (drag-drop and file picker) · detected format · **provenance block** ·
target-curve selector · band budget 1 to 20 · solve · residual RMS and worst case with the
frequency at which it occurs · auto-preamp result · apply and discard.

The **provenance block is a first-class element, not fine print.** Source filename, import date,
detected format, point count, frequency span. The product's honesty promise lives here: the user
must always be able to see where a curve came from.

### 6.7 Meters

Input and output level, peak hold, clip indicator. Small, always visible, never the focus.

---

## 7. Layout

A recommendation, not a mandate. Improve on it if you can, but keep the priorities.

```
+--------------------------------------------------------------+
| status bar: device - rate - mode - latency - preamp - bypass |  ~48px
+--------------------------------------------------------------+
|                                                              |
|                      CURVE CANVAS                            |  55-60%
|                    (dominant, resizable)                     |  of height
|                                                              |
+--------------------------------------------------------------+
| [Parametric | Graphic]                          meters       |  ~36px
+------------------------------+-------------------------------+
| band strip                   | band list (scrolls)           |
| (selected band, full params) | up to 20 rows                 |  remainder
+------------------------------+-------------------------------+
```

The correction panel is a right rail or an overlay — your call, but it must be able to be open
**while the canvas is visible**, because its entire value is watching the residual change as the
band budget moves.

Priorities, in order: the canvas gets the space · the selected band's parameters are always
reachable without a click · latency and preamp are always visible · everything else may hide.

---

## 8. Interaction

| Action | Behaviour |
|---|---|
| Drag node | Vertical is gain, horizontal is frequency |
| Scroll on node | Q. `Alt`+scroll is fine adjustment |
| Double-click empty canvas | Add a band there |
| Double-click node | Reset that band's gain to 0 |
| Right-click node | Filter-type menu |
| Drag with `Shift` | Constrain to one axis |
| Click band-list row | Select, and highlight the node |
| Scroll on canvas | Zoom the dB axis |

Everything reachable by mouse must be reachable by keyboard. Arrow keys nudge the selected band;
`Tab` moves between bands.

---

## 9. States that carry the product's promise

Three of these are the product, not edge cases. Design them properly.

1. **No measurement imported.** The correction panel's resting state. It must read as *honest and
   waiting*, not broken or unfinished. There is no verified measurement for the Momentum 5 in any
   public database, so this is the state the user will actually see first. It should say what
   Kontur needs and where such a file comes from — and it must never offer a fabricated curve as
   a substitute. This is the one place a serif sentence earns its keep.
2. **Linear phase cannot deliver the requested curve.** Requested and achieved curves both drawn,
   the offending bands named, the latency it *would* cost stated, and the option to raise the cap
   or fall back to hybrid mode. This is the most important screen in the application. A competing
   product ships this case silently and wrong; Kontur's reason to exist is showing it.
3. **Solve leaves significant residual.** Not a green tick. The residual band drawn, the worst
   deviation and its frequency stated plainly, and the band budget right there to raise.

Also needed, less loaded: device disconnected · exclusive mode refused · unrecognised import
format · loopback bridge needs the default device changed.

---

## 10. Accessibility

- Contrast: `--ink` and `--ink-2` on `--ground` must clear WCAG AA. `--ink-3` is for
  non-essential labels only.
- **No information carried by hue alone** — see 5.3. This is a real constraint here, not a
  checkbox: the warm and calm pair used for measurement and target sits on a red/green-adjacent
  axis.
- Every control keyboard-reachable with a visible `:focus-visible` ring.
- `@media (prefers-reduced-motion: reduce)` honoured. The analyser is data, not motion, and stays.

---

## 11. Anti-patterns — do not do these

- **Rainbow bands.** Twenty hues for twenty bands. See 5.2.
- **Neon-on-black "audio plugin" styling.** Glow, bevels, brushed metal, skeuomorphic knobs. The
  artefact language forbids gradients and shadows and that holds here.
- **A big glowing analyser that outshines the curve.** The analyser is context; the curve is the
  subject.
- **Hiding latency or preamp** because the number is unflattering.
- **A green tick after a solve.** Show the residual.
- **Emoji, anywhere.**
- **Explanatory subtitles under headings.** Labels name.

---

## 12. Questions for you to answer in the design

These are genuinely open. I have views but no fixed answer, and they are design problems rather
than engineering ones:

1. **Overlapping nodes.** Two bands at nearly the same frequency produce two nodes on top of each
   other. How does the user select and drag the one they mean?
2. **Twenty nodes without clutter.** At the maximum band count, how do index labels stay readable
   without becoming visual noise?
3. **Correction panel placement.** Right rail, bottom drawer, or overlay? It must coexist with
   the canvas (Section 7).
4. **Graphic view at 31 bands.** Thirty-one faders at 1280 px wide is roughly 40 px per fader.
   Does that work, or must the layout change with band count?
5. **Dynamic-mode indication.** How does a band show it is moving in real time without making the
   canvas twitchy?
6. **The requested-versus-achieved state.** Two nearly identical curves that differ in a few
   places. How do you make the *difference* the thing the eye lands on, rather than the two
   curves?

---

## 13. Reference

- Engineering spec: `docs/superpowers/specs/2026-08-29-kontur-eq-design.md`
- Simon's HTML design language, in full: `HANDOVER-designsprak-artefakter-html.md` in the
  handover folder. Its Section 2 stylesheet is the token source. Take the dark palette and the
  three-font stack; leave the report components.
- Design gate that applies to this work: the `bi-dashboard-design` skill, Sections 1 and 5.
