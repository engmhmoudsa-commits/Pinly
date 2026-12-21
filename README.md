<p align="center"><img src="assets/Pinly.svg" width="72" height="72" alt=""></p>
<h1 align="center">Pinly</h1>
<p align="center"><strong>Your windows. One click. Always on top.</strong></p>
<p align="center">
  <a href="https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.7/Pinly-1.0.0-beta.7-Portable-x64.zip"><strong>Download Portable ZIP</strong></a>
  · <a href="https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.7/Pinly-1.0.0-beta.7-Setup-x64.msi">MSI installer</a>
  · <a href="README.ar.md">العربية</a>
</p>
<p align="center">Public beta.7 · Unsigned · Windows x64</p>

![Pinly General settings in dark mode](site/assets/settings-en-dark.png)

**Updating from beta.6?** Open the beta.7 MSI. It upgrades the existing installation and preserves your settings and sign-in startup.

## Quick start

1. Extract the ZIP and open `Pinly.exe`. Find the tray icon beside the clock.
2. Click the pin beside the window controls to keep a window on top. Click again to release it.
3. If the pin is absent, choose **Pin a window** from the tray menu for an eligible window.

Pinly can keep several windows on top independently. The tray menu shows the pins under its control. Open Settings to change the language, appearance, excluded apps or sign-in startup.

## Compatibility and privacy

| Area | Status |
| --- | --- |
| Windows 10 1809 or later, x64 | Target platform. Windows 10 22H2 tested. |
| Windows 11 x64 | Not tested for this release. |
| .NET Framework | 4.8 or later. |
| Caption pin | A validated free title-bar area is required. The tray offers an alternative for eligible windows. |

Pinly works offline. It reads window metadata locally to position the pin and label tray items. Settings and recovery state remain in `%LOCALAPPDATA%/Pinly/State`. Windows may show a reputation warning for the unsigned public beta. Compare SHA-256 with the file published alongside the downloads.

[Compatibility matrix](docs/project/PINLY_COMPATIBILITY_MATRIX.md) · [Known limitations](docs/LIMITATIONS.md) · [Release files and hashes](https://github.com/engmhmoudsa-commits/Pinly/releases/tag/v1.0.0-beta.7)

## License

Pinly is freeware and source-available. Personal use and internal organizational use are free. Individuals can modify the source privately for personal use under the license. Download only from GitHub Releases or the official Pinly site. Maintained by `engmhmoudsa-commits`.

[License](LICENSE) · [Arabic translation](LICENSE_AR.md) · [Third-party notices](THIRD_PARTY_NOTICES.md) · [Official site](https://engmhmoudsa-commits.github.io/Pinly/)

## Build and contribute

Use PowerShell 7 and Visual Studio Build Tools with Roslyn. `VERSION` sets the build version. You can set `PINLY_CSC` to override compiler discovery.

```powershell
pwsh -NoProfile -File .\scripts\Build.ps1 -Tests
& .\.build\Pinly.Tests.exe
pwsh -NoProfile -File .\tests\Test-Packages.ps1
```

Run the UI tests on an isolated Windows desktop. Packages go to `Release`. Use `-SkipInstaller` for a build without MSI.

[Contributing](CONTRIBUTING.md) · [Security reporting](SECURITY.md) · [Changelog](CHANGELOG.md) · [Architecture](docs/ARCHITECTURE.md)
