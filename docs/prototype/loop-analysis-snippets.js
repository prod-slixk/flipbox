// Loop Cutter prototype: analysis/export code that was run in the browser console
// against bpm-analyzer.html (which defines fft, onsetEnvelope, acfTempo, gridScore,
// interp, N, HOP, SR). Kept as reference for the C# port. Not production code.
//
// Reference input: "Dark Souls II Scholar of the First Sin OST - Sir Alonne (Title).mp3"
// (user's Downloads folder). Results: 109.5 BPM, 3/4, grid start 0.028 s.

const SR = 44100, HOP = 256, FPS = SR / HOP, BEAT = 60 / 109.5, BAR = 3 * BEAT, G0 = 0.028;
const barStart = n => G0 + (n - 1) * BAR;            // bar 1 = first bar of the file

// ---- Downbeat / meter: group beat-grid strength into 3 vs 4 positions ----
// const grp = k => { const sc = new Array(k).fill(0); let i = 0;
//   for (let t = bestPhase; t < env.length - 1; t += P, i++) { if (t < a0) continue; sc[i % k] += interp(env, t); }
//   return sc; };   // Sir Alonne: g3 = [1088.9, 461.8, 439.9]; g4 = [530.7, 455.7, 603.1, 401.2]

// ---- Fine downbeat phase in 1 ms steps (downbeats weighted x2) ----
function localPhaseMs(env, aSec, bSec) {
  const a = Math.round(aSec * FPS), b = Math.round(bSec * FPS), P = FPS * BEAT;
  let best = null;
  for (let ms = -40; ms <= 40; ms++) {
    const t0 = (0.03 + ms / 1000 - (N / 2) / SR) * FPS; let s = 0, n = 0;   // N/2: frame-centre correction
    for (let k = Math.ceil((a - t0) / P); t0 + k * P < b; k++) { const w = (k % 3 === 0) ? 2 : 1; s += w * interp(env, t0 + k * P); n += w; }
    s /= n; if (!best || s > best.s) best = { ms, s };
  }
  return best.ms;
}

// ---- Per-bar features: RMS dB, onset density, centroid, chroma(12), bands(24) ----
function barFeatures(x, env, n) {
  const NF = 8192, re = new Float32Array(NF), im = new Float32Array(NF);
  const t0 = barStart(n), t1 = barStart(n + 1);
  let e = 0; for (let i = Math.floor(t0 * SR); i < Math.floor(t1 * SR); i++) e += x[i] * x[i];
  const db = 10 * Math.log10(e / ((t1 - t0) * SR) + 1e-12);
  let on = 0, c = 0; for (let f = Math.floor(t0 * FPS); f < Math.floor(t1 * FPS); f++) { on += env[f]; c++; } on /= c;
  const chroma = new Float64Array(12), bands = new Float64Array(24); let num = 0, den = 0, fr = 0;
  for (let s = Math.floor(t0 * SR); s + NF <= t1 * SR; s += NF / 2) {
    for (let i = 0; i < NF; i++) { re[i] = x[s + i] * (0.5 - 0.5 * Math.cos(2 * Math.PI * i / NF)); im[i] = 0; }
    fft(re, im);
    for (let k = 1; k < NF / 2; k++) {
      const f = k * SR / NF, m = Math.hypot(re[k], im[k]);
      if (f > 55 && f < 2000) chroma[((Math.round(12 * Math.log2(f / 440)) % 12) + 12) % 12] += m;
      if (f > 40 && f < 16000) { bands[Math.min(23, Math.floor(24 * Math.log(f / 40) / Math.log(400)))] += m * m; num += f * m; den += m; }
    }
    fr++;
  }
  return { db, on, cent: num / den, c: [...chroma], b: [...bands].map(v => Math.log10(v / fr + 1e-9)) };
}

// ---- Seam score and calm score ----
const cos = (u, v) => { let d = 0, a = 0, b = 0; for (let i = 0; i < u.length; i++) { d += u[i] * v[i]; a += u[i] * u[i]; b += v[i] * v[i]; } return d / Math.sqrt(a * b); };
const bandDist = (u, v) => { let s = 0; for (let i = 0; i < u.length; i++) s += Math.abs(u[i] - v[i]); return s / u.length; };
const sim = (B, m, n) => cos(B[m].c, B[n].c) - 0.5 * bandDist(B[m].b, B[n].b);
const seamScore = (B, s, L) => (sim(B, s, s + L) + sim(B, s - 1, s + L - 1)) / 2;   // keep >= 0.8
// calm(bar) = z(db) + z(on) + 0.5*z(cent), z-scores over all bars of the song; lower = calmer.
// Sir Alonne results: calm 8 bars = bars 49-56 (1:18.9-1:32.1, seam 0.877);
// calm 4 bars = bars 33-36 (0:52.6-0:59.2, seam 0.822); loud 8 bars = bars 70-77 (1:53.5-2:06.6, seam 0.918).
// Bars 8-11 were calmest (seam 0.899) but local tempo measured 118 -> rejected as unsteady.

// ---- Loop render: sample-exact length, 15 ms equal-power loop crossfade ----
function renderLoop(channels, startBar, bars, gain) {
  const XF = Math.round(0.015 * SR);
  const s = Math.round(barStart(startBar) * SR), len = Math.round(bars * BAR * SR), e = s + len;
  return channels.map(ch => {
    const o = new Float32Array(len);
    for (let i = 0; i < len; i++) o[i] = ch[s + i] * gain;
    for (let i = 0; i < XF; i++) { const t = i / XF; o[i] = (ch[s + i] * Math.sin(t * Math.PI / 2) + ch[e + i] * Math.cos(t * Math.PI / 2)) * gain; }
    return o;
  });
}
// NOTE: a fixed gain of -1 dB still left one sample at +0.13 dBFS on loud loops.
// The design calls for measured peak normalization to -1 dBFS instead.

// ---- 24-bit PCM WAV writer ----
function wav24(chs) {
  const n = chs[0].length, nc = chs.length, ba = nc * 3, data = n * ba, b = new ArrayBuffer(44 + data), v = new DataView(b);
  const w = (o, s) => { for (let i = 0; i < s.length; i++) v.setUint8(o + i, s.charCodeAt(i)); };
  w(0, 'RIFF'); v.setUint32(4, 36 + data, true); w(8, 'WAVE'); w(12, 'fmt '); v.setUint32(16, 16, true); v.setUint16(20, 1, true);
  v.setUint16(22, nc, true); v.setUint32(24, SR, true); v.setUint32(28, SR * ba, true); v.setUint16(32, ba, true); v.setUint16(34, 24, true);
  w(36, 'data'); v.setUint32(40, data, true);
  let o = 44;
  for (let i = 0; i < n; i++) for (let c = 0; c < nc; c++) {
    let q = Math.round(Math.max(-1, Math.min(1, chs[c][i])) * 8388607); if (q < 0) q += 16777216;
    v.setUint8(o, q & 255); v.setUint8(o + 1, (q >> 8) & 255); v.setUint8(o + 2, (q >> 16) & 255); o += 3;
  }
  return b;
}
