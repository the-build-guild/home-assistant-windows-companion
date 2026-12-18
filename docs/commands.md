# Command contracts

## Explicit envelope

```json
{
  "id": "unique-request-id",
  "action": "notify",
  "issuedAt": "2026-01-01T12:00:00+00:00",
  "ttlSeconds": 30,
  "title": "Home Assistant",
  "message": "Example notification",
  "presetId": ""
}
```

Generate `id` and `issuedAt` at execution time; the static example is intentionally expired. Valid TTL is 1–120 seconds; clocks must agree within 10 seconds. Use the same ID if the same request might reach both transports. The service deduplicates across them. At most 30 accepted commands per minute and 32 queued desktop actions are allowed. Requests need a connected desktop app. Old requests are never replayed after reconnect or a settings reload.

Actions: `notify`, `speak`, `media_play_pause`, `media_next`, `media_previous`, `volume_up`, `volume_down`, `volume_mute`, `lock`, `sleep`, `restart`, `shutdown`, `custom`.

`custom` accepts only `presetId`. Executable paths and arguments are never accepted from remote input. All actions check local permissions both on receipt and immediately before execution. Disruptive actions require local confirmation unless explicitly disabled.

## MQTT

Publish the JSON envelope with `retain: false` to `windows_companion/<device_id>/command`. Sensor discovery uses `homeassistant/...`; state is at `windows_companion/<device_id>/state`, availability at `/availability`, and the immediate command acceptance/refusal result at `/result`.

An immediate `queued` result is not proof of successful execution. Final outcome is visible in the last-command-result sensor and native status/diagnostics. The last-command sensor is a status indicator, not an audit trail correlating arbitrary simultaneous clients. No command payload or preset output is logged.

## Direct

Call the PC's legacy `notify.mobile_app_<registration_name>` service with an ordinary notification or with a command under `data.windows_companion`. Text such as `message: shutdown` is just notification text and never executes a power action. Import the supplied direct command blueprint to avoid writing the envelope manually.

```yaml
action: notify.mobile_app_example_pc
data:
  message: Windows Companion command
  data:
    windows_companion:
      id: "{{ now().isoformat() }}_notify"
      action: notify
      issuedAt: "{{ now().isoformat() }}"
      ttlSeconds: 30
      message: Example notification
```

## Delivery and security

The local-push channel confirms network receipt promptly. That receipt does not bypass command policy or report execution. MQTT retained deliveries are rejected; control messages use clean sessions. Authorized HA users or broker clients with access to the command channel can request locally enabled actions, so use narrowly scoped broker credentials and protect the HA token.
