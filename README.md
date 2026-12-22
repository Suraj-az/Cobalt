<p align="center"><img src="docs/images/header.webp" width="100%" alt="Cobalt. Turn image sequences into video. Review every frame. Queue every shot."></p>

<p align="center"><a href="https://github.com/Suraj-az/Cobalt/releases/latest"><img src="docs/images/download.svg" width="280" alt="Download Cobalt for Windows"></a></p>

<p align="center">Free for 64-bit Windows 10 and 11. No administrator rights needed.</p>

<p align="center"><a href="#install">Install help</a> · <a href="CHANGELOG.md">What’s new</a> · <a href="docs/guide.md">Guide</a> · <a href="#build-it-yourself">Build it yourself</a> · <a href="#support-cobalt">Support Cobalt</a></p>

<p align="center"><img src="docs/images/tile-ready.svg" width="33.33%" alt="Ready to go. FFmpeg is built in. Works offline."><img src="docs/images/tile-fast.svg" width="33.33%" alt="Fast. Encodes on NVIDIA, Intel and AMD, or any CPU."><img src="docs/images/tile-local.svg" width="33.33%" alt="Local. Your renders never leave your PC."></p>

<p align="center"><img src="docs/images/review.webp" width="100%" alt="Review every frame. The Player shows a lighthouse render with a frame grid, a filmstrip and a sound lane."></p>

<details>
<summary>Everything in the Player</summary>
<br>

<table>
<tr><th width="50%" align="left">Play</th><th width="50%" align="left">Inspect</th></tr>
<tr><td valign="top"><ul><li>Play while the preview is still being made</li><li>Shuttle with J, K and L, at up to 4× in both directions</li><li>Slow down or speed up, from 0.25× to 2×</li><li>See every frame in a grid, or scroll the filmstrip</li><li>Set In and Out to compile only that part</li></ul></td><td valign="top"><ul><li>Zoom to the pixel and pan</li><li>Magnify a point and read its colour values</li><li>Show red, green, blue, alpha or brightness alone</li><li>Switch from the fast preview to the original file</li><li>Missing frames are marked red</li></ul></td></tr>
</table>
</details>

<p align="center"><img src="docs/images/compare.webp" width="100%" alt="Compare versions. A white line wipes between a grey clay render and the finished lighthouse shot."></p>

<details>
<summary>Everything for comparing</summary>
<br>

- **Wipe** by dragging the line, or see both versions **side by side**.
- **Difference** shows what changed on a paused frame.
- Frames are matched by their number. Zoom, pan and channels apply to both.
- Right-click a shot in the queue to compare it with its newest other version.
</details>

<p align="center"><img src="docs/images/queue.webp" width="100%" alt="Queue the whole project. Five shots in the queue, two finished and the third in progress, beside the video settings."></p>

<details>
<summary>Everything in the queue</summary>
<br>

<table>
<tr><th width="50%" align="left">Find and check</th><th width="50%" align="left">Compile</th></tr>
<tr><td valign="top"><ul><li>Drop a folder and Cobalt finds every sequence in it</li><li>Scan a folder from its right-click menu in File Explorer</li><li>Find gaps, damaged frames and renders that are still downloading</li><li>Select only the latest version of each shot</li><li>Search, reorder and undo</li></ul></td><td valign="top"><ul><li>Fast MP4 picks the best encoder your PC has</li><li>Save your own presets, or pin settings to one shot</li><li>Make several videos from one sequence</li><li>Schedule jobs and run several at once</li><li>Check each finished video automatically</li></ul></td></tr>
</table>
</details>

<p align="center"><img src="docs/images/notes.webp" width="50%" alt="Notes. Comments pinned to frames of the lighthouse shot."><img src="docs/images/sound.webp" width="50%" alt="Sound. A waveform under the frames."></p>

<p align="center"><img src="docs/images/exr.webp" width="50%" alt="EXR passes. The albedo pass of the lighthouse shot."><img src="docs/images/watch.webp" width="50%" alt="Watch folder. New renders are found and compiled by themselves."></p>

<details>
<summary>More about notes, sound, EXR and automation</summary>
<br>

