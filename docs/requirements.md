# Product requirements

## Accepted scope

- Native Windows 11 application with a background service that starts before login and a separate tray/settings application.
- Battery percentage, AC connection, charging status, CPU usage, memory usage, system-drive free space, uptime, and interactive-session status.
- MQTT discovery and direct Home Assistant connectivity; both can operate independently or simultaneously. Assist uses the direct connection even when sensors use MQTT.
- Notifications, spoken messages, media keys, volume keys, lock, sleep, restart, and shutdown. Each capability is separately opt-in; disruptive actions require local confirmation by default.
- Named custom command presets: explicit local configuration, executable allowlist, argument arrays, no remote arbitrary shell strings, timeout and output limits. Disabled by default.
- Push-to-talk microphone capture, Home Assistant Assist, and spoken responses. Recording has a visible indicator, a fixed upper duration, and cancellation. No always-on microphone or wake-word listener in the initial release.
- A charging blueprint with separate start/stop thresholds, override, fresh-data handling, and startup/reconnection evaluation. Never infer 0% from an unavailable sensor.
- Native setup, connection test, diagnostics, bounded logs, secure local secrets, and service recovery.

## Reliability requirements

Transport, sensor, command, UI, and voice failures must be isolated. Network operations have deadlines and cancellable retries with capped exponential backoff. State is refreshed after reconnect; stale commands are never replayed. Received retained MQTT commands are rejected. Command identifiers and expiry protect against duplicate or delayed execution. MQTT and direct controls share a deduplication gate.

Settings writes are validated, versioned, and atomic with backup recovery. A single service and tray instance run at a time. Repeated input, malformed JSON, disconnected pipes, invalid credentials, unavailable sensors, and missing audio devices must produce a clear status rather than terminate monitoring.

No program can promise never to crash. Acceptance requires evidence for tested failures and an honest account of untested scenarios, including long-duration operation, suspend/resume, and disruptive power actions.

## Privacy and authorization

No telemetry or cloud relay is part of the app. The only configured remote services are Home Assistant and the MQTT broker. Home Assistant's selected Assist pipeline may itself use external providers; the app must not describe that processing as necessarily local.

Credentials are encrypted using Windows DPAPI and stored behind restrictive ACLs. Settings shown to the UI and diagnostics redact secrets. No LAN listener is exposed. Local IPC is access-controlled to the installing Windows user, SYSTEM, and administrators. No token, webhook ID, private network address, or personal inventory is included in PRs or test reports.

The installer explains why administrative permission is needed for the boot service. Microphone access and control permissions are explicit and reversible. Actual shutdown, restart, sleep, locking, or charger switching on a working machine are not used as unattended smoke tests.
