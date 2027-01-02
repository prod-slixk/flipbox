# Flipbox: design

A Windows desktop app that turns any song into trap-ready loops and chops for FL Studio.

## Intent and why

The user makes trap, dark trap and jerk-style beats in FL Studio from samples. In one session we manually turned a song (Dark Souls II, *Sir Alonne*) into loops:
- detected tempo (109.5 BPM), meter (3/4) and bar grid (downbeat at 0.028 s)
- found sections that repeat cleanly
- cut bar-exact WAVs with click-free seams and no clipping

The user wants that whole process repeatable on any song, as one `.exe` they run next to FL.

What matters to them:
- **Trap fit.** Loops must sit on a 4/4 grid at trap tempos (roughly 120–170 BPM).
- **Both ways of using samples.** Sometimes clean loops played as-is, sometimes chops flipped into new patterns.
- **Speed.** Song in → a loop dragged into FL, without doing the maths by hand.

## Goals

1. **Load a song.** Drag a file onto the app or open it: MP3, WAV, FLAC, M4A/AAC.
2. **Analyze it automatically.** Find tempo, meter (3/4 or 4/4), downbeat/bar grid, which parts have a steady tempo, and the musical key.
3. **Suggest trap tempos the song already fits bar-for-bar, with no stretching.** Example: a 3/4 bar at 109.5 BPM lasts 1.644 s, the same as one 4/4 bar at 146 BPM, so 146 is a clean fit. Also list half-time/double-time relatives.
4. **Suggest loops.** Find the best 4- and 8-bar loops and label each one:
   - **dark/calm:** quiet, sparse, low brightness
   - **full/loud**
   - **sparse:** good for chopping (few, distinct hits)
5. **Let the user pick their own section.** Drag on the waveform; the selection snaps to bars.
6. **Preview before saving.** The selected loop plays seamlessly on repeat, with an optional metronome click at the chosen trap tempo to check the grid.
7. **Export loops two ways** (the user explicitly wanted both):
   - **Clean (default):** audio untouched, cut at a tempo it already fits.
   - **Stretched:** any typed tempo, pitch preserved. Warn when the stretch goes past ±8%.
8. **Pitch shift in semitones,** independent of tempo, so a loop can be moved to sit with an 808 or another sample.
9. **Export chops** as numbered WAVs in their own folder. Three cut modes:
   - every beat
   - every bar
   - at hits (each detected transient)

   Since 1.1 the picked loop's chops are also on 16 pads: play them with the mouse or the keys 1 2 3 4, Q W E R, A S D F and Z X C V, and leave out the ones you don't want before saving.
10. **Drag straight from the app into FL.** Dragging a loop or chop file out of the app drops it into FL's playlist/channel rack, just as dragging from File Explorer does. Since 1.1 a suggested loop or a pad can be dragged without saving it first: the app saves the WAV on the way, and uses an identical file that is already there. The window says "DAW" and not "FL", because other programs take the files too.
11. **Every export is FL-ready:**
    - a whole number of 4/4 bars at the target tempo
    - seamless loop point (15 ms equal-power crossfade using the audio just after the loop end)
    - peak at or below −1 dBFS, no clipping
    - 24-bit stereo WAV at the source's own sample rate (never resampled; FL handles any rate)
    - filename carries the BPM, key and clean/stretched

## Non-goals

- Not a VST/FL plugin. It's a standalone app next to FL.
- No downloading audio from YouTube or other sites. The user brings files.
- No stem separation (isolating vocals/drums).
- No drum programming, 808 generation, or FL project (`.flp`) writing.
- No macOS/Linux.

## Anti-goals (a failure even if it "works")

- **Wrong tempo or grid presented as certain.** Analysis must show how sure it is, and the user must be able to correct it: change BPM, halve/double, switch 3/4 vs 4/4, nudge the downbeat. Loops drifting off FL's grid is the main failure the app exists to prevent.
- **Changed audio when "clean" was chosen.** Clean exports may only be cut, crossfaded at the seam, and gain-reduced for headroom. Never stretched or resampled.
- **Clicks, pops or clipping** in any export.
- **Suggesting loops from tempo-unsteady sections** (e.g. a rubato intro) without warning. In *Sir Alonne*, the calmest bars (0:11–0:18) measured ~118 BPM locally against 109.5 overall, so they were rightly skipped.
- **Slow or heavy to start.** It should feel like a quick tool, not a DAW.

