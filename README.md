# Home Assistant Windows Companion

An independent, native Windows companion for Home Assistant. This is a community project and is not affiliated with or endorsed by the Home Assistant project.

The native WPF app and boot service combine battery and PC sensors, charging blueprints, desktop notifications, opt-in PC/media controls, custom command presets, and push-to-talk Assist. Both MQTT discovery and Home Assistant's built-in Mobile App connection are supported.

## Development status

Version 0.2.0 is a private preview with a [43-sensor catalog](docs/sensors.md). The release build has zero warnings/errors, 126 automated tests and 13 blueprint-template tests passing, plus native Windows UI, recovery and live Home Assistant checks. Real microphone/Assist, advanced hardware-provider compatibility, physical power/charging, production MQTT credentials/TLS, and extended endurance still need environment-specific acceptance. See the full [validation report](docs/validation.md).

## Run and build

On Windows x64, extract the complete self-contained package and open `desktop/Companion.DesktopHost.exe`. Choose **Install background service**; Windows requests administrator permission for setup. Open **Windows Companion** from the Start menu afterward. Controls and microphone access are opt-in.

To build from source with .NET 10 and the Python development dependencies, run `scripts/Build.ps1 -Publish`. See the [user guide](docs/user-guide.md), [development guide](docs/development.md), [architecture](docs/architecture.md), and [requirements](docs/requirements.md). The built package is under `artifacts/package` with a SHA-256 file manifest.

Private deployments, tokens, hostnames, device inventories, and personal data must never be committed. Development credentials belong in the ignored `.local/` directory or the application's encrypted Windows storage.

## Tracking

Work happens on feature branches and is reviewed through pull requests. Each PR records the problem, final behavior, validation, limitations, and recovery steps. The repository is private by default.
