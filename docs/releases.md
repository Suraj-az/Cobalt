# Release engineering

Use a clean Windows x64 checkout. Run the commands from the repository root in Windows PowerShell 5.1. Keep signing material outside the repository.

1. Set `AppEnv.Version` to three numeric components. Update `CHANGELOG.md`, which is embedded in setup and Settings. Run `tools\fetch-deps.ps1`, then `build.ps1`.
2. Test the installer on a disposable Windows account, including a fresh install, an upgrade, repair, uninstall, shortcuts and Explorer integration. Check Queue, Player and all Settings pages at different interface scales. Verify an actual encode with FFprobe.
3. Make the source archive for the FFmpeg build in the installer. It reads the pinned versions from the build scripts, so it stays the same until the build changes. After changing the FFmpeg build, update the pins in `fetch-deps.ps1`, `build.ps1`, `MediaTools.cs` and at the top of `collect-sources.py`, and compare its library list with `ffmpeg -buildconf`.

```powershell
python -I tools\collect-sources.py build\sources build\Cobalt-FFmpeg-Sources.zip
```

4. Start with the signed notice on current `main`. Run the offline update checks on the tested build. Stage the installer with the existing project key. The signature covers version, byte count and SHA-256 digest. It is separate from Windows Authenticode.

```powershell
$version = Read-Host 'Tested version X.Y.Z'
$stage = ".\build\release-$version"
$setup = ".\build\CobaltSetup-$version.exe"
.\tools\test-updates.ps1 -Build $setup
.\tools\prepare-release.ps1 -KeyFile $env:COBALT_RELEASE_KEY -Setup $setup
```

5. Tag the tested commit `vX.Y.Z`. Upload the contents of `$stage\assets` and `Cobalt-FFmpeg-Sources.zip` to the stable GitHub release. Put the installer link first in the release notes and include its SHA-256 digest. Check the links and files before publishing.
6. After publishing, download the installer from the versioned release URL. Check its size and hash against the staged notice. Compare any uploaded notice byte for byte with the staged original.
7. Only once setup is accessible, run the following from an up-to-date checkout of `main` with the staged files available.

```powershell
Copy-Item -LiteralPath "$stage\cobalt-update.txt" -Destination .\.github\cobalt-update.txt
.\tools\test-updates.ps1 -Build $setup
```

8. Commit and publish only the changed notice on `main`, then sync development branches. Leave the tested tag in place. Check the [raw notice](https://raw.githubusercontent.com/Suraj-az/Cobalt/main/.github/cobalt-update.txt) against the staged file after caches refresh. Test manual and automatic checks, including download verification. Setup only starts when the user presses Install now.

## Release assets

- The first stable release after 1.0.0 includes **CobaltSetup-X.Y.Z.exe** and **cobalt-update.txt**. The staging script uses the previous repository notice to detect this transition. Keep the release copy attached for 1.0.0 clients and publish the identical repository copy as described above.
- Subsequent releases upload the installer and `Cobalt-FFmpeg-Sources.zip`. Keep updating the repository notice for each stable release. Users still running 1.0.0 after the transition will need to install a recent release manually once. Mention this in the release notes.
- Keep the demo in the README. Skip the MP4 and separate LICENSE upload. Link to the tagged LICENSE in the notes. GitHub automatically creates the source ZIP and tarball.
- Every release with an installer needs `Cobalt-FFmpeg-Sources.zip` next to it, for as long as the installer can be downloaded. FFmpeg and libraries such as x264 and x265 are under the GPL, which asks for the source of everything in the program. Link it in the notes. See [third-party notices](../THIRD-PARTY.md).

## Forks

Change `Release.Repository`, the default branch in the notice URL, the test URLs, all website links and the product identity before distributing a fork. Create a separate key with `tools\sign-release.ps1 -Initialize -KeyFile <absolute path>`. The command prints the public XML to embed in `Updates.cs`. Never commit the key file. Windows DPAPI protects it for the generating account. Keep a recovery plan for that account. Losing the key prevents installed builds from accepting new notices. To rotate, distribute a transition build verified by the old key first.
