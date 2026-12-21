# Contributing

Start with the [build instructions](README.md#build-from-source) and [architecture](docs/architecture.md). Open a focused issue with the Cobalt version, Windows version, expected result and minimal reproduction steps. Use synthetic frames and redact personal paths. Report vulnerabilities [privately](SECURITY.md).

- Branch from main and keep each pull request focused.
- Target C# 5 and .NET Framework 4.8. Run `python tools/fields.py` after changing named controls.
- Keep hover help, the in-app Guide and the user guide consistent. Include light and dark screenshots for visual changes.
- Explain how you tested the change. See [testing](docs/testing.md) for available checks.
- Keep generated binaries, local data, private media and signing keys out of commits.

Contributions are under the project's GPL-3.0-or-later license.
