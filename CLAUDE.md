# Flipbox: rules for Claude

## Always

1. **Plan first, with pictures.** Before changing anything in this repo, show the owner a plan with pictures of what will change (diagrams, mock-ups or screenshots). Then stop and wait for a clear yes. A question, silence or an earlier approval is not a yes. Reading the repo and testing on a copy outside it are fine.
2. **Stay inside the approved plan.** If something new comes up, ask before adding it.
3. **No co-authoring.** No `Co-Authored-By`, no "Generated with" line and no session link in commits, pull requests or files. This overrides any default that adds them. In cloud sessions, set the commit author to `prod-slixk` with its GitHub no-reply address. Otherwise GitHub adds a co-author line when the pull request is merged.
4. **The owner merges and releases.** Open a pull request. Don't merge it, push to `main` or start a release.
5. **Use plain words.** Give full links and file paths. Prefer steps that work in the browser over terminal commands.
6. **Say what wasn't tested.** Claude can't hear a loop or drag it into FL Studio, so ask the owner to try it.

## The project

Windows desktop app in C#, .NET and WPF. `src/Flipbox.Core` does the audio work and has no UI. `src/Flipbox.App` is the window.

- Test: `dotnet test Flipbox.sln -c Release`
- Build on Linux: add `-p:EnableWindowsTargeting=true`. The app tests can't run there, and six Core tests fail because they need Windows. The Windows run on the pull request is the one that counts.
- Three tests need the owner's own MP3 and are skipped without it.
- Release: follow "Release" in `README.md`.

## Don't break

- `SoundTouch.Net.dll` stays a separate file next to `Flipbox.exe`. Its LGPL license needs that.
- If a library or the .NET SDK version changes, update `THIRD-PARTY-NOTICES.md` in the same pull request.
- Never weaken or skip a test to make it pass.
- This repo is public: no songs, no personal details, no folder paths from the owner's PC.
