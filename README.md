# Home Assistant Windows Companion

An independent, native Windows companion for Home Assistant. This is a community project and is not affiliated with or endorsed by the Home Assistant project.

The intended product combines battery and PC sensors, charging automation, desktop notifications, opt-in PC/media controls, custom command presets, and push-to-talk Assist. It supports both MQTT discovery and Home Assistant's built-in Mobile App connection.

## Development status

Under active development. Features are accepted only after build, automated tests, Windows checks, and documented integration testing. See [requirements](docs/requirements.md), [architecture](docs/architecture.md), and [validation](docs/validation.md).

Private deployments, tokens, hostnames, device inventories, and personal data must never be committed. Development credentials belong in the ignored `.local/` directory or the application's encrypted Windows storage.

## Tracking

Work happens on feature branches and is reviewed through pull requests. Each PR records the problem, final behavior, validation, limitations, and recovery steps. The repository is private by default.
