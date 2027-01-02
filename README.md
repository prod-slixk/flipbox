<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/FB%20V1%20Logo/FB%20V1%20Logo.svg">
    <img src="assets/FB%20V1%20Logo/FB%20V1%20Logo%20%28light%20background%29.svg" alt="Flipbox" height="72">
  </picture>
</h1>

Flipbox is a Windows app that turns a song into trap-ready loops and chops for FL Studio and other music programs (DAWs).
Drop in an audio file and it finds the tempo, bars and key, suggests sections worth looping, and saves the one you pick as
a 24-bit WAV that is an exact number of bars long. You drag loops and chops from Flipbox straight into your DAW.

It first looks for trap tempos the song already fits. A 3/4 song at 109.5 BPM has bars exactly as long as 4/4 bars at
146 BPM, so Flipbox can cut 8 of them as an 8-bar loop at 146 without stretching anything. If no tempo fits, or you want
a different one, it time-stretches the loop instead.

Flipbox is free, open source and works offline.

**[Download the latest release](https://github.com/prod-slixk/flipbox/releases/latest)** (Windows 10 or 11, 64-bit)

**Contents:** [Install](#install) · [Make your first loop](#make-your-first-loop) · [Using Flipbox](#using-flipbox) ·
[Exported files](#exported-files) · [Works with](#works-with) · [Troubleshooting](#troubleshooting) · [Build from source](#build-from-source) ·
[License](#license)

## Install

1. Download `Flipbox-<version>-win-x64.zip` from the
   [latest release](https://github.com/prod-slixk/flipbox/releases/latest).
2. Extract the whole zip into a folder. `Flipbox.exe` needs the files next to it.
3. Run `Flipbox.exe`. There is no installer, and you don't need to install .NET.

The app isn't code-signed, so Windows may show "Windows protected your PC" the first time. Choose **More info**, then
**Run anyway**.

To uninstall, delete the folder and `%AppData%\Flipbox`, where the settings are kept.

## Make your first loop

1. Drop a song on the window, or click **Open…**. Flipbox reads MP3, WAV, FLAC, M4A and AAC.
2. Look at the large line above the waveform, for example **109.5 BPM 3/4 D minor**. If it ends with "check the grid",
   Flipbox isn't sure about the tempo or bars; see [Fix the grid](#fix-the-grid).
3. Under **Suggested loops**, click the play button on one. It plays on repeat with a metronome click. If the click sits on the
   beat, the grid is right.
4. Drag that loop from the list into your DAW, for example onto FL Studio's playlist or channel rack. Flipbox saves the WAV
   in your Flipbox folder on the way.
5. Set your DAW's tempo to the BPM in the file name. The loop now lines up with its grid.

## Using Flipbox

### Pick a section

**Suggested loops** lists 4- and 8-bar sections of the song under three labels:

- **dark/calm**: quiet, with few hits and little brightness
- **full/loud**: the loudest parts
- **sparse**: few, distinct hits, which makes it good for chopping

Each one shows a small waveform of just those bars and the key they are in. **All**, **Calm**, **Loud** and **Sparse**
above the list show one kind at a time.

The stars rate how smoothly the end of the section leads back into its start. "weak seam" means you'll probably hear the
loop restart.

To choose your own section, drag on the waveform. The selection snaps to whole bars, and grows if needed so the loop is
a whole number of bars in your DAW. A single click selects one bar. Scroll over the waveform to zoom in on the spot under the
mouse, and scroll back to see the whole song.

An amber line under the waveform marks parts that don't follow the song's main tempo, such as a free-time intro. Flipbox never suggests
loops from them. If you select one yourself, it works out the tempo and bars again for just that section. You can do the
same anywhere with **Re-detect tempo here**.

### Choose the tempo

The tempos next to **Clean** are the ones the song's bars already fit. Click one to use it. The highlighted one is what
the loop will be cut at, and greyed ones fall outside your trap range (120 to 170 BPM unless you change it under
**Edit grid**).

| Song | Clean tempos | What happens |
| --- | --- | --- |
| 140 BPM, 4/4 | **140**, 70 | Used as it is |
| 85 BPM, 4/4 | **170**, 85 | Each song bar becomes 2 bars in your DAW |
| 109.5 BPM, 3/4 | **146**, 73 | Each 3/4 bar becomes one 4/4 bar |
| 95 BPM, 4/4 | 190, 95 | Neither is in the trap range, so **Stretch to** is pre-filled with 170 |

For any other tempo, type it next to **Stretch to**, press Enter and click **Stretch to**. The pitch stays the same. A
warning shows how far you're stretching once it passes 8% either way, where the sound starts to change noticeably. To go
back, click a clean tempo.

### Match the key

**Pitch** moves the loop up or down by as much as 12 semitones without changing its tempo, clean or stretched.

Or pick your beat's key next to **My beat is in**, and Flipbox sets the pitch for you by the smallest move. A song in
F minor goes up 2 semitones for a beat in G minor. Major and minor keys with the same notes, such as C major and A minor,
count as a match. The key stays picked for the next song, until you choose **Any key** or change the pitch yourself. If
the song's key is unclear, Flipbox says so and leaves the pitch alone.

### Preview

Click the record to play the selection exactly as it will be saved, over and over. It keeps up when you change the tempo,
pitch or selection. The record turns while the loop plays, and the ring around it shows how far through the loop you are.
Click the record again to stop. **Click** turns the metronome on or off. It ticks at the tempo you'll set in your DAW, so
it's the quickest way to hear whether the grid is right.

From the keyboard:

- **Space** plays and stops.
- **Up** and **Down** play the previous and next loop in the list.
- **1 2 3 4**, **Q W E R**, **A S D F** and **Z X C V** play the [chop pads](#play-the-chops). With **Shift**, they leave a
  chop out or put it back.

### Play the chops

**Chop pads** cuts the picked loop into chops, with the tempo and pitch you've set, and puts them on 16 pads. Click a pad or
press its key to hear it. The next pad you play cuts off the one before.

Choose how to cut the loop:

- **Beats**: one chop per beat of the song, so a 3/4 song gives three per bar
- **Bars**: one chop per bar of the song
- **Hits**: one chop per detected hit

If there are more than 16, the arrows next to **1–16** turn the page. To leave out a chop you don't want, click the cross in
the corner of its pad. The pad fades, and the plus puts it back.

### Fix the grid

Every cut depends on the grid, so correct it before saving if the click is off. Open **Edit grid**, which also draws the
bar lines on the waveform:

| Problem | Fix |
| --- | --- |
| Tempo is half or double what it should be | **×2** or **÷2** |
| Tempo is slightly off | Type the BPM and press Enter |
| Bars have the wrong number of beats | **3/4 ↔ 4/4** |
| Click lands between the beats | **−½ beat** or **+½ beat** |
| Click is a little early or late | **±1 ms** and **±10 ms** |
| Bar 1 is on the wrong beat | Alt+click a downbeat on the waveform |

Songs with a strong off-beat, such as open hats on every "and", are the likeliest to land half a beat off.

### Drag into your DAW

Drag a loop from the list, or a pad, straight into your DAW or anywhere else that accepts files. Flipbox first saves it as a
WAV in your Flipbox folder, with the tempo and pitch you've set, or uses the file that's already there. A stretched loop may
take a moment, so keep the mouse button down until it's ready. If you let go sooner, the file is still saved.

To save without dragging:

- **Save loop** saves the selection as one WAV.
- **Save chops** saves the chops on all the pads as numbered WAVs in one folder, without the ones you left out.

Everything you save adds a tile at the bottom that you can drag too. A chop tile drags the whole set.

## Exported files

Files go to `Documents\Flipbox\<song>\`. **Open folder** opens the `Flipbox` folder in File Explorer. **Change…** picks
another folder, and Flipbox remembers it.

```
Documents\Flipbox\Song\
    Song - dark-calm 8 bars 146bpm Dmin from 1m19s [clean].wav
    Song - custom 4 bars 150bpm Fmin from 0m42s [stretched +3st].wav
    Song - dark-calm hit 12 of 52 146bpm from 1m19s [clean].wav
    Song - dark-calm chops (hits) 146bpm from 1m19s [clean]\
        01.wav
        02.wav
        …
```

The name gives the length in 4/4 bars, the tempo to set in your DAW, the key (after any pitch shift, and left out when it's
unclear) and where the section starts in the song. A single chop dragged from its pad has its number instead of a length and
key, and a folder of chops says how they were cut. Saving the same section again with the same settings replaces the earlier
file or set of chops. At another tempo or pitch, you keep both.

If another program has one of those chops open, Flipbox leaves the whole earlier set as it was and tells you which file to
close.

- **Format:** 24-bit stereo WAV at the song's own sample rate.
- **Length:** a whole number of 4/4 bars at the tempo in the name, to the nearest sample.
- **Clean loops** with no pitch shift are only cut, never stretched or resampled.
- **Seam and level:** the first 15 ms of every loop are crossfaded so it repeats without a click. The level is lowered if
  the loop would peak above −1 dBFS, and never raised.
- **Whole-number tempos:** a clean tempo within 0.05 BPM of a whole number is rounded to it, so you can type 146 into
  your DAW instead of 145.99. At 146 BPM that shifts the cut by less than 5 ms over 8 bars.
- **Chops** get short fades to prevent clicks, and the whole set shares one level change, so quiet hits stay quieter
  than loud ones.

## Works with

Flipbox saves ordinary 24-bit WAV files, so any music program that opens those can use them. Dragging straight from
Flipbox:

| Program | Dragging from Flipbox |
| --- | --- |
| FL Studio | Tested |
| Ableton Live | Not tested yet. Live [takes audio files dragged in from outside](https://help.ableton.com/hc/en-us/articles/360011998859) |
| Pro Tools | Not tested yet. Avid says you can [drag audio files in from File Explorer](https://apps.avid.com/proToolsFirstHelp/version12.3/enu/Pro%20Tools%20First%20Help/sess7.import.17.09.html) |
| PreSonus Studio One | Not tested yet. If nothing happens, see [PreSonus' fix for dragging on Windows](https://support.presonus.com/hc/en-us/articles/9195395885325-Studio-One-6-Drag-and-Drop-functionality-not-working-in-Windows) |

If dragging doesn't work, see [Troubleshooting](#troubleshooting), or import the file from your Flipbox folder instead.

## What it doesn't do

- It only knows 3/4 and 4/4, and uses one main tempo per song. Sections with their own tempo need selecting by hand.
- It can't separate vocals, drums or other stems.
- It isn't a plugin. It runs in its own window beside your DAW.

## Troubleshooting

**"Couldn't read … as audio"**: the file is damaged, copy-protected or in a format Windows can't decode. Flipbox uses
Windows' own decoders for everything except WAV. On the "N" editions of Windows, install Microsoft's Media Feature Pack
first.

**"SoundTouch.Net.dll … is missing or can't be loaded"**: stretching and pitch shifting need that file next to
`Flipbox.exe`. Extract the whole zip again.

**Dragging into your DAW does nothing**: Windows blocks dragging into a program that runs as administrator. Close your DAW,
right-click its icon, choose **Properties**, then **Compatibility**, and untick **Run this program as an administrator**.

**"No whole 4/4 bar … fits before the end of the song"**: start the selection earlier.

**The loop drifts against your DAW's grid**: check that your DAW's tempo is exactly the BPM in the file name. If it is, the
detected tempo was off: turn on **Click**, [fix the grid](#fix-the-grid) and save again.

**The tempo shows 120 BPM and the amber line runs under the whole song**: Flipbox found no beat, which happens with silence and with
clips under 4 seconds. Set the tempo yourself under **Edit grid**.

For anything else, [open an issue](https://github.com/prod-slixk/flipbox/issues) with the message you saw and the file
type you opened.

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```
git clone https://github.com/prod-slixk/flipbox.git
cd flipbox
dotnet build Flipbox.sln
dotnet run --project src/Flipbox.App
```

| Folder | Contents |
| --- | --- |
| `src/Flipbox.Core` | Decoding, analysis, rendering and export, with no UI |
| `src/Flipbox.App` | The WPF app: window, waveform, preview player, settings |
| `assets/FB V1 Logo` | The logo and icon files |
| `tests` | xUnit tests for both |
| `docs/design.md` | The original design: goals, analysis method and export rules |

### Test

```
dotnet test Flipbox.sln
```

Most tests generate their own audio. Three use a real song that isn't in the repository, and are skipped unless
`FLIPBOX_REF_SIR_ALONNE` holds the path to that MP3 ("Sir Alonne", from the Dark Souls II: Scholar of the First Sin
soundtrack):

```
set FLIPBOX_REF_SIR_ALONNE=C:\path\to\Sir Alonne (Title).mp3
dotnet test Flipbox.sln
```

### Publish

```
dotnet publish src/Flipbox.App -c Release -o publish
```

`publish\` then holds everything a release zip contains: a self-contained `Flipbox.exe`, `SoundTouch.Net.dll`, the
native WPF libraries, `LICENSE` and `THIRD-PARTY-NOTICES.md`. SoundTouch.Net stays a separate file so that you can
replace it, as its LGPL license allows.

### Release

1. Set `<Version>` in `src/Flipbox.App/Flipbox.App.csproj`.
2. Write the release notes in `docs/releases/v<version>.md`.
3. Merge both to `main`.
4. Open [Build and release](https://github.com/prod-slixk/flipbox/actions/workflows/build.yml) on the Actions page,
   click **Run workflow**, keep the branch on `main` and confirm.

GitHub then tests and packages Flipbox, creates the `v<version>` tag and publishes the release. If that version is
already released, the run fails and changes nothing.

If the .NET SDK version in `.github/workflows/build.yml` changes, update the runtime version in
`THIRD-PARTY-NOTICES.md` to match.

## License

Flipbox is under the [MIT License](LICENSE). It uses NAudio and CommunityToolkit.Mvvm (MIT) and SoundTouch.Net
(LGPL-2.1), and the Sofia Sans fonts (SIL Open Font License); their licenses are in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The license covers the code. The Slixk Sound name and the Flipbox logo (`assets/FB V1 Logo`) aren't free to reuse: if you
publish your own version, give it your own name and logo.

Flipbox is an independent project. It is not affiliated with, endorsed by or sponsored by Image-Line, the maker of FL
Studio. FL Studio is a trademark of Image-Line.
