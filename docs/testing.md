# Windows test workflow

For the optional isolated suite, start from the checkout root after running `tools\fetch-deps.ps1`.

~~~powershell
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File tools\test.ps1
~~~

Run in an interactive Windows session. Place the three pinned FFmpeg inputs in the main checkout’s bin folder. The tests extract and check the packaged copies. No download or installer is needed by the suite. A failure to create an inactive desktop stops the run. Never retry by launching tests on the active desktop while someone is working.

## Choose the right test

| Mode | Coverage and constraints |
| --- | --- |
| Headless, included | Compile standard and test builds, simulate simultaneous profiles and second launches, encode numbered synthetic frames and check the decoded order. |
| Hidden desktop, included | Verify the desktop of each window, navigate between pages, check that advanced settings are visible, cancel a modal prompt and seek in the player. Check fourteen PNGs for dimensions and pixel variation, including setup, completion, About, Changelog, Activity, the wide empty queue at 125% with a clickable drop area and a second populated queue capture in light mode at 125% application scale. Inspect the images for layout changes. |
| Quiet, default | At most two logical processors for the test job, below-normal priority, one screenshot process at a time. Skip hardware encoder probes, background proxy prebuild and estimates. Test settings disable sound, notifications, sleep prevention and post-queue actions. |
| Benchmark, opt in | Append `-Profile Benchmark` only when the machine is available for performance work. This permits normal scheduling, more encoder threads and startup GPU probes. It runs the same small fixture. |
| Interactive, separately scheduled | Check focus, physical shortcuts, drag and drop, real-time playback, audio, color and multi-monitor behavior only with an available desktop. Use disposable media and builds. |
| System integration | Use a disposable Windows environment for installers, registry changes, power actions and destructive tests. An inactive desktop shares the account and hardware. |

## Review the result

Each run gets a new `build\test\Test-*` directory. Check the process exit status, report.md, report.json and all images under shots. Keep test.log, images, command lines, markers and app logs private. Only the reports are designed for sharing. Check them before sending. Preserve failed artifacts until diagnosed.

The launcher samples window placement approximately every 100 ms. First window measures time to observation. Scan includes probing, activity detection and dispatch. Encode includes process startup and verification. Page times include the screenshot delay. Deltas use the most recent compatible passing run. Repeat on an idle machine before drawing performance conclusions. These checks do not establish playback frame rate or GPU throughput.

The normal build is compiled without test hooks. The instrumented build runs only in its run directory with its own portable data, temp folder, instance mutex and inbox. The two synthetic instances model second launches without contacting a live copy. Never install test builds. Use a fresh run for retries.

## Repeatable measurements

Run `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File tools\measure.ps1` from the checkout root with the pinned inputs available. This is a separate Quiet run on an inactive desktop. It generates 48-frame sequences at two resolutions, compares single playback with paired playback and concurrent encoding, and checks ordered decoded EXR frame hashes with one and two workers. Allow several minutes. Each run under `build\measure` contains local hardware information, decode.csv and results.csv.

Compare medians and ranges over the three runs of each case. The first preview at each resolution may need generation. Windows filesystem caches are left alone. Startup time ends at player navigation. Scan time is the average of ten additional scans. Seek time measures five synchronous calls, excluding presentation delay. Drops count missed decoded frames. Peak memory includes the process working set through the seeks. Encoder throughput is 144 frames divided by elapsed encoding time. Run without other benchmarks for comparable results.

## Extend or reuse

Use static check labels with Write-Check and pass elapsed milliseconds with -Duration. Register only synthetic, nonidentifying data. Increase the suite identifier in tools/test.ps1 when the fixture changes. For other Windows applications, copy [the standalone template](../tools/hidden-desktop/README.md) and supply a project test script. Configure application-specific profile isolation and notification suppression there.
