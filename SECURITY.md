# Security

Please use [GitHub private vulnerability reporting](https://github.com/Suraj-az/Cobalt/security/advisories/new) for security issues affecting the current stable release. Include your Windows version, Cobalt version, reproduction steps and expected behavior. Remove render paths, client names, notes and personal data. Keep sensitive reports out of public issues.

Download installers from the [official releases](https://github.com/Suraj-az/Cobalt/releases). Compare SHA-256 hashes before installation. Setup is unsigned. Automatic checks contact GitHub for a signed update notice. Downloads require a separate click and are checked against the signed digest. Cobalt opens a verified installer only when you press Install now. Setup downloads FFmpeg from a fixed GitHub release and refuses a file whose SHA-256 digest differs.

Only use trusted media and presets. Review custom FFmpeg filters and extra arguments before compiling. Diagnostic logs may contain local paths. Use Save diagnostics under Settings → Activity for a reduced report.
