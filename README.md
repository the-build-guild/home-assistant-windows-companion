# Home Assistant Windows Companion

# Home Assistant Windows Companion

A community-built Windows companion for Home Assistant. It runs a Windows service for reliable sensor reporting and a separate tray app for user-session controls. This project is independent and is not affiliated with or endorsed by the Home Assistant project.

## Project status

**Version 0.2.0 is an early preview under active development. There is no stable release yet.** The repository is public so the implementation and plans can be reviewed; preview builds are unsigned and are not yet ready for general release.

The current implementation includes a 43-entity sensor catalog, battery charging automation blueprints, Home Assistant direct and MQTT transports, notifications, opt-in PC/media commands, custom command presets, and push-to-talk Assist integration. Advanced temperatures, fan speed, and power readings depend on a supported local hardware provider and explicit user consent.

The current branch has passed a Windows release build, 138 automated C# tests, and 13 charging-blueprint tests. The installer and icon work is in [draft PR #8](https://github.com/the-build-guild/home-assistant-windows-companion/pull/8); sensor work is in [draft PR #7](https://github.com/the-build-guild/home-assistant-windows-companion/pull/7), and the baseline implementation is in [draft PR #1](https://github.com/the-build-guild/home-assistant-windows-companion/pull/1). These changes are not merged into `main` yet.

No GitHub release has been published. Installation, upgrade, and uninstall through the new installer still need verification. Real microphone/Assist, physical charger switching, power actions, production MQTT credentials/TLS, long-duration endurance, and broader hardware testing also remain open. See the [validation report](docs/validation.md) and [open issues](https://github.com/the-build-guild/home-assistant-windows-companion/issues).

## Features

- Windows boot service and separate, non-elevated tray/settings app.
- Home Assistant direct Mobile App connection and MQTT discovery.
- Battery, CPU, memory, disk, network, GPU, and other supported sensor readings, with explicit availability metadata.
- Charging and PC-command blueprints for Home Assistant.
- Permission-gated notifications, media controls, lock/sleep/restart/shutdown, and local custom-command presets.
- Push-to-talk Assist with optional spoken replies.
- Encrypted local settings, bounded command handling, crash recovery, and diagnostic output designed to omit credentials.

Controls are opt-in. The charging blueprint is not enabled automatically. Do not use preview software for unattended power or charger control until you have reviewed and supervised the configuration.

## Build from source

On Windows x64, install the .NET 10 SDK and Python development dependencies, then run:

```powershell
python -m pip install -r scripts/requirements-dev.txt
scripts\Build.ps1
```

To publish the self-contained Windows package, run `scripts\Build.ps1 -Publish`. The native installer prototype can be built with `scripts\Build-Installer.ps1` after installing the pinned Inno Setup compiler. See the [development guide](docs/development.md), [user guide](docs/user-guide.md), [architecture](docs/architecture.md), [sensor catalogue](docs/sensors.md), and [distribution notes](docs/distribution.md).

## Privacy and security

Never commit Home Assistant URLs, access tokens, webhook identifiers, MQTT credentials, local logs, or machine-specific information. Read [AGENTS.md](AGENTS.md) and [CLAUDE.md](CLAUDE.md) before contributing. The application stores credentials locally using Windows protection; tests use synthetic data.

## Contributing

Use issues for bugs and feature requests, and pull requests for changes. Include the problem, behavior, validation performed, and remaining limitations. Do not attach raw logs or deployment settings; provide a sanitized reproduction instead.
