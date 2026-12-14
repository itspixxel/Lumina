# Lumina

A lightweight, modern screenshot and screen recording tool for Windows - a replacement for Snipping Tool with a fast capture overlay, a floating preview, a non-destructive markup editor, and screen recording with a trim editor.

> **Alpha.** Lumina is early and under active development. Expect rough edges, and please report anything that breaks.

![Lumina's home window with capture modes and recent captures](docs/screenshots/home.png)

## Features

### Capture
- **Four modes**: Region, Window, Full screen and Freeform (lasso).
- **Win + Shift + S** opens Lumina instead of Snipping Tool while it's running (toggle in Settings). Print Screen can be used too.
- **Works over admin windows**: Windows hides key presses in apps running as administrator (Task Manager, admin terminals, Lossless Scaling...) from other apps. Turn on *Shortcuts work over admin windows* in Settings > Shortcuts and a small helper catches Lumina's shortcuts there too (asks for admin once).
- **Frozen-screen overlay**: the screen is captured up front, so menus and tooltips stay put while you select.
- **Smart highlighting**: hover a window to capture it in one click; the highlight glides between targets.
- **Precision tools**: magnifier with pixel grid, coordinates and color under the cursor; arrow-key nudging (Shift = 10px); live size readout.
- **Multi-monitor and per-monitor DPI aware.**
- **Capture delay**: 3/5/10 second countdown from the home window.
- **Scriptable**: take a screenshot of a window, region or screen from the command line with no clicks and get the file's path back (see [Screenshots and recordings from the command line](#screenshots-and-recordings-from-the-command-line)).

### After capture
- Copies to the clipboard and saves to your output folder (both optional).
- A **floating preview** slides into the corner: drag it straight into another app, copy, save, edit or delete.
- Customisable file names (`{yyyy}-{MM}-{dd}`, `{app}`, counters...), PNG or JPEG.

### Markup editor
- **Tools:** select/move, pen (with stroke smoothing), highlighter, arrow, line, rectangle, ellipse, text, numbered steps, redact, spotlight and crop.
- **Redact** with mosaic, blur or a solid cover, with adjustable strength.
- **Spotlight** with rectangle or ellipse shapes, adjustable darkness and optional background blur.
- **Crop** with aspect-ratio presets (Free, Original, 1:1, 4:3, 3:2, 16:9, 9:16).
- **Color picker**: presets plus a full HSV picker, hex input, eyedropper and recent colors.
- **Non-destructive**: markup stays editable after saving; reopen a capture to keep working on it.
- Open any image file from the home window to mark it up.
- Smooth zoom (Ctrl + scroll zooms around the cursor), fit-to-window and 1:1, full undo/redo.

![The markup editor with a box, numbered steps, an arrow, text, a highlight and pixelated emails](docs/screenshots/editor.png)

### Screen recording
- **Win + Shift + R** (or the Record card / tray menu) picks a region, window or screen with the same overlay, then counts down and records.
- **Sound**: system audio and/or microphone, each with its own device. Pick devices and mute either source right from the overlay's toolbar.
- **Recording bar**: timer, pause/resume, stop, per-source mute and discard. It never steals focus and never shows up in the video.
- **Movable area**: drag the recording outline (or its tab) to follow what you're recording.
- **Smooth capture** with Desktop Duplication at 30, 60, 120 or 144 fps (never more than the monitor's refresh rate), and **GPU encoding** with NVIDIA, Intel or AMD when available, falling back to x264.
- **Trim editor** opens when you stop: drag the handles on the filmstrip, then save, save as MP4 or GIF, export a GIF at a chosen width, or copy the file.
- **Separate sound tracks**: recordings with both system audio and the microphone keep each source on its own track, so the trim editor can mute either one before saving.
- **Straight to the clipboard**: finished recordings and exported clips are copied as files, ready to paste into a chat or folder (follows the same *Copy to clipboard* setting as screenshots).
- **Scriptable**: record a window, region or screen from the command line with no clicks and get the file's path back (see [Screenshots and recordings from the command line](#screenshots-and-recordings-from-the-command-line)).
- Uses **FFmpeg**: Lumina downloads it for you on first run (about 115 MB, one click), or point it at your own `ffmpeg.exe` in Settings.

![The trim editor with a filmstrip timeline and trim handles](docs/screenshots/trim.png)

### Gallery
- **Recent** on the home window shows your latest screenshots and recordings; *View all* (or `Ctrl + F`) opens the full gallery.
- **Search** file names, the app something was captured from, the text in your markup and the text inside your screenshots. Just start typing.
- **Text in screenshots** is read in the background with the OCR built into Windows, using your Windows display languages. It all happens on your PC; nothing is uploaded.
- **Filters and sorting**: all, screenshots, recordings or edited screenshots; newest, oldest, name or largest first. Captures are grouped by date (Today, Yesterday, this week, by month).
- **Fast with thousands of files**: Lumina keeps an index and a thumbnail cache, picks up files added or changed outside it, and only loads what's on screen.
- **Keyboard friendly**: arrow keys, Home / End and Page Up / Down move around (`Shift` to select a range), Space selects, Enter opens.
- Multi-select (click the corner circle, or Ctrl / Shift + click), copy, rename (F2), reveal in Explorer and delete to the Recycle Bin (Shift + Delete deletes permanently).

### Share with a link
- **Get link** in the floating preview, the markup editor (`Ctrl + L`), the trim editor (`Ctrl + L`) and the gallery's right-click menu uploads the capture and copies a short link, ready to paste into a chat.
- **Links expire on their own** after 1 hour, 1 day or 1 week (your choice in Settings), and can be deleted sooner from the gallery.
- **Nothing is uploaded unless you ask.** The first time, Lumina explains where the file goes before uploading anything.
- PNG, JPEG, GIF and MP4 files up to 100 MB. The editors share what you see: unsaved markup, or the trimmed clip.
- Works with **your own server**: the [share server](share-server/) is a small Cloudflare Worker you can run on Cloudflare's free tier, with an optional upload token. Lumina's own share server is coming soon; until then, Get link shows up once you've set yours in *Settings > Sharing*.

### Themes
- **Six looks** in *Settings > Appearance*, each with its own colors, fonts, corners and depth: **Midnight** (the original violet), **Graphite** (flat and gray, Geist titles on a dot grid), **Paper** (light, with Newsreader serif titles), **Ember** (warm and round, Nunito, a glow on accent buttons), **Strider** (crimson and square, with pixel titles, thick outlines and ledged buttons) and **System** (follows Windows' light or dark mode and accent color).
- **Change any part of a theme**: every color (with a readability check), the font, corners, line weight, depth (flat, soft, glow or blocky) and background pattern. Changes show in every window at once.
- **Export and import** themes as small JSON files to share or keep.

<p align="center"><img src="docs/screenshots/themes.png" width="640" alt="Settings, Appearance: the six theme presets, Midnight, Graphite, Paper, Ember, Strider and System"></p>

## Install

Download the latest build from the [Releases](../../releases) page:

- **`Lumina-<version>-setup.exe`** (recommended): installs Lumina for your account, with no admin prompt, and adds it to the Start menu. It can start Lumina when you sign in, and it uninstalls cleanly from *Settings > Apps*.
- **`Lumina-<version>-win-x64.zip`**: self-contained, no install or runtime needed. Unzip anywhere and run `Lumina.exe`.
- **`Lumina-<version>-win-x64-framework.zip`**: much smaller, but needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

From 0.3.2 on, Lumina keeps itself up to date: it downloads new releases in the background and restarts into them when it isn't in use (you can turn this off in Settings, under General).

Lumina lives in the system tray. Settings are stored in `%AppData%\Lumina` (uninstalling asks whether to remove them too; your captures are never touched). For a fully **portable** setup, create an empty file named `portable` next to `Lumina.exe` and everything will be kept in a `data` folder beside it.

> Windows SmartScreen may warn about an unrecognised app because the builds aren't code-signed yet. Choose *More info*, then *Run anyway*.

## Shortcuts

| Where | Keys | Action |
| --- | --- | --- |
| Anywhere | `Win + Shift + S` | Start a capture |
| Anywhere | `Win + Shift + R` | Start a recording, or stop the one running |
| Overlay | `1` `2` `3` `4` / `R` `W` `S` `L` | Region / Window / Screen / Freeform |
| Overlay | `F` or `Enter` | Capture the screen under the cursor |
| Overlay | Hold `Space` while dragging | Move the selection |
| Overlay | Arrow keys (`Shift` = 10 px) | Nudge the selection |
| Overlay | `Esc` / right-click | Cancel (right-click first clears a selection in progress) |
| Editor | `V` `P` `H` `A` `L` `R` `E` `T` `N` `B` `S` `C` | Select, pen, highlighter, arrow, line, rectangle, ellipse, text, steps, redact, spotlight, crop |
| Editor | `[` / `]` | Smaller / larger brush |
| Editor | `Ctrl + Z` / `Ctrl + Y` | Undo / redo |
| Editor | `Ctrl + C`, `Ctrl + S`, `Ctrl + Shift + S` | Copy, save, save as |
| Editor | `Ctrl + L` | Get a link to share |
| Editor | `Ctrl + E`, `Ctrl + Delete` | Show in folder, delete |
| Editor | `Ctrl + 0` / `Ctrl + 1` / `Ctrl + scroll` | Fit, actual size, zoom |
| Trim editor | `Space` | Play / pause |
| Trim editor | `Left` / `Right` (`Shift` = 5 s) | Step a frame |
| Trim editor | `I` / `O`, `Home` / `End` | Set trim start / end, jump to start / end |
| Trim editor | `Ctrl + C`, `Ctrl + S`, `Ctrl + Shift + S` | Copy the video, save the trim, save as |
| Trim editor | `Ctrl + G`, `Ctrl + E` | Export a GIF, show in folder |
| Trim editor | `Ctrl + L` | Get a link to share |
| Trim editor | `M`, `R`, `Delete` | Sound on / off (the microphone, when it has its own track), reset the trim, delete |
| Home | `1` to `5` | Region / Window / Screen / Freeform / Record |
| Home | `Ctrl + O`, `Ctrl + ,`, `Ctrl + E`, `F5` | Open an image, settings, open folder, refresh |
| Home | `Ctrl + F` | Open the gallery, ready to search |
| Home, gallery | Arrow keys, `Home` / `End`, `Page Up` / `Page Down` | Move between captures (`Shift` selects a range) |
| Home, gallery | `Enter`, `Space`, `F2`, `Delete`, `Ctrl + C`, `Ctrl + A`, `Esc` | Open, select, rename, delete, copy, select all, clear selection |
| Gallery | Type, or `Ctrl + F` | Search |
| Gallery | `Esc` | Clear the search, then the filters |

### Screenshots and recordings from the command line

Scripts and tools can capture without the overlay. Running `Lumina.exe --screenshot` or `Lumina.exe --record` hands the request to the running Lumina (or starts one in the background), waits until the file is saved, prints its full path and exits with `0`.

```
Lumina.exe --screenshot --window "Notepad" --no-editor
Lumina.exe --screenshot --region 100,100,1280,720 --out C:\shots\login.png --no-editor
Lumina.exe --record --window "Notepad" --seconds 6 --no-editor
```

**What to capture.** Both commands need one of these:

| Option | What it does |
| --- | --- |
| `--window "<text>"` | The front-most window whose title contains the text (case doesn't matter). It's brought to the front first, and restored if it's minimized; a maximized window stays maximized and is never resized. |
| `--region x,y,w,h` | This rectangle, in physical screen pixels. Together with `--window`, it's measured from the window's top-left corner instead, so the same part of a window is captured wherever the window is. |
| `--screen [n]` | The primary screen, or screen `n` counting from the left. `--screen all` covers every screen at once. |
| `--list` | Print the screens and windows you can target (see below), then exit. Takes no other options. |

**Screenshots.** A screenshot is what's on screen at that moment, with no overlay or shutter animation. It's always saved, even when *Save screenshots to the output folder* is off.

| Option | What it does |
| --- | --- |
| `--screenshot` | Take a screenshot and save it to your output folder, named and formatted as in your settings. |
| `--out <path>` | Save to this file instead (`.png` or `.jpg`; missing folders are created and an existing file is replaced). Relative paths start from the current folder. |
| `--delay N` | Wait `N` seconds first (decimals are fine). Nothing is shown on screen while it waits. |
| `--no-editor` | Don't show the floating preview or the editor, and don't copy to the clipboard. Without it, your *After capture* settings apply. |
| `--cursor`, `--no-cursor` | Include or leave out the mouse pointer, whatever the setting says. |

**Recordings.**

| Option | What it does |
| --- | --- |
| `--record` | Start a recording, saved to your recordings folder. |
| `--seconds N` | Stop and save after `N` seconds of recording (decimals are fine). Without it, recording runs until `--stop` or the recording bar's stop button. |
| `--stop` | Stop a recording started with `--record`. It prints the same path. |
| `--no-countdown` | Start straight away instead of counting down. |
| `--no-editor` | Don't open the trim editor or copy the clip to the clipboard. |
| `--no-audio` | Record without sound. |
| `--mic` | Include the microphone. Command line recordings leave it off by default; system audio follows your settings. |
| `--cursor`, `--no-cursor` | Record the mouse pointer or not, whatever the setting says. |

Anything not set on the command line (image format, frame rate, encoder, folders) comes from your settings. On failure Lumina prints `Lumina: <reason>` to stderr and exits with `1` (or `2` when it can't reach a running Lumina, e.g. an older version that doesn't take commands). The last saved paths are also written to `%AppData%\Lumina\last-screenshot.txt` and `%AppData%\Lumina\last-recording.txt`.

`--list` prints one target per line, with tab-separated fields. Screens come first, numbered as `--screen n` counts them, then windows from front to back, in the order `--window` matches them:

```
screen	1	0,0,1920,1080	primary
screen	2	1920,0,1920,1080
screen	all	0,0,3840,1080
window	1920,0,1920,1032	notepad	notes.txt - Notepad
window	minimized	firefox	Mozilla Firefox
```

Lumina is a windowed app, so a shell only waits for it when it reads the output. Bash does that already; in PowerShell, pipe the output:

```powershell
$path = (& Lumina.exe --screenshot --window "Notepad" --no-editor | Out-String).Trim()
```

The request travels over a named pipe that only your user account can open, and only from this PC.

## Building from source

Requirements: Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
git clone https://github.com/itspixxel/Lumina.git
cd Lumina
dotnet run --project src/Lumina
```

To produce a self-contained single-file build:

```bash
dotnet publish src/Lumina -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

To build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`), publish the self-contained build to `publish/sc` and run:

```bash
dotnet publish src/Lumina -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish/sc
iscc /DAppVersion=<version> installer/Lumina.iss
```

which writes `publish/Lumina-<version>-alpha-setup.exe`.

### Project layout

```
src/Lumina/
  Capture/    screen capture, the selection overlay and capture animations
  Editor/     markup document, annotations and the editing canvas
  Recording/  screen recorder, WASAPI audio capture, FFmpeg setup and the recording flow
  Services/   settings, output, clipboard, hotkeys, startup, updates, sharing, the library index and thumbnails
  Views/      home, gallery, editor, settings, appearance, preview, dialogs and the motion helpers (Fx)
  Themes/     shared control styles; the colors, fonts and shapes come from Services/Theme.cs
  Assets/     the app icon and the bundled theme fonts (SIL Open Font License, licenses beside them)
installer/    the Inno Setup script for Lumina-<version>-setup.exe
share-server/ the Cloudflare Worker behind Get link
tools/        icon generator
```

## Roadmap

- [x] Capture overlay, quick preview, markup editor, settings
- [x] Gallery with multi-select
- [x] Screen recording (video and GIF) with a trimming editor
- [x] Full gallery view with search
- [x] Auto-update
- [x] Search the text inside screenshots (OCR)
- [x] Optional short-link uploads (temporary, self-hosted storage)
- [x] Installer
- [x] Themes with custom colors, fonts and shapes

## Status

Lumina is a personal project in alpha. Issues and suggestions are welcome.
