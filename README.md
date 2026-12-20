# Kontur

A parametric equaliser for Windows with one rule: never lie about what the filter delivers. Kontur plots curves from the
same filter code that processes the sound, names the format your device receives, and shows the error that remains after a
headphone correction.

I build it for two uses: correcting headphones against a measured target, with the Sennheiser Momentum 5 Wireless as the
first pair, and mixing. It is work in progress. There is no installer or release yet, so you build it yourself.

## Contents

- [What it does](#what-it-does)
- [The three screens](#the-three-screens)
- [Mouse and keyboard](#mouse-and-keyboard)
- [Files it reads and writes](#files-it-reads-and-writes)
- [Build and run](#build-and-run)
- [Tests](#tests)
- [Process a WAV file without the app](#process-a-wav-file-without-the-app)
- [How it works](#how-it-works)
- [Project layout](#project-layout)
- [Status](#status)
- [Documentation](#documentation)
- [Licence and third-party parts](#licence-and-third-party-parts)

## What it does

- **Parametric EQ with 1 to 20 bands.** Nine filter types: bell, low shelf, high shelf, low cut, high cut, notch,
  band-pass, tilt and all-pass. Cuts have Butterworth slopes from 6 to 96 dB per octave.
- **Routing per band.** Send a band to stereo, left, right, mid or side, and solo it.
- **Graphic EQ** with 10, 15, 20 or 31 faders and a range of ±12 dB.
- **Headphone correction.** Import a measurement, choose a target and let Kontur fit the number of bands you ask for. You
  see the remaining error as a curve, as an RMS value and as the worst deviation.
- **Playback through WASAPI.** Kontur asks for exclusive mode first. If the device refuses, it plays in shared mode and
  says so in the status bar.
- **Automatic preamp** that keeps the curve's peak at or below 0 dB.
- **Click-free changes.** Frequency, gain and Q glide over 20 ms, and bypass crossfades over 5 ms.
- **A/B slots, undo and redo.** One drag is one undo step. Your session is saved and comes back at the next start.

## The three screens

**Parametric.** Drag nodes on a log-frequency plot or type exact values in the band table. Faint curves show each band
behind the combined one.

**Graphic.** A second set of bands on fixed centres. **Move parametric curve here** fits the faders to your parametric
curve.

**Correction.** Drop a measurement on the window. Kontur aligns it to the target between 300 Hz and 3 kHz and reports the
residual from 20 Hz to 10 kHz. Targets are flat, tilted or a file of your own. **Fit bands** calculates the bands and
sets the preamp. The fit tapers off between 8 and 16 kHz, where headphone measurements become unreliable.

The correction screen stays empty until you import a measurement. I have not found a verified public measurement of the
Momentum 5, and Kontur ships none.

## Mouse and keyboard

| Action | Result |
|---|---|
| Double-click empty space in the plot | Add a band there |
| Drag a node | Change frequency and gain |
| Scroll in the plot | Change Q, or the slope of a cut |
| `Shift` + scroll | Change in smaller steps (Q, faders and preamp) |
| Double-click a node or fader | Set its gain to 0 dB |
| Double-click the preamp | Calculate the preamp automatically |
| `Delete` or `Backspace` | Remove the selected band |
| `Space` | Play or stop |
| `B` | Bypass |
| `1`, `2`, `3` | Parametric, Graphic, Correction |
| `Ctrl` + `Z` | Undo |
| `Ctrl` + `Y` or `Ctrl` + `Shift` + `Z` | Redo |

## Files it reads and writes

| Kind | Formats |
|---|---|
| Audio | WAV, FLAC, MP3, AIFF, M4A |
| Measurements and targets | AutoEq CSV, REW export, generic two-column text, semicolon files with decimal comma |
| Presets, import and export | Equalizer APO and AutoEq `ParametricEQ.txt` |

You can drop files on the window. Kontur rejects a measurement file it cannot read for certain, and does not guess.

The session is stored in `%APPDATA%\Kontur\session.json` and the WebView2 profile in `%LOCALAPPDATA%\Kontur\WebView2`.

## Build and run

You need 64-bit Windows, the .NET 9 SDK and the
[WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), which Windows 11 includes.

```powershell
git clone https://github.com/sp1e/Kontur.git
cd Kontur
dotnet publish src/Kontur.App -p:PublishProfile=win-x64
```

Start `src\Kontur.App\bin\publish\win-x64\Kontur.exe`. The folder holds `Kontur.exe` and `ui\` and runs on a computer
without .NET. Keep the two together if you move them.

The Windows job in GitHub Actions builds the same folder as the artifact `Kontur-win-x64` and keeps it for 14 days.

## Tests

```powershell
dotnet test Kontur.sln
```

`Kontur.Dsp.Tests` compares every filter type with an independent implementation of the Audio EQ Cookbook, with a
tolerance of 0.01 dB up to 0.45 of the sample rate and 0.05 dB above that. Other tests check that the audio callback
allocates no memory, that parameter changes do not click, that presets survive a round trip and that the fit improves or
stays equal with each added band.

`Kontur.Audio.Tests` needs Windows. On Linux, `bash scripts/check.sh` builds every project and runs the DSP tests.

## Process a WAV file without the app

`Kontur.Offline` applies bands to a WAV file and sets the preamp for you. Each band is `type:frequency:gain:Q`.

```powershell
dotnet run --project tools/Kontur.Offline -- C:\audio\in.wav C:\audio\out.wav Bell:1000:-6:2 HighShelf:8000:3:0.707
```

Use full paths. `dotnet run --project tools/Kontur.Offline -- devices` lists your playback devices and the exclusive
formats they accept.

## How it works

```text
ui/ (HTML and JavaScript in WebView2)
   |  messages
MessageBridge -> EqSession (immutable snapshots, undo)
   |  publishes ChainState without locks
EqChain on the audio thread -> WASAPI -> your device
```

- **Filters.** Each band is a state-variable filter after Andrew Simper's published derivations. The Audio EQ Cookbook
  serves as the reference in the tests.
- **Curves.** The session owns a second engine of the same class and reads its response, so the plot and the sound come
  from the same code.
- **Audio thread.** The interface publishes a finished state, and the audio thread picks it up at the start of the next
  block.
- **Fitting.** Kontur seeds bands one at a time and refines them with Levenberg-Marquardt. The same input gives the same
  result each time.
- **No network.** The page loads its fonts and scripts from the app folder, and the app cancels navigation to other
  sites.

## Project layout

| Path | Contents |
|---|---|
| `src/Kontur.Dsp` | Filters, engine, graphic bank, measurements, presets and fitting. Runs on any platform. |
| `src/Kontur.Audio` | Device list, WASAPI playback and the lock-free chain. Windows only. |
| `src/Kontur.App` | WPF window, message bridge, session and the interface in `ui/` |
| `tools/Kontur.Offline` | WAV processing and device probe |
| `tests/` | DSP and audio tests |
| `docs/` | Design specification, plans, handovers and the interface design |

## Status

The DSP engine, the three screens, correction with automatic fitting, playback and the portable build work. These parts
of the [design specification](docs/superpowers/specs/2026-08-29-kontur-eq-design.md) are missing:

- the spectrum analyser behind the curve
- crossfades when you solo a band, switch it on or off, or change its type (in
  [pull request 1](https://github.com/sp1e/Kontur/pull/1))
- natural and linear phase, saturation and oversampling
- a preview of the fit error before the graphic view takes over a parametric curve
- system-wide sound through a loopback bridge, and dynamic EQ
- an installer, and a CLAP or VST3 plugin

Until the loopback bridge exists, Kontur equalises the files you open in it. It does not change the sound of other
programs.

Over Bluetooth, the Momentum 5 accepts exclusive mode at 16 bits only. I measured 48 kHz on 1 October 2026 and 44.1 kHz on
20 December 2026.

## Documentation

- [Design specification](docs/superpowers/specs/2026-08-29-kontur-eq-design.md): the filter mathematics, the fitting and
  the test strategy
- [Handoff](docs/HANDOFF.md): verified state, commands and known traps
- [Task list](docs/CODEX_HANDOVER.md) and [work log](docs/handoffs/codex-log.md)
- [AGENTS.md](AGENTS.md): rules for coding agents in this repository

## Licence and third-party parts

I have not chosen an open-source licence for the code, so ordinary copyright applies. You may read it here. Ask me before
you reuse it.

Kontur uses [NAudio](https://github.com/naudio/NAudio) 3.0.1 and Microsoft WebView2. The fonts Jost, IBM Plex Mono and
Source Serif 4 ship under the SIL Open Font License 1.1, with the licence texts in `src/Kontur.App/ui/fonts/`.
