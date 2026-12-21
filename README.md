<p align="center"><img src="docs/images/cobalt-82b8092f.webp" width="100%" alt="Cobalt playing a 72-frame 3D render with a thumbnail strip and timeline."></p>

<p align="center">
<a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0%2B-blue" alt="GPL 3.0 or later"></a>
<a href="#install"><img src="https://img.shields.io/badge/platform-Windows-blue" alt="Windows"></a>
<a href="#build-from-source"><img src="https://img.shields.io/badge/C%23-WPF-blue" alt="C# and WPF"></a>
<a href="https://github.com/Suraj-az/Cobalt/releases/latest"><img src="https://img.shields.io/github/v/release/Suraj-az/Cobalt?label=release&color=blue" alt="Latest release"></a>
<a href="https://buymeacoffee.com/suraj.az"><img src="https://img.shields.io/badge/donate-Buy%20Me%20a%20Coffee-ffdd00" alt="Buy Me a Coffee"></a>
</p>

<p align="center"><a href="#install">Install</a> · <a href="#review-a-shot">Player</a> · <a href="#compile-a-batch">Queue</a> · <a href="docs/guide.md">Guide & shortcuts</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="#support-cobalt">Support</a></p>

<table align="center"><tr>
<td width="245" align="center"><b>Frame by frame</b><br><sub>Review, compare and annotate renders</sub></td>
<td width="245" align="center"><b>GPU or CPU</b><br><sub>NVENC, Quick Sync, AMF and software</sub></td>
<td width="245" align="center"><b>Local processing</b><br><sub>Setup adds FFmpeg for you</sub></td>
</tr></table>

# Cobalt

Drop a single numbered frame into **Player** to see the whole shot. Drop a folder of renders to queue every sequence and preview the first. Compare revisions, line up audio and turn a batch of shots into videos without leaving the app.

## Install

1. Download **CobaltSetup** from the [latest release](https://github.com/Suraj-az/Cobalt/releases/latest) and run it on 64-bit Windows 10 or 11 with .NET Framework 4.8.
2. Press **Install**. Setup downloads FFmpeg (114 MB) from [its publisher](https://github.com/GyanD/codexffmpeg/releases/tag/9.1) and checks it before use. Then choose the shortcuts you want. Start menu and Explorer scans are selected by default. Desktop, launch at sign-in and background mode are optional.
3. Open Cobalt, add a folder, set the render frame rate, and choose **Fast MP4**. Check the save location and press **Start queue**.

Setup installs for your Windows account. The installer has no Authenticode publisher signature, so Windows may display a warning. Compare the SHA-256 hash with the release notes before running a download. If a security tool flags a file, leave it blocked and [report it privately](SECURITY.md).

<details><summary>Verify the installer in PowerShell</summary>

Run this in your download folder, substituting your release number.

```powershell
Get-FileHash .\CobaltSetup-1.0.0.exe -Algorithm SHA256
```
</details>

**No internet on that PC?** Save [ffmpeg-9.1-essentials_build.zip](https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip) next to Setup, under that name. Setup uses it and downloads nothing.

**Updates** are in Settings → About. Cobalt asks GitHub for the latest version once a day unless you turn this off. **Update now** downloads and verifies the installer, and **Install now** closes Cobalt and opens it. FFmpeg is only downloaded again when Cobalt needs a different build. Your renders stay on your computer.

## Review a shot

<img src="docs/images/player.webp" width="100%" alt="Player in dark mode with the frame grid, source image, filmstrip and audio lane">

| Task | How |
| --- | --- |
| Scrub a long sequence | Start with Proxy and play while the cache fills. Switch to Original for closer inspection. |
| Check timing | Press Space, step with ← and →, or shuttle with J, K and L. Set In and Out with I and O. |
| Compare revisions | Choose a second shot. Use a wipe, side-by-side view or paused frame difference. |
| Inspect pixels | Zoom, pan, magnify a point, isolate RGB, alpha or luminance, or enable experimental multilayer EXR passes. |
| Mark changes | Press N for a frame note or Shift-click to pin a location. Export illustrated HTML, CSV or XML markers. |
| Add sound | Drag the waveform or nudge it by one or ten frames. |
| Share a detail | Export a full-size PNG, a GIF or a short MP4 from the selected range. |

## Compile a batch

<img src="docs/images/empty.webp" width="100%" alt="Queue with folder import, Fast MP4 and output controls">

- **Find sequences.** Scan nested folders, browse for frames, or right-click files, folders or blank space in Explorer. Windows 11 may place the command under **Show more options**. Adjust the default five-frame folder minimum in Settings.
- **Check the render.** Identify gaps, incomplete downloads and duplicate numbers. Check frame health, export issues and select the latest version of a shot.
- **Organize deliveries.** Search the queue, select a range with Shift or individual shots with Ctrl, reorder, undo, pin settings, schedule jobs or create several outputs from one source. Filtering leaves enabled jobs active.
- **Choose a format.** Fast MP4 chooses a tested H.264 hardware encoder or falls back to CPU. Save custom presets. Unsupported options appear last.
- **Control the picture.** Set size, cadence, quality, bitrate, fades, holds, color space, transparency, opening slate, LUTs and burn-in. Inspect the FFmpeg command before encoding.
- **Automate repeat work.** Watch a folder, configure file naming and collision rules, limit parallel encodes, verify outputs and restore a saved queue with jobs disabled.

| Input and output | Options |
| --- | --- |
| Numbered frames | PNG, EXR, JPEG, TIFF, TGA, DPX, BMP and WebP |
| Video | H.264, HEVC, AV1, VP9, ProRes, DNxHR, PNG in MOV and animated GIF |
| Hardware | NVIDIA NVENC, Intel Quick Sync and AMD AMF where supported |

## Learn the controls

Press **F1** to search the built-in Guide. Customize shortcuts, themes, interface size, preview storage and logging under Settings. Open **Activity** with Ctrl+4 for a job log.

<details><summary>See the built-in Guide</summary>
<img src="docs/images/guide.webp" width="100%" alt="The searchable Guide inside Settings">
</details>

[Full guide and keyboard shortcuts](docs/guide.md) · [Command-line examples](docs/guide.md#command-line-headless) · [Report a bug](https://github.com/Suraj-az/Cobalt/issues/new)

## Build from source

On Windows x64, use Windows PowerShell with .NET Framework 4.8.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

This builds `build\Cobalt.exe`, the installer. `tools\fetch-deps.ps1` downloads the pinned FFmpeg archive for the tests and for `build.ps1 -Bundle`. Cobalt uses C# and WPF with the Windows .NET Framework compiler.

[Contributing](CONTRIBUTING.md) · [Architecture](docs/architecture.md) · [Testing](docs/testing.md) · [Release process](docs/releases.md)

## License

Cobalt is free software under the [GNU General Public License version 3](LICENSE) or any later version. See [third-party notices and sources](THIRD-PARTY.md) for the media tools and support artwork.

## Support Cobalt

If Cobalt saves you time reviewing renders, [buy me a coffee](https://buymeacoffee.com/suraj.az) or share a workflow that would make the next release more useful.

<a href="https://buymeacoffee.com/suraj.az"><img src="src/coffee.png" height="44" alt="Buy Me a Coffee"></a>
