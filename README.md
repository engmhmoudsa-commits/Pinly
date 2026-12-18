<p align="center">
  <img src="assets/Pinly.svg" width="76" height="76" alt="Pinly pin icon">
</p>
<h1 align="center">Pinly</h1>
<p align="center">Keep a window on top with a pin beside its title-bar controls.</p>
<p align="center">
  <strong><a href="https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.6/Pinly-1.0.0-beta.6-Portable-x64.zip">Download for Windows · Portable ZIP</a></strong>
  &nbsp;·&nbsp;
  <a href="https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.6/Pinly-1.0.0-beta.6-Setup-x64.msi">MSI installer</a>
</p>
<p align="center">Windows x64 · Unsigned beta · <a href="https://github.com/engmhmoudsa-commits/Pinly/releases/tag/v1.0.0-beta.6">Release notes</a></p>

## Quick start

1. Extract the Portable ZIP and run `Pinly.exe`. The MSI installer adds a Start menu shortcut.
2. Click the pin next to the minimize, maximize, and close buttons to keep the window on top.
3. Click it again to unpin. The window stays in front until you select another one.

If the pin is missing, choose **Pin a window** from the tray icon beside the clock. Settings include an optional `Ctrl + Alt + P` shortcut and automatic startup at sign-in.


Requires Windows 10 version 1809 or later, x64, with .NET Framework 4.8 or later. Tested on Windows 10 22H2. Windows 11 testing is pending. Pinly works offline and keeps its settings in `%LOCALAPPDATA%\Pinly\State`.

## بالعربي

ثبّت أي نافذة مؤهلة فوق غيرها بضغطة على الدبوس بجوار أزرارها. اضغطه مرة ثانية لفك التثبيت، وتبقى النافذة في الأمام إلى أن تختار نافذة أخرى. فك ضغط النسخة المحمولة وشغّل `Pinly.exe`. إذا غاب الدبوس عن نافذة، اختر **تثبيت نافذة** من قائمة الأيقونة بجانب الساعة. تقدر تختار العربية وتشغيل Pinly عند تسجيل الدخول من الإعدادات.

## Build and test

Use PowerShell 7 and Visual Studio Build Tools with Windows Roslyn. The build uses .NET Framework 4.8 reference assemblies when available. You can set `PINLY_CSC` to the path of `csc.exe` to override compiler discovery.

```powershell
pwsh -NoProfile -File .\scripts\Build.ps1 -Tests
& .\.build\Pinly.Tests.exe
```

Packages are written to `Release`. Use `-SkipInstaller` to build without the MSI. Run the UI tests on a desktop where a separate Pinly instance is inactive.

[Changelog](CHANGELOG.md) · [Known limitations](docs/LIMITATIONS.md) · [Tests](docs/TESTS.md) · [Performance](docs/PERFORMANCE.md) · [Architecture](docs/ARCHITECTURE.md)
