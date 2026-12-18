# KHML Animation Viewer

A Windows desktop viewer for the character models and animations of the closed beta of
*Kingdom Hearts: Missing Link*. Give it your copy of the game's APK and its AES key: it extracts
the models, converts them and shows them.

> **No game data is included**, and neither is the key.

## Getting started

1. Download the latest release and unzip it.
2. Run `KHML Animation Viewer.exe`, select the APK and enter the AES key.

That is all. Extraction takes well under a minute on a desktop PC, needs no internet connection and
only happens once. Models are stored in `%LOCALAPPDATA%\KHML Animation Viewer` (about 450 MB for
everything); the key is never saved.

### How many models will I get?

The APK contains only a few of them: the default player body, some of its parts and one Keyblade.
Everything else (enemies, NPCs, outfits, the other weapons, almost every animation) was downloaded
by the game on first launch, from servers that no longer exist.

If you still have that data, keep it in the same folder as the APK, or anywhere below it. The app
finds it by itself and extracts all 210 models. It is the set of `pakchunk…` folders that the game
kept on the phone in

```
Android/data/com.square_enix.android_googleplay.cbtKHMissingLinkww/files
```

## Features

- 210 models by category, 26 of them animated, with 1,175 clips
- Play, pause, loop, scrub and change speed, with an *In place* mode that keeps the body centered
- Rename any animation; names and settings are kept between launches
- Export the current animation, or the whole character, as `.glb`
- Free camera that stays where you left it when you switch models

| Input | Action |
| --- | --- |
| `W` `A` `S` `D` / arrows | Move (speed slider in the *Controls* panel) |
| Left drag / right drag / wheel | Rotate / pan / zoom |
| `R` | Reset view |

Very few animations have a real name in the game files; most are only numbered. Labels marked with
`?` are guesses based on those numbers.

## Requirements

Windows 10 or 11 (64-bit) with the [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/),
preinstalled on most systems.

## How it works

| Folder | What it is |
| --- | --- |
| `app/` | The window (Rust, tao + wry). Serves the pages and models on localhost and runs the extractor. |
| `web/` | The viewer itself (three.js), compiled into the app. |
| `extractor/` | `khml-extract.exe` (C#, [CUE4Parse](https://github.com/FabianFG/CUE4Parse)): reads the game packages, bakes the clothing tints the game applies at runtime, and writes one `.glb` per model. |

The extractor also works on its own; it reads the key from standard input:

```powershell
$key | .\khml-extract.exe --apk game.apk --out models [--game downloaded-data]
```

## Building

With a [Rust](https://rustup.rs) toolchain (MSVC) and the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
.\build.ps1
```

The result is in `dist/`.

## Disclaimer

Unofficial fan project, not affiliated with or endorsed by Square Enix or Disney. *Kingdom Hearts*
and all related assets belong to their respective owners. Use it only with your own copy of the game.

Third-party components are listed in [THIRD-PARTY.md](THIRD-PARTY.md).
