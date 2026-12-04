# Flipbox

Flipbox is a Windows app that turns songs into trap-ready loops for FL Studio. Open a song and it:

- finds the tempo, meter, downbeat and key, and lets you fix the grid if it's off
- suggests loop-worthy sections (dark/calm, full/loud, sparse) and lets you pick any bars yourself
- offers "clean" trap tempos the bars already fit exactly (e.g. a 109.5 BPM song in 3/4 is 8 bars at 146 BPM), so a
  loop lines up with the FL Studio grid without being stretched; or time-stretches it to any tempo you choose
- previews the loop on repeat, optionally pitch-shifted
- saves the loop, or its chops (per beat, per bar or per hit), as 24-bit WAV files at the song's own sample rate,
  named like `Song - dark-calm 8 bars 146bpm Dmin from 1m19s [clean].wav`
- lets you drag the saved files straight onto FL Studio's playlist or channel rack

Everything runs offline. Flipbox is an independent project; it is not affiliated with, endorsed by or sponsored by
Image-Line, the maker of FL Studio. FL Studio is a trademark of Image-Line.

## Requirements

- Windows 10 or 11, x64
- To build: the .NET 8 SDK

## Build and test

```
dotnet build Flipbox.sln
dotnet test Flipbox.sln
```

The reference-song tests use a real song, which is not part of the repository. They are skipped unless the
environment variable `FLIPBOX_REF_SIR_ALONNE` holds the path to that MP3 ("Sir Alonne", from the Dark Souls II:
Scholar of the First Sin soundtrack):

```
set FLIPBOX_REF_SIR_ALONNE=C:\path\to\Sir Alonne (Title).mp3
dotnet test Flipbox.sln
```

## Publish

```
dotnet publish src/Flipbox.App -c Release -o publish
```

`publish\` then holds a self-contained `Flipbox.exe` (no .NET install needed), `SoundTouch.Net.dll` (kept as its own
file so it can be replaced, as its LGPL license allows), the native WPF libraries, `LICENSE` and
`THIRD-PARTY-NOTICES.md`. Copy the whole folder.

## License

Flipbox is licensed under the MIT License (see `LICENSE`). It uses NAudio and CommunityToolkit.Mvvm (MIT) and
SoundTouch.Net (LGPL-2.1); see `THIRD-PARTY-NOTICES.md`.
