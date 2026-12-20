# User guide

## Install

Use a self-contained Windows x64 package produced by `scripts/Build.ps1 -Publish`. Extract the complete package to a local folder. Open `desktop/Companion.DesktopHost.exe` and choose **Install background service** on Overview. Windows requests administrator approval to install the service and the sign-in task. The desktop app uses the signed-in user's permissions; the launcher does not request elevation.

Alternatively run `Install.ps1` from an elevated PowerShell window. If another administrator account supplies elevation, pass `-OwnerSid` for the intended Windows user's SID. Only that owner, SYSTEM, and administrators can access the local service pipe.

Open **Windows Companion** from the Start menu after installation. Closing its window keeps it in the tray. The service reports sensors before sign-in; notifications, session/media controls, custom presets, and voice require the signed-in tray app. The service's startup task does not turn on the microphone.

The app follows the Windows **Settings > Personalization > Colors > Choose your mode** preference and updates while it is open. The tray icon separately follows the Windows taskbar light/dark preference so its mark stays legible against the taskbar.

A small native launcher restarts unexpected desktop exits after bounded delays. Choosing **Exit desktop companion** from the tray exits normally and is not automatically undone. After three crashes within ten minutes, automatic recovery stops; reopen the app and inspect diagnostics. A corrupt command-replay journal temporarily refuses commands for three minutes rather than risk executing a previously accepted action again.

## Connect

### Direct

Enable Direct in Connections, enter the Home Assistant root URL and a long-lived access token from Profile → Security. Enable the Mobile App integration on Home Assistant if it is not already present. Use HTTPS where available. For a trusted LAN server using HTTP, explicitly allow local HTTP and use its private IP address. Save, then check the Overview connection status.

The companion registers a Mobile App device and sensor entities automatically and opens a local WebSocket notification channel. No custom HA integration, inbound Windows firewall port, cloud push relay or server-side file installation is required. Home Assistant configuration access for the optional live validation tool requires a sufficiently privileged token; ordinary sensor and notification use does not require that tool.

### MQTT

Enable MQTT in Connections and enter a working broker host, port and credentials. Home Assistant must have the MQTT integration connected to that broker with discovery enabled. TLS verifies the server certificate; no certificate bypass is supported. Plain MQTT is restricted to private/loopback IP addresses.

The MQTT device has a `(MQTT)` suffix so it can be distinguished from the direct device when both are enabled. Use one device's battery and last-update entities consistently in a charging automation. Button entities are discovered only for locally permitted built-in controls; permission revocation removes the corresponding button discovery configuration. Direct mode controls use the command blueprint or a notification envelope instead.

The `homeassistant` discovery prefix is currently fixed. Brokers requiring a custom CA must use a certificate trusted by Windows. No browser login/OAuth or token-refresh flow is included in this version; replace a revoked token in Connections.

## Permissions and commands

Notifications are permitted by default; microphone, speech, media, lock, sleep, restart, shutdown and custom presets are disabled until enabled in Permissions. Save after changing them. Disruptive requests require local confirmation by default and expire if not approved in time. Revoking permission also rejects queued commands.

Import `direct_pc_command.yaml` as a Home Assistant script blueprint for direct PC controls. In MQTT mode, permitted built-in controls also appear as buttons. Advanced automation envelopes are documented in [commands.md](commands.md) in the repository.

Media controls send Windows media keys to the active media application and system volume keys to the default device. They do not expose current track metadata or an HA media-player entity in this version.

Custom presets require a local ID, an absolute executable path, a JSON array of fixed arguments, and a 1–60 second timeout. Remote messages can choose only a saved preset ID. The preset runs as the signed-in user, without an extra shell or elevation. Console output is discarded and bounded; scripts can be configured explicitly through a local interpreter preset if desired. Do not configure untrusted executables.

## Voice

Save the Home Assistant URL/token, enable Microphone, and optionally enable Speech for spoken replies. Configure a working Assist speech-to-text/conversation pipeline in Home Assistant. Windows Settings → Privacy & security → Microphone must allow desktop-app access.

Click **Start talking**, speak, then **Finish recording**. **Cancel** stops the session. Capture is limited to 20 seconds and the full session to 90 seconds; no wake-word listener runs. Audio is 16 kHz, 16-bit mono PCM and is not saved by this app. The configured HA pipeline may use cloud services. Responses are spoken using Windows' installed speech voices; HA text-to-speech providers are not required.

The Assist tab shows the transcript/reply in memory. Diagnostics and logs do not include that text. Voice cannot run at the Windows sign-in screen or while the tray app is absent.

## Charging

Import `laptop_charging.yaml` from the package through Home Assistant's blueprint workflow (or place it under your automation blueprint folder). Create an `input_boolean` helper for charge-to-full override. Select this PC's battery percentage, the matching last-update timestamp, and the charger switch.

Defaults start at 40% and stop at 80%. Between thresholds, the automation leaves the charger state alone. Override ON keeps the charger ON. Unavailable/invalid battery, stale/future timestamp, invalid threshold ordering, or unavailable override causes an ON fallback. A periodic check and HA startup trigger recover from missed state crossings.

The fallback cannot switch the plug while HA, the broker/network, or the plug is offline. This program cannot set a laptop's firmware charge limit. Prefer a supported firmware charge limit when avoiding battery cycling is the objective. Test the automation with the correct switch selected before relying on it.

## Diagnostics, updates and uninstall

Diagnostics exports fixed connection states and OS/app versions, excluding endpoints, secrets, device names and message bodies. Service logs rotate at about 2 MB across four files. Settings and registration secrets are DPAPI-encrypted in ProgramData behind restrictive ACLs. Editing settings through the UI uses the protected pipe; blank password fields keep saved credentials. Changing the HA URL does not forward a previously saved token to the new server.

Exit the tray app before upgrading, then run the new package installer as administrator. Encrypted settings are retained. The installer refuses an upgrade while the installed desktop executable is running. Keep a previous working package for rollback; run its installer after stopping the desktop app. Reinstalling across incompatible settings versions is not supported automatically.

For uninstall, exit the tray app and use Windows Installed apps or run `Uninstall.ps1` as administrator. Encrypted settings remain for reinstall; `-RemoveSettings` deletes them. Removing the HA Mobile App device and retained MQTT discovery entries is a separate HA/broker cleanup action. No remote devices are deleted automatically by uninstall.

This build is unsigned and is published as a preview, not a stable or code-signed production installer. Review [validation.md](validation.md) for checks that passed and those not yet exercised before use.