- **Notes.** Pin a comment to a frame or to a spot in the picture. Export them as an illustrated web page, a CSV, or markers for Premiere Pro.
- **Sound.** Drag the waveform, or nudge it by 1 or 10 frames. The video uses exactly that position.
- **Quick shares.** Save the current frame as a PNG, or the In and Out range as a GIF or a short MP4 with sound.
- **EXR passes.** View the layers inside multi-layer EXR files. Switch this on in Settings → Player. EXR files split into several parts, such as Blender 5.3’s multilayer files, don’t open yet.
- **Watch folder.** Cobalt adds renders once they stop changing. It can compile them too, or wait for you.
- **Command line.** Compile without opening the window. See the [examples](docs/guide.md#command-line-headless).
</details>

<p align="center"><img src="docs/images/formats.svg" width="100%" alt="Frames in: EXR, PNG, TIFF, DPX, JPEG, TGA, BMP and WebP. Video out: H.264, HEVC, AV1, VP9, ProRes, DNxHR, PNG in MOV and GIF."></p>

<details>
<summary>Every format and video setting</summary>
<br>

| | Choices |
| --- | --- |
| **Frames in** | `exr` `png` `tif` `tiff` `dpx` `jpg` `jpeg` `tga` `bmp` `webp` |
| **For sharing** | H.264, H.265 (HEVC), AV1, VP9, animated GIF |
| **For editing** | ProRes 422 Proxy to 4444 XQ, DNxHR LB to 444, lossless PNG in MOV |
| **Files** | MP4, MOV, MKV, WebM, MXF, GIF |
| **Graphics cards** | NVIDIA NVENC, Intel Quick Sync and AMD AMF, where the card supports the format |
| **Quality** | Constant quality or bitrate, two-pass, speed, profile, bit depth, colour detail |
| **Picture** | Size, crop or fit, colour space and range, LUT, transparency, background, opening slate, burn-in text |
| **Time** | Frame rate and conversion, missing frames, fades, holds on the first and last frame |
| **Files and folders** | Save location, name pattern, what to do when a file exists |
| **Experts** | Extra FFmpeg filters and arguments, and the full command before you start |
</details>

<p align="center"><img src="docs/images/keys.svg" width="100%" alt="J, K and L shuttle. Space plays. I and O set In and Out. N adds a note. W changes the compare view. Z is the loupe."></p>

<details>
<summary>Make it yours</summary>
<br>

- **Your keys.** Change any shortcut in Settings. The [guide](docs/guide.md) lists the standard ones.
- **Your colours.** 8 dark and 4 light themes, with any accent colour. Cobalt can follow Windows between light and dark.
- **Your size.** Make the whole interface larger or smaller, and turn animations down or off.
- **Help inside.** Press `F1` and search the built-in guide.
</details>

## Install

Download **CobaltSetup** from the [latest release](https://github.com/Suraj-az/Cobalt/releases/latest) and run it. Then drop a folder of frames on Cobalt and press **Start queue**. Cobalt tells you when there’s an update.

<details>
<summary>Windows says “Windows protected your PC”?</summary>
<br>

Cobalt does not yet have an Authenticode publisher signature. Download Setup from this project's GitHub releases and check the published hash. If antivirus reports a threat, leave the file blocked and report the detection privately through [Security](SECURITY.md).

Every release lists the SHA-256 checksum of its setup. To compare it with your download, run this in PowerShell:

```powershell
Get-FileHash .\CobaltSetup-*.exe
```
</details>

## Build it yourself

You need 64-bit Windows with .NET Framework 4.8. The compiler comes with Windows.

```powershell
git clone https://github.com/Suraj-az/Cobalt.git
cd Cobalt
powershell -ExecutionPolicy Bypass -File tools\fetch-deps.ps1
powershell -ExecutionPolicy Bypass -File build.ps1
```

This makes the installer, `build\Cobalt.exe`.

<details>
<summary>How it’s built</summary>
<br>

Cobalt is written in C# with WPF. [FFmpeg](https://ffmpeg.org) reads the frames and makes the videos. Each release also has the source of the FFmpeg build inside Setup.

Cobalt goes online for one thing: once a day it asks GitHub for the latest version. You can switch that off in Settings → About.
</details>

[Contributing](CONTRIBUTING.md) · [Architecture](docs/architecture.md) · [Testing](docs/testing.md) · [Report a bug](https://github.com/Suraj-az/Cobalt/issues/new) · [Report a security problem](SECURITY.md)

## Support Cobalt

Cobalt is free and open source. If it saves you time on your renders, you can buy me a coffee. Thank you!

<a href="https://buymeacoffee.com/suraj.az"><img src="src/coffee.png" height="48" alt="Buy me a coffee"></a>

<br>

<p align="center"><img src="docs/images/cobalt.svg" width="28" alt=""><br><br><sub><a href="LICENSE">GPL-3.0 or later</a> · <a href="THIRD-PARTY.md">Parts it’s built on</a></sub></p>
