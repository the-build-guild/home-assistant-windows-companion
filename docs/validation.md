# Validation and handover gate

Status values are **pending**, **passed**, **failed**, or **not exercised**. Do not imply a pending or simulated check proves live operation.

| Area | Required checks | Initial status |
| --- | --- | --- |
| Build | Release build, warnings, self-contained publish | Pending |
| Settings | Validation, atomic save, corruption recovery, secret redaction | Pending |
| Controls | Permission denial, stale/duplicate/retained rejection, malformed input, queue limits | Pending |
| Sensors | Battery API, no battery, invalid values, CPU/memory/disk isolation | Pending |
| MQTT | Discovery, state, commands, TLS, reconnect, broker restart, last will | Pending |
| Direct | Authentication, registration, sensors, local push, reconnect, invalid token | Pending |
| IPC | Owner authorization, other-user denial, broken connection, concurrent requests | Pending |
| UI | Native launch, responsive status, settings validation, minimize/restore, single instance | Pending |
| Voice | PCM format, cancellation, duration/buffer bounds, absent device, Assist events | Pending |
| Service | Install, start/stop, recovery configuration, logout independence | Pending |
| Charging | Thresholds, middle band, unknown/stale sensor, startup, reconnect, override | Pending |
| Privacy | No tracked secrets, no private host information, sanitized logs/PRs | Pending |
| Endurance | Bounded offline retries and resources; record actual run duration | Pending |

Power actions are tested through injected implementations, not by shutting down the workstation. Live charger switching requires a separate supervised check. Microphone capture and audible playback require a user-present check before final acceptance.
