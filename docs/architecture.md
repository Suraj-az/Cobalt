# Cobalt for developers

Cobalt is a C# WPF app for .NET Framework 4.8. It finds image sequences, builds FFmpeg commands, runs them and plays the frames back. See the [user guide](guide.md) for the main workflows.

## Rules that are easy to break

- **C# 5 only.** `build.ps1` uses the `csc.exe` that ships with Windows. No `$"..."`, `?.`, `nameof`, `out var`, tuple syntax or expression-bodied members. There is no SDK, project file or NuGet.
- **Source files have no BOM.** The build passes `/codepage:65001`. `build.ps1` itself does have one.
- **Keep each file's line endings.** They are mixed, and some C# strings span lines. Git stores files byte for byte.
- **Layouts are embedded.** Every `src\xaml\*.xaml` goes into the exe and is loaded with `XamlReader.Parse`, so there is no code-behind. After adding or renaming an `x:Name` in `Main.xaml`, run `python tools\fields.py`. It writes `src\UiFields.g.cs`.
- **`HelpData.g.cs` is now edited by hand.** Keep its search topics and tooltips in sync with the UI.
- **Slow work stays off the UI thread.** Use `Task.Run` and `ContinueWith(..., FromCurrentSynchronizationContext)`. `RunApp` sets the synchronization context first.
- **UI text is plain and friendly.** Hovering a setting shows the same text as the Guide, so a new setting needs an entry in `HelpData.g.cs`.

## Names that clash

| Name | What it is |
|---|---|
| `Conf` | static class with the settings defaults and file handling. In `MainUi`, `Settings` is the loaded `Hash` |
| `Args` | the parsed command line in `MainUi`. `Opt` is a combo box option |
| `Win` | the main window in `MainUi`. Use the alias `Win32` for `CobaltNative.Win` |
| `Path` | `Ui.Player.cs` needs `using Path = System.IO.Path` |

## Settings and folders

- Settings are a `Hash` (case-insensitive dictionary) saved by Cobalt's own JSON code, through a temporary file. Keep existing settings readable when adding new defaults.
- Setup contains a zip resource with the installed application. `MediaTools.cs` lists the FFmpeg files in it. `build.ps1` checks each against a pinned hash. Each file is staged by exact name. The installer rolls back replaced files on a deployment failure.
- Only the application under %LOCALAPPDATA%\Programs\Cobalt runs the normal UI or CLI. The test harness uses temporary storage. Production reads only the installed bin directory for video tools.
- Installed copies share the handoff folder %TEMP%\Cobalt\installed-inbox. Setup has no queue mutex.
- Uninstall may delete only files that Cobalt made and shortcuts that point into the install folder.

## Player

`FrameEngine` plays from a cache of proxy JPGs made by several FFmpeg processes in parallel. Playback works while the cache is still being built.

FFmpeg 9 dropped the EXR `apply_trc` option, so linear to sRGB goes through `zscale`. Reading alpha from float EXRs needs `format=rgba,alphaextract`.

## Building and testing

| Command | What it does |
|---|---|
| `tools\fetch-deps.ps1` | downloads the pinned FFmpeg build to `build\deps` |
| `build.ps1` | writes `build\Cobalt.exe`, the installer with FFmpeg inside |
| `tools\collect-sources.py` | collects the source of that FFmpeg build and its libraries for a release |
| `build.ps1 -UpdateApp` | also replaces a local setup copy in the checkout root and keeps a backup |
| `tools\test.ps1` | runs on an inactive Windows desktop, builds to a unique `build\test\Test-*` folder, encodes a small sequence, and draws the main pages to PNG |

See the [test workflow](testing.md) for profiles, reports and coverage. The [reusable desktop launcher](../tools/hidden-desktop/README.md) checks window placement for each page. The suite runs pages sequentially and retains logs and images per run. Start it from an interactive Windows session. If desktop creation fails, the test stops.

Useful switches and environment variables:

- `-Cli -NoInstall -Path X -OutDir Y` encodes without a window. The exit code is the number of failed sequences.
- `-Screenshot out.png -ScreenshotPage <page>` draws a page off-screen. It skips the single-instance check and never saves settings. Pages: `queue`, `player`, `log`, `guide`, and `settings:` followed by `general`, `appearance`, `performance`, `player`, `shortcuts`, `scan`, `watch`, `logs` or `system`.
- `COBALT_SHOT_WAIT` (seconds) sets when the picture is taken. `COBALT_SHOT_SETUP=install` draws a setup page. Separate several with commas: `install`, `update`, `repair`, `newer`, `remove`, `progress`, `done`, `updated`, `removed`, `error`, `news` and `opening:<seconds>`.
- The other `COBALT_SHOT_*` variables drive the Player. `src\Ui.Test.cs` lists them.
- `COBALT_DEBUGLOG=<file>` writes the log to a file. `COBALT_TEST_SAVEDIR=<folder>` skips the save dialogs.
- To call internal code from PowerShell, load the exe with `[Reflection.Assembly]::LoadFrom`. `Add-Type` rejects an exe.
- To click real buttons, use UI Automation and filter on the control type Button. Some card titles have the same text as their button.

`Motion.cs` holds the shared movement: rising pages, gliding navigation bars, the opening mark and the confetti. It follows the Animations setting and turns off when Windows animation effects are off.

The isolated suite exercises payload extraction, rollback, CPU encoding, player exports and UI state. Live Windows registration, uninstallation and hardware-specific behavior need separate checks.

## Releases and updates

AppEnv.Version in src/Settings.cs drives the assembly, installer and in-app version. Source releases use a v-prefixed tag. Both update checks read `.github/cobalt-update.txt` from the raw contents of main. A failed HTTP request or timeout can fall back to the latest release asset during migration. An invalid notice fails verification without retrying another source. The app verifies the signature with the embedded public key and compares three numeric version components. The user can disable startup checks under Settings → About. Files are downloaded only on request. They are validated after the download and again before Cobalt closes and starts Setup with `-Update`. See [release engineering](releases.md).
