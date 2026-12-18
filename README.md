# KHML Animation Viewer

A Windows desktop viewer for character models and animations extracted from the closed beta of
*Kingdom Hearts: Missing Link*. It plays glTF (`.glb`) models with their animation clips, lets you
label the clips, and exports single animations.

> **No game data is included.** This repository holds only the viewer. The app does not extract or
> decrypt anything either: you need models you have already converted to `.glb` yourself, laid out as
> described under [Model data](#model-data). Without them the viewer opens but has nothing to show.

## Features

- Browse models by category; models without animations are shown as static
- Play, pause, loop, scrub and change speed, with an *In place* mode that keeps the body centered
- Rename any animation; names, unlock state and settings are kept between launches
- Export the current animation, or the whole character, as `.glb`
- Free camera that stays where you left it when you switch models

| Input | Action |
| --- | --- |
| `W` `A` `S` `D` / arrows | Move (speed slider in the *Controls* panel) |
| Left drag / right drag / wheel | Rotate / pan / zoom |
| `R` | Reset view |

## Requirements

- Windows 10 or 11 with the [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (preinstalled on most systems)
- An internet connection: three.js is loaded from jsDelivr
- The game's APK and its AES key. On first launch the app asks for both and checks them locally.
  This is only an ownership check; the key is compared against a hash and is not stored.

## Usage

1. Download the latest release and unzip it.
2. Put your model data in the same folder as `KHML Animation Viewer.exe`.
3. Run the app and select the APK, then enter the key.

Settings live in `%LOCALAPPDATA%\KHML Animation Viewer`. Set `KHML_DATA_DIR` to use another folder.

## Model data

```
KHML Animation Viewer.exe
anim_viewer.html, css/, js/, favicon.png
anim_manifest.json      required: list of models
anim_db.json            optional: gesture labels
anims/*.glb             one file per model, containing the mesh and its clips
```

`anim_manifest.json`

```json
[
  { "id": "e0001", "cat": "enemy", "name": "e0001 - Enemy", "glb": "anims/enemy_e0001.glb", "n": 61 }
]
```

`cat` is one of `player`, `enemy`, `custom_npc`, `npc`, `wep`, `outfit`, `hair`, `face`, `accessory`.
`n` is the number of animations (`0` for a static model).

`anim_db.json`, keyed by clip name

```json
{
  "A_e0001_0010": { "type": "body", "gesture": "Idle / wait", "source": "inferred(ID)" }
}
```

`source` is `name` when the label comes from the file name, `inferred(...)` when it is a guess from the
action number, `cutscene`, or `none`.

## Building

With a [Rust](https://rustup.rs) toolchain (MSVC):

```
cd app_rust
cargo test --release
cargo build --release
```

The app looks for `anim_viewer.html` in its own folder and then in the parent folders, so the build can
be run straight from `app_rust/target/release`.

To run the viewer in a browser instead, use `python serve.py` and open
<http://127.0.0.1:41783/anim_viewer.html>.

## Disclaimer

Unofficial fan project, not affiliated with or endorsed by Square Enix or Disney. *Kingdom Hearts* and
all related assets belong to their respective owners.
