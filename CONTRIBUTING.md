# Contributing to Pinly

Open a focused issue with the Pinly version, Windows build, installation type, and steps to reproduce. Use a blank test window for screenshots. Keep file paths, usernames, and window contents out of public reports.

Before proposing a code change, build with PowerShell 7 and Visual Studio Build Tools, then run `Pinly.Tests.exe` on an isolated Windows desktop. Use `Test-Packages.ps1` for artifact checks. Run the installer lab on a disposable Windows profile. Include an existing test result or an appropriate regression check with changes to window handling or release packages.

Use a dedicated branch and keep changes scoped to the report. Review the [Pinly Software License](LICENSE) and [third-party notices](THIRD_PARTY_NOTICES.md) before working with the source.
