# Home Assistant Windows Companion

A community-built Windows companion for Home Assistant. It runs a Windows service for sensor reporting and a separate tray app for user-session controls. This project is independent and is not affiliated with or endorsed by the Home Assistant project.

## Status

**Version 0.2.0 Preview 1 is an early preview. There is no stable release yet.** The current Windows release build has zero warnings/errors, 138 automated C# tests and 13 charging-blueprint tests passing. The validation report describes additional native Windows and Home Assistant checks, plus what remains untested.

The preview includes a 43-entity sensor catalog, charging blueprints, Home Assistant direct and MQTT transports, notifications, permission-gated PC/media commands, local command presets, push-to-talk Assist, and an offline Windows installer. Advanced temperatures, fan speeds and hardware power readings depend on a supported local provider and explicit consent.

## Install

Download the [Windows x64 setup installer (164 MiB)](https://github.com/the-build-guild/home-assistant-windows-companion/releases/download/v0.2.0-preview.1/HomeAssistantWindowsCompanion-0.2.0-Setup.exe) and verify its [SHA-256 file](https://github.com/the-build-guild/home-assistant-windows-companion/releases/download/v0.2.0-preview.1/HomeAssistantWindowsCompanion-0.2.0-Setup.exe.sha256) before running it. This preview is unsigned, so Windows may show a publisher warning. Approve UAC; administrator access registers the boot service and protects its files. Setup creates a standard-user tray task at sign-in.

Open **Windows Companion** from Start. In **Connections**, enter your Home Assistant URL and long-lived token, select Direct or MQTT, and save. Credentials are stored locally using Windows DPAPI. Review **Permissions** before enabling PC controls, microphone, or advanced sensors. The charging blueprint is not enabled automatically. Exit the tray app before upgrading or uninstalling. Windows Installed apps removes the program while retaining encrypted settings; remove the Home Assistant device separately if desired.

This installer is a preview. Its full install/upgrade/uninstall lifecycle has not completed acceptance testing. Preserve your existing working installation and settings until that testing is complete.

## Screenshots

Screenshots show the current Windows app build. The overview image is limited to the app header and tabs; screenshots avoid the Connections page and live sensor readings.

![Home Assistant Windows Companion app header and logo](assets/screenshots/branding.png)

| Push-to-talk Assist | Local command presets |
| --- | --- |
| ![Push-to-talk Assist](assets/screenshots/assist.png) | ![Local command presets](assets/screenshots/commands.png) |

## Features

- Windows boot service and separate non-elevated tray/settings app.
- App colors follow the Windows light/dark app preference; tray icons adapt to the Windows taskbar theme.
- Home Assistant direct Mobile App connection and MQTT discovery.
- Battery, CPU, memory, storage, network, GPU and other available readings with explicit status metadata.
- Charging and PC-command Home Assistant blueprints.
- Opt-in notifications, media controls, lock/sleep/restart/shutdown, local command presets, and push-to-talk Assist.
- Encrypted local settings, bounded command handling, crash recovery, and sanitized diagnostics.

## Build from source

On Windows x64, install the .NET 10 SDK and Python dependencies, then run:

```powershell
python -m pip install -r scripts/requirements-dev.txt
scripts\Build.ps1
```

Use `scripts\Build.ps1 -Publish` to create the self-contained app package. Use `scripts\Build-Installer.ps1` to build the native installer. See the [user guide](docs/user-guide.md), [development guide](docs/development.md), [architecture](docs/architecture.md), [sensor catalogue](docs/sensors.md), [validation report](docs/validation.md), and [distribution notes](docs/distribution.md).

## Privacy and contributions

Never commit Home Assistant URLs, access tokens, webhook identifiers, MQTT credentials, local logs, or machine-specific information. Read [AGENTS.md](AGENTS.md) and [CLAUDE.md](CLAUDE.md) before contributing. Use issues for bugs and feature requests; provide sanitized reproductions and test results, never raw settings or logs.
