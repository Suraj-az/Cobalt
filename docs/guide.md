# Using Cobalt

## Finding your way around

- **Queue**
  - Click the empty queue to browse, or drop files and folders. Fast MP4 selects an available H.264 GPU encoder or uses the CPU. You can also choose settings manually and save them as presets.
  - Ctrl-click to add individual rows, Shift-click to extend a range, or choose Select all. Moving, requeuing and removing act on the selection.
  - Enable estimates in Settings → Performance to measure a short test encode. Narrow windows have a Details button beside search.
  - Drag rows to change the order. Removing or clearing sequences can be undone (Ctrl+Z or the Undo button on the message).
  - Sequences that still look like they are being downloaded from the render farm (unfinished download files, empty frames, frames written seconds ago, new frames arriving) are marked "Still downloading?". Cobalt follows them, clears the mark when they settle, and asks before compiling one that is still incomplete.
  - Select a sequence to rename its video or send it to a different folder.
  - **Save videos to** switches the location for everything at once.
- **Player**
  - Drop frames or folders directly onto Player to queue the sequences and open the first match. Switch shots with the dropdown. Double-click a queue row to open it in Player.
    - **Proxy** builds a fast preview copy once (several workers in parallel) to speed up playback.
    - You can press Play while the preview is still being made. It plays the frames that are ready (the green line under the frame bar) and waits a moment if it catches up.
    - **Original** requests the source image when paused, subject to format and memory limits.
  - **J / K / L** shuttle like Premiere Pro: J backwards, L forwards, press again for 2x and 4x, K stops (hold K and tap J / L to step a frame). The speed menu plays at 0.25x to 2x without touching the compile frame rate.
  - **Diff** compares paused frames. **Compare with…** shows a second sequence side by side or as a draggable wipe (frames matched by frame number), e.g. v01 against v02.
  - **View tools** (top right of the picture): scroll to zoom around the cursor, drag to pan, double-click for Fit / 100%. R / G / B / A / Y show one channel; the magnifier button turns on a pixel loupe with colour values.
  - **EXR passes**: switch on in Settings › Player (off by default) to pick the pass (AOV) of multi-layer EXRs.
  - **Grid** shows every frame as a tile, like a contact sheet. Click a tile to jump to it. The grid follows playback, and S / M / L sets the tile size. Drag the gap beside it to resize it.
  - **Notes**: pin comments to frames (N). They stay with the sequence, show as yellow marks, and export as a review web page with pictures, a CSV, or Premiere Pro markers (FCP XML).
  - **Export**: the frame on screen as a full-size PNG, or the In / Out range as a GIF or a quick MP4 with sound.
  - Missing frames are marked red.
  - **In / Out** set the frame range that gets compiled.
  - **Add audio** lines up a sound file frame-accurately: drag the waveform or nudge it 1 or 10 frames. The compile uses exactly that position.
  - Default keys (these and the app-wide ones can all be changed in **Settings › Keyboard shortcuts**):

    | Key | Action |
    |---|---|
    | Space | Play / pause |
    | J / K / L | Backwards / stop / forwards (again for 2x, 4x) |
    | [ / ] | Slower / faster playback speed |
    | ← / → | Step one frame |
    | Shift+← / Shift+→ | Step ten frames |
    | Home / End | Jump to start / end |
    | I / O / Alt+X | Set In / Out, clear them |
    | ↑ / ↓ | Step one grid row |
    | Ctrl+G | Show / hide the grid |
    | F / 1 / = / - | Fit, 100%, zoom in, zoom out |
    | Z | Pixel loupe |
    | C / R / G / B / A / Y | All colours, red, green, blue, alpha, brightness |
    | W | Compare: side by side / wipe |
    | N, Shift+N | Add a note, next note |
    | Ctrl+Shift+S / G / M | Save frame PNG / GIF / quick MP4 |

- **Settings**: categories on the left, including **Player** (EXR passes) and **Keyboard shortcuts** (click a shortcut and press new keys). Appearance has:
  - Dark / Light / Match Windows mode.
  - 8 dark themes (Midnight is the default) and 4 light themes (Daylight is the default).
  - Accent colours or your own hex colour.
  - Interface size.
  - Animations: Full, Subtle or Off.
  - **Guide**, **Activity**, **Changelog** and **About** are in the Settings sidebar. F1 opens the guide and Ctrl+4 opens activity.

## Delivery and automation

- Fast MP4 tests H.264 hardware encoders and falls back to software. For a custom output choose a format, frame rate, size and quality, then save a preset. Unsupported choices appear last.
- Expand the advanced sections to control frame range, missing-frame handling, scaling, color tags, LUTs, timecode, burn-in, audio and expert FFmpeg arguments. Review the generated command before using custom arguments.
- Use the row menu to pin settings, add another delivery, check frame health or schedule a job. Search filters the list. All enabled jobs still compile.
- Set up a watch folder to import renders as they settle. Leave automatic compilation off if you want to review each job first. Queue recovery restores jobs disabled for review.
- Under Settings → FFmpeg & system, enable Explorer commands to scan selected files, folders or the folder background. Windows 11 may show them under Show more options.
- Under Settings → About, check for updates, open the repository or review the changelog. Update now downloads the new version. Install now closes Cobalt and opens Setup.

## Command line (headless)

Use the installed executable for these examples.

```
Cobalt.exe -Cli -Path "D:\Renders" -Recurse
Cobalt.exe -Cli -Path "D:\Renders\Shot010" -Preset "Fast MP4" -OutDir "D:\Out"
```

Progress is printed to the console that started it. The exit code is the number of failed sequences, or 2 if FFmpeg or the preset is missing. Cobalt.exe is a windowed program, so in `cmd` use `start /wait Cobalt.exe -Cli ...` if a script needs to wait for it. PowerShell waits by itself when you add `| Out-Null`, or use `Start-Process -Wait`.