## Constraints

- Windows. Building needs only the .NET SDK: no Python or ffmpeg.
- Ships as a self-contained app, so it runs without installing a .NET runtime (~70 MB is acceptable). See Distribution for why it's a `.exe` plus one DLL, not a single file.

## Distribution and licensing

The user's decision: **open source, possibly sold or monetized later.**

My calls (open to correction):
- **App license: MIT.** It allows any future paid edition, donations or store sales, and it's compatible with every dependency. The trade-off: others may also reuse or sell the code. GPL would stop closed forks, but it would also bind the user's own future closed-source options. Changing the license later is possible while the user is the sole author.
- **SoundTouch (LGPL-2.1) ships as its own replaceable `SoundTouch.dll`** next to `Flipbox.exe`, loaded dynamically. The .NET app is published self-contained and single-file, with SoundTouch excluded from the bundle. The release is a zip with the `.exe`, the DLL, `LICENSE` and `THIRD-PARTY-NOTICES.md` (NAudio MIT, SoundTouch LGPL with a link to its source). This meets the LGPL whether the app is free or sold. Rubber Band is GPL/commercial and stays out.
- **Git repo** with a README, LICENSE and notices. Creating a public GitHub repo or publishing releases is a later step the user does or approves; it's not part of the build.
- **No copyrighted audio in the repo.** The *Sir Alonne* reference test reads the MP3 from a local path given by an environment variable, and is skipped when it's absent. The prototype's five cut loops in `loops/` stay out of the repo (`.gitignore`). Synthetic test tracks generated in code are what any outside contributor or CI runs.
- **Name: Flipbox** (chosen by the user). A web search on 2026-11-30 found no music software called Flipbox. Close names in the same space: "Flip" (Andrew Huang's phone sampler), "Flip Sampler" (iOS) and "FlipCraft" (plugin). Before selling, run a proper trademark search (e.g. USPTO), since this was only a web search. Use "for FL Studio" only descriptively, never in the product name or icon, since it's Image-Line's trademark.
- Works fully offline.
- Audio decoding goes through Windows Media Foundation, so no bundled codecs.

## Reference material

- **Prototype code** (JavaScript, browser-run), kept [in the v1.0.0 tag](https://github.com/prod-slixk/flipbox/tree/v1.0.0/docs/prototype):
  - `bpm-analyzer.html`: FFT, onset envelope, autocorrelation tempo, grid fit, local tempo windows.
  - `loop-analysis-snippets.js`: downbeat/meter grouping, fine phase, per-bar features, seam and calm scores, loop render, WAV writer.
  - `server.js`: the local helper used to serve the file.
- **Reference song:** *Sir Alonne* from the Dark Souls II: Scholar of the First Sin soundtrack (3:08, 44.1 kHz stereo MP3). It's the user's file: read it in tests, don't copy it into the repo.
- **Reference outputs:** the five loops already cut by the prototype, in `loops/`.
- **Not prototyped** (tune against the acceptance checks): the transient-detection threshold, the "sparse" cutoff, key detection, stretching, chops.

## Approaches considered

| Approach | Trade-offs | Outcome |
|---|---|---|
| **1. Native C# / .NET WPF app** | Real Windows app; one `.exe`; Windows decodes the audio formats; file drag-out into FL is native. Cost: the prototype's analysis code (JavaScript) must be ported to C#. | **Chosen by the user** |
| 2. Electron (web tech) | Reuses the JS prototype almost unchanged; easiest waveform UI. Cost: ~150 MB+, slower to open, a web page in a window. | Not chosen |
| 3. Rust (egui) | Tiny, fast `.exe`. Cost: slowest to build, and drag-out to FL is fiddly, which is the feature used most. | Not chosen |

## Decided

**Decided with the user:**
- C#/.NET desktop app, self-contained `.exe`.
- Open source, possibly monetized later.
- Clean and stretched exports both available, clean first.
- Key detection and semitone pitch shifting included.
- Chops included alongside loops.
- Built for trap tempos and 4/4 output.
- Name: **Flipbox**.

**My calls (open to correction):**
- **UI:** WPF.
- **Loop labels:** dark/calm, full/loud, sparse.
- **Chop modes:** beats, bars, hits. Up to 1.0.1 the last one was called "transient", and folders saved then keep that name.
- **Stretch warning threshold:** ±8%.
- **Default trap tempo range for suggestions:** 120–170 BPM, editable.
- **Default output folder:** `Documents\Flipbox\<song name>\`, changeable and remembered.
- **Filename pattern (final review fix):** `<song> - <label> <N> bars <BPM>bpm <Key> from <m>m<ss>s [clean|stretched].wav`. Chops go in `<song> - <label> chops (<mode>) <BPM>bpm from <m>m<ss>s [clean|stretched]\01.wav, 02.wav …` (up to 1.1.0 without the tempo and the tag, so a set at another tempo or pitch replaced the first), and one dragged from its pad is `<song> - <label> hit <n> of <count> <BPM>bpm from <m>m<ss>s [clean|stretched].wav` (or `beat`, `bar`). `from 1m17s` is where the section starts in the song (minutes and whole seconds, two-digit seconds: `from 0m05s`), taken from the selection's own grid. Two different sections with the same label and length therefore never share a name; saving the same section again with the same settings replaces its own file or set. A set is replaced whole or, if one of its files is open in another program, not at all.
- **Libraries:**
  - **NAudio** (MIT) for decoding (Media Foundation) and playback.
  - **SoundTouch** (LGPL-2.1, through a .NET wrapper) for time-stretch and pitch-shift.
  - Rubber Band sounds better but is GPL, so it's avoided.
  - FFT: NAudio's or a small in-house one.

## Analysis method (proven in the prototype)

The prototype's numbers on *Sir Alonne* are the reference results.

1. **Decode** to float. Keep stereo for export; use a mono mixdown at 44.1 kHz for analysis.
2. **Onset envelope.** Spectral flux:
   - frame 2048, hop 256 (~172 frames/s), Hann window
   - log-compressed magnitude `log1p(1000·|X|)`, bins below 8 kHz
   - sum of positive differences
   - subtract a ±0.5 s local mean, then half-wave rectify
3. **Coarse tempo.** Autocorrelation of the envelope over 50–220 BPM, weighted by a log-Gaussian prior centred at 120 BPM (σ = 1 octave) to choose among octave-related candidates.
4. **Fine tempo.** Beat-grid fit around the top candidates in 0.01 BPM steps:
   - score = best-phase mean of the interpolated envelope at predicted beat times
   - *Sir Alonne*: 109.49–109.50. A search between 140 and 152 independently landed on exactly 146.00 = 4/3 × 109.5.
5. **Meter.** Group the envelope strength at beat positions into 3 vs 4 positions per bar.
   - *Sir Alonne*: the 3-group strongest position was 2.4× the others (1089 vs ~450); the 4-group showed no clear winner.
   - The strongest group position is the downbeat.
6. **Downbeat phase.** Fine phase search in 1 ms steps, correcting for frame centre (N/2 samples).
7. **Tempo steadiness.** Local tempo in ~20 s windows (10 s hop), plus a per-candidate check of local tempo and phase drift. Flag regions more than ~0.5 BPM off or with more than ~15 ms phase drift.
8. **Per-bar features:**
   - RMS (dB)
   - onset density (mean envelope)
   - spectral centroid
   - 12-bin chroma (55 Hz–2 kHz)
   - 24 log-spaced band energies (40 Hz–16 kHz)
9. **Seam score** for a loop of bars s…s+L−1: the mean of
   - sim(bar s, bar s+L): what follows the end resembles the start
   - sim(bar s−1, bar s+L−1): what precedes the start resembles the end

   where sim = chroma cosine − 0.5 × mean absolute band-energy difference. Keep candidates scoring ≥ 0.8.
10. **Labels** from z-scores across the song's bars:
    - calm = z(RMS) + z(onset density) + 0.5·z(centroid), lowest is calmest
    - full/loud: highest RMS
    - sparse: low onset density but high peak-to-mean envelope
11. **Key.** Chroma averaged over the selection (or the whole song) matched against Krumhansl–Schmuckler major/minor profiles. Show the best key and a confidence; low confidence shows as "key unclear".
12. **Clean trap tempos.** Song bar length D = beats_per_bar × 60 / BPM. List T in the user's range where one 4/4 bar at T (240/T s) equals D × 2^k for integer k, and mark the primary one. Bars of song and target must coincide exactly (to within a few ms when the clean tempo is snapped to a whole BPM, see below).
    - 3/4 at 109.5: 146 (one bar = one bar), 73 (half-time).
    - 4/4 songs: the song BPM and its ×2 / ÷2.
    - **Snap to a whole BPM (user's decision, 2026-12-04):** a clean tempo T snaps to the nearest whole BPM when |T − round(T)| ≤ 0.05 (`SnapToleranceBpm`); otherwise it stays exact, shown to 2 decimals (e.g. 151.37). Producers type a whole BPM into FL, so the snapped tempo is the one shown, named in the filename, clicked in the preview and used as the FL tempo: Sir Alonne's 4/3 × 109.494 = 145.992 becomes 146. The bound depends on the tempo (corrected in the final review fix): the cut differs from the song's own bars by at most 240 · 0.05 / T² seconds per FL bar, about 0.56 ms per bar at 146 BPM (4.5 ms over 8 bars, 9 ms over 16) and 2.3 ms per bar at 73 BPM (18 ms over 8).
      - FL bars are a property of the exponent k (song bars / 2^k), not of snapping: 8 song bars at a snapped 146 are still 8 FL bars.
      - Clean export length = round(FL bars × 240 / snapped T × sample rate): an exact FL-bar length at the tempo typed into FL. The audio is still only cut (never stretched or resampled), so the cut may end a few ms before or after the song's own bar line.
      - Stretching shows the snapped clean base, but its ratio is target / exact T, so the content lands exactly on the target grid.
    - **None in range (my call):** show every clean relative, including those outside the range, and mark the out-of-range ones. Example: a 95 BPM 4/4 song shows 95 and 190. The Stretch box is pre-filled with the in-range tempo needing the smallest stretch. Clean stays selected.

13. **Grid scope (my call): one song-wide grid, plus a local re-detect.**
    - The song gets one global tempo, meter and downbeat.
    - Sections that don't fit it are shaded.
    - When the user selects inside a shaded section, or clicks "re-detect for selection", the app runs steps 3–6 on the selection plus 2 bars of padding each side. That local grid is then used for that loop's cut, snapping and clean tempos.
    - This covers soundtracks that change tempo between sections without full per-section segmentation, which is out of scope for v1.
    - Suggestions come only from regions that match the global grid.

## Export rules

- Loop length in samples = round(bars × 4/4-bar seconds at target tempo × source sample rate). For clean exports this equals whole song bars (to within a few ms when the clean tempo was snapped to a whole BPM).
- Equal-power 15 ms crossfade at the start, blending the first 15 ms with the 15 ms that follow the loop end. This makes the wrap continuous. A shorter fade is used only if the song ends right after the loop. (Final review fix:) with under ~2 ms left after the loop end there is no crossfade; a 2 ms fade-in at the start and fade-out at the end make the wrap meet at silence instead of clicking.
- **Gain:** one scalar per export so the peak lands at −1 dBFS when the source would exceed it. Never boosted.
  - The source MP3 decodes above full scale: the earlier loud loops had hundreds of clipped samples before this rule.
  - Note: a fixed −1 dB was not enough: one loud loop still peaked at +0.13 dBFS. Use measured peak normalization.
- Stretched/pitched exports run through SoundTouch on a region padded by one bar each side, then trim to the exact length and apply the same seam and gain rules.
- **Pitch with Clean (my call):** a non-zero pitch shift keeps the clean timing (same tempo, same bar cut) but runs through SoundTouch pitch-only.
  - The filename tag becomes `[clean +2st]` / `[stretched −3st]`.
  - The shown key and filename key move by the shift.
  - The bit-identical check applies only at 0 st.
- **Chops (my call on the details):**
  - Chops come from the **selected loop**, after its stretch/pitch settings are applied.
  - They follow the **song's own grid**, not FL's: one chop per song beat, so a 3/4 song gives 3 per bar. One-shot chops are hits of the original music, so its own beats are the meaningful cut points.
  - Modes are **beats, bars and hits.** "Half-bar" is replaced by "bar" because a 3/4 half-bar would cut mid-beat.
  - **One gain factor for the whole set,** so relative levels between chops are kept.
  - beat and bar chops cut exactly on the grid
  - hit chops cut at envelope peaks above an adaptive threshold, snapped back to the nearest zero crossing within 2 ms
  - each chop gets a 2 ms fade-in and a 5 ms fade-out
  - numbered in time order

## What the user sees

```
┌ Flipbox ─────────────────────────────────────────────────────────┐
│ [Drop a song here or Open…]   Sir Alonne (Title).mp3   3:08         │
│ 109.5 BPM · 3/4 · D minor (likely)   [edit ▾]   steady from 0:30    │
│ Clean trap tempos: (146) 73        Stretch to: [150] BPM  ⚠ +2.7%   │
│ ▁▂▅▇█▇▅▃▂▁▂▃▅▆▇▇▆▅▄▃▂▂▃▄▅▆▇▆▅▄▃▂▁  ← waveform, bar lines, unsteady  │
│ |  |  |  |  [====selected 8 bars====]  |  |  |    areas shaded       │
│ Suggested loops                                                      │
│  ▶ dark/calm  8 bars  1:19–1:32   seam ★★★★                          │
│  ▶ dark/calm  4 bars  0:53–0:59   seam ★★★                           │
│  ▶ full/loud  8 bars  1:53–2:07   seam ★★★★★                         │
│ Pitch: [ 0 ] st   Click: [on]   ( Clean ● Stretched ○ )             │
│ [Save loop]  [Save chops: beat ▾]   ⇢ drag the tile below into FL   │
│ [ 🎵 Sir Alonne - dark-calm 8 bars 146bpm Dmin clean.wav ]            │
└──────────────────────────────────────────────────────────────────────┘
```

## Acceptance checks

- ***Sir Alonne* reference.** Detects:
  - 109.5 ± 0.05 BPM
  - 3/4
  - downbeat 0.028 ± 0.010 s
  - clean trap tempo 146
  - flags the first ~20 s as unsteady

  Suggests loops overlapping 1:19–1:32 (calm) and 1:53–2:07 (loud).
- **Synthetic tests.** Generated click/drum tracks at known BPM (e.g. 72, 95, 140, 150), in 3/4 and 4/4, with a known downbeat: detection within 0.05 BPM and 5 ms.
- **Exports:**
  - exact sample lengths
  - no sample above −1 dBFS
  - wrap discontinuity no larger than the file's 99th-percentile sample-to-sample step
  - clean exports bit-identical to the source apart from the crossfade region and the single gain factor
- **Drag-out.** Dragging an exported tile onto FL's playlist creates an audio clip.

## Left to the builder

- Project layout, MVVM vs code-behind, styling and theme (a dark theme suits the audience).
- Exact thresholds beyond those above, tuned against the acceptance checks.
- Running analysis off the UI thread and showing progress.
- Waveform rendering approach.
- How the "edit" tempo panel looks, as long as it offers: BPM entry, ×2/÷2, 3/4↔4/4 toggle, and downbeat nudge (±1 ms / ±10 ms / tap on waveform).
- Publishing details within the Distribution rules above, and the app icon.
- CI (e.g. a GitHub Actions build and synthetic tests), once a public repo exists.
