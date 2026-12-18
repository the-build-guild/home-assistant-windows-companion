# Architecture

## Processes

1. **Core library:** settings, contracts, sensor descriptions, command validation, retries, transport protocol, and charging decisions.
2. **Windows service:** low-frequency sensors, MQTT and Mobile App transports, command authorization, settings/secret storage, bounded diagnostic logs, and authenticated named-pipe IPC. Windows Service Control Manager provides crash recovery. No interactive UI runs in session 0.
3. **Native WPF tray app:** setup, permission switches, status, notifications, media/session controls, custom command presets, push-to-talk and Assist playback. Its failure does not terminate service monitoring. User-session actions are never executed in the service's session.
4. **Native desktop launcher:** runs in the signed-in user's session and supervises the WPF process. It restarts non-zero exits after 5, 15 and 30 seconds, with a three-restart budget per ten minutes. A normal tray Exit stops the launcher. This avoids relying solely on Task Scheduler's restart behavior, which did not recover a forced UI termination in local testing.

## Connections

MQTT uses Home Assistant discovery, stable opaque identifiers, QoS 1, a last will, availability and state expiration. A reconnect loop recreates discovery and publishes a fresh snapshot. Commands are non-retained, bounded, dated envelopes; permissions and deduplication apply before dispatch.

Direct mode uses the built-in Mobile App registration and sensor webhooks. Webhook IDs are secrets and are encrypted alongside the token. A Home Assistant WebSocket receives local push notifications and control envelopes. An explicit owner registration belongs to the authenticated Home Assistant user. No custom Python integration is needed for basic direct mode.

Voice opens a separate authenticated Assist WebSocket. Push-to-talk streams 16 kHz mono PCM only while recording is active, with a maximum duration and bounded buffering. Spoken results use the response returned by the user's configured Home Assistant pipeline. Direct mode and MQTT mode do not silently forward a failed command through the other transport.

## State and settings

The service holds the authoritative configuration. The tray app uses a secured local pipe to read redacted settings and apply validated changes. Secrets are written through the pipe, encrypted with DPAPI and never returned in status responses. The install directory is writable only by administrators; ProgramData settings use dedicated ACLs. Development credentials and outputs stay in ignored directories.

## Control boundary

Commands name predefined actions. A shared expiry/deduplication gate prevents replay, a bounded queue prevents uncontrolled memory growth, and every action checks an explicit permission. Custom commands resolve only locally defined presets. The client can return a refusal, timeout, cancellation, or completion; receipt is never reported as successful execution.

Recent command identifiers are reserved in an encrypted journal before dispatch so service restarts do not make them eligible again. A corrupt journal blocks commands for three minutes, beyond the maximum request lifetime, before accepting fresh reservations. Monitoring remains independent of journal recovery. Journal write failures deny the action rather than execute without replay protection.

## Charging

The automation lives in Home Assistant so it can respond while the laptop sleeps. An unavailable or stale battery sensor triggers the configured charger-on fallback, but no fallback can operate if HA or the switch itself is offline. Override and threshold decisions are evaluated together so an override does not accidentally cut power.

## Decisions

- C#/.NET 10 LTS with WPF/Windows APIs: native controls and direct OS integration, no embedded web application.
- Self-contained Windows distribution: no runtime installation prerequisite for the user.
- Separate service/UI: preserve monitoring across UI failures and logouts.
- Built-in MQTT/Mobile App integrations: reduce server-side installation and maintenance.
- Transport and policy tests run without controlling real power devices; real integration tests publish sensors and use harmless notifications.
