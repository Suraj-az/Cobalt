# Release engineering

Use a clean Windows x64 checkout. Run the commands from the repository root in Windows PowerShell 5.1. Keep signing material outside the repository.

1. Set `AppEnv.Version` to three numeric components. Update `CHANGELOG.md`, which is embedded in setup and Settings. Build using the pinned dependencies in the README.
2. Test the installer on a disposable Windows account, including a fresh install, upgrade, repair, uninstall, shortcuts and Explorer integration. Check Queue, Player and all Settings pages at different interface scales. Verify an actual encode with FFprobe.
3. Name the installer `CobaltSetup-X.Y.Z.exe`. Sign the release notice with the existing project key. The signature covers the exact version, byte count and SHA-256 digest of setup. It is separate from Windows Authenticode.
4. Tag the tested commit `vX.Y.Z`. Prepare a stable GitHub release using the checklist below. Check the staged assets before publishing.
5. Compare downloaded assets with the originals, verify the notice with the public key in the app, and test manual and automatic checks. The updater follows GitHub's latest stable release. It ignores equal or older versions and never executes a download.

```powershell
# Set the path to an existing protected signing key outside the checkout.
$setup = Get-Item .\build\CobaltSetup-1.0.0.exe
.\tools\sign-release.ps1 -KeyFile $env:COBALT_RELEASE_KEY -Setup $setup.FullName -Out "$($setup.DirectoryName)\cobalt-update.txt"
```

## Release assets

- Upload **CobaltSetup-X.Y.Z.exe** and **cobalt-update.txt**. The installed updater uses both exact names. Put the installer link first in the release notes and include its SHA-256 digest.
- Keep the demo in the README. Skip the MP4 and separate LICENSE upload. Link to the tagged LICENSE in the notes. GitHub automatically creates the source ZIP and tarball.
- Place direct links to the corresponding dependency sources beside the installer link. For unchanged FFmpeg 9.1 builds, reuse the [existing archive](https://github.com/Suraj-az/Cobalt/releases/download/v1.0.0/ffmpeg-9.1.tar.xz). Verify the source matches the binaries and remains freely downloadable. Provide any additional required sources and build instructions. If a dependency changes or a link stops working, host the matching sources before publishing.

## Forks

Change `Release.Project`, all website links and the product identity before distributing a fork. Create a separate key with `tools\sign-release.ps1 -Initialize -KeyFile <absolute path>`. The command prints the public XML to embed in `Updates.cs`. Never commit the key file. Windows DPAPI protects it for the generating account. Keep a recovery plan for that account. Losing the key prevents installed builds from accepting new notices. To rotate, distribute a transition build verified by the old key first.
