# Third-party notices

## FFmpeg and FFprobe

Cobalt launches these programs as separate processes. The Cobalt installer does not contain them. During installation, Setup downloads the unmodified Windows x64 archive of [Gyan's FFmpeg 9.1 essentials build](https://github.com/GyanD/codexffmpeg/releases/tag/9.1) from its publisher, checks its SHA-256 digest and installs `ffmpeg.exe`, `ffprobe.exe` and the license. Copyright © the FFmpeg developers and respective contributors. The GPLv3 license text is saved as `bin/FFmpeg-LICENSE.txt` in the installation directory.

- [FFmpeg project](https://ffmpeg.org/) · [FFmpeg 9.1 source](https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz) · [Build project](https://github.com/GyanD/codexffmpeg)
- Download the source from the FFmpeg 9.1 link above. The SHA-256 digest of `ffmpeg-9.1.tar.xz` is `1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433`.
- See `src/MediaTools.cs` for the archive URL, its SHA-256 pin and the hash of each installed file. Run the installed `ffmpeg -buildconf` for the exact configuration.
- The [Windows archive](https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip) includes `README.txt` with the build configuration and external library versions. It identifies [FFmpeg commit 74e4393595](https://github.com/FFmpeg/FFmpeg/commit/74e4393595cf2b5857f0da925c4e0dd74ea306e5). The FFmpeg source archive does not include the separate implementations of libraries such as x264 and x265.
- `build.ps1 -Bundle` makes an installer that contains these files. Anyone who passes that installer on distributes the binaries and takes on the GPL's source requirements for FFmpeg and every library built into it.

## Artwork

The Buy Me a Coffee button identifies [Buy Me a Coffee](https://buymeacoffee.com/). Its branding belongs to its respective owner. The demo sequence was created in Blender for Cobalt.
