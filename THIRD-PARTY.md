# Third-party notices

## FFmpeg and FFprobe

Cobalt launches these programs as separate processes. The installer contains unmodified files from [BtbN's FFmpeg 9.1 build of 30 November 2026](https://github.com/BtbN/FFmpeg-Builds/releases/tag/autobuild-2026-11-30-12-45), `ffmpeg-n9.1-7-gb19b76de55-win64-gpl-shared-9.1.zip`: `ffmpeg.exe`, `ffprobe.exe` and the seven FFmpeg libraries they use. Copyright © the FFmpeg developers and respective contributors. This build is under the GNU General Public License version 3 or later. The license text is saved as `bin/FFmpeg-LICENSE.txt` in the installation directory.

**Source:** [Cobalt-FFmpeg-Sources.zip](https://github.com/Suraj-az/Cobalt/releases/download/v1.1.0/Cobalt-FFmpeg-Sources.zip) has the source of FFmpeg and of every library built into it, such as x264 and x265, at the versions used, with the build scripts and patches. Its `README.txt` lists each one with its address and commit. Each library's license is in its archive.

- [FFmpeg project](https://ffmpeg.org/) · [Build project](https://github.com/BtbN/FFmpeg-Builds)
- `build.ps1` pins the hash of each file. Run the installed `ffmpeg -buildconf` for the configuration.
- `tools/collect-sources.py` made the source archive and can make it again.
- Anyone who passes the installer on also takes on the GPL's source requirements.

## Artwork

The Buy Me a Coffee button identifies [Buy Me a Coffee](https://buymeacoffee.com/). Its branding belongs to its respective owner. The demo sequence was created in Blender for Cobalt.
