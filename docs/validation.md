# Validation report

## Current 0.2.0 preview status

Last checked 2026-12-20 on Windows 11 x64. Statuses describe evidence obtained; passing tests do not imply live hardware acceptance.

| Area | Current status | Evidence / remaining work |
| --- | --- | --- |
| Release build | **Passed** | Zero warnings/errors; self-contained Windows x64 components and native installer compiled |
| Automated tests | **Passed** | 138 C# tests and 13 charging-template tests |
| Sensor catalog | **Passed with limits** | 43 entities accepted by Home Assistant; disk temperature, battery and available GPU readings observed; advanced sensors vary by hardware |
| Settings/security | **Passed in automated checks** | DPAPI, validation, atomic recovery and redaction tests; real-settings wipe not tested |
| Controls/IPC | **Passed in automated checks** | permission, malformed, expiry, duplicate and pipe authorization tests; disruptive actions not run |
| Direct HA integration | **Passed on configured workstation** | sensor registration and harmless notification confirmed |
| MQTT production/TLS | **Not exercised** | loopback broker tests pass; deployment broker and TLS acceptance remain |
| Native installer lifecycle | **Install and silent upgrade passed; uninstall/rollback not exercised** | service, sign-in task and 64-bit install path verified; uninstall and interrupted transaction still need validation |
| Installed icon visibility | **Icon handles and shortcut verified; visual shell refresh pending** | installed window exposes small and large icon handles; Start shortcut points to the new seven-size app ICO; Windows shell taskbar/Start rendering after cache refresh was not captured |
| Light/dark visual theme | **Passed on installed Windows 11 app** | Updated screenshot confirms dark window and caption, readable card text, and visible selected-tab styling; hover palettes pair light/dark backgrounds with contrasting foregrounds |
| Microphone/Assist | **Not exercised live** | synthetic audio/wire tests pass; live acceptance needs user, microphone permission and HA speech pipeline |
| Physical charging/power actions | **Not exercised** | no real switch toggle, sleep, restart or shutdown used as smoke test |
| Endurance/reboot/resume | **Not exercised** | needs longer user-present run and OS reboot/resume acceptance |
| Privacy | **Passed repository scan** | no deployment address, credential, private key or token-shaped values found in tracked history; synthetic test data remains |
| Code signing/Store | **Not done** | preview is unsigned; no Store submission or certification |

This is an unsigned preview, not a stable release. The latest release build passed with 138 C# tests and 13 charging-template tests.

## 0.2 extended-sensor update

On 2026-12-18 the extended sensor branch passed a release build with zero warnings/errors, **126 C# tests** and **13 charging-template tests**. A self-contained upgrade preserved encrypted settings and registration. The live service reported version 0.2.0, all **43 sensor entities** were accepted by Home Assistant with a fresh heartbeat, and the seven-tab native UI passed automation checks. Direct Windows storage temperature, battery details and available GPU/disk counters were observed without installing a new driver. Advanced provider values remain opt-in and hardware/provider-specific; unsupported metrics are unavailable. The suite later grew to 138 C# tests.

The original preview verification below remains the baseline for service/UI recovery and controls. Native EXE setup and Store publication are tracked separately in issues #5 and #6.

## Original 0.1 baseline

Private preview 0.1.0, verified on Windows 11 x64 on 2026-12-18. This report contains no deployment addresses, credentials, personal device names, or inventory. It records observed results, not a guarantee that software cannot crash.

## Build and automated checks

- Release solution build: **passed**, zero warnings and zero errors; compiler/NuGet warnings are treated as errors.
- C# suite: **100 passed, 0 failed, 0 skipped**. Includes command authorization/expiry/duplicates/rate limits, durable replay reservations, corruption recovery, Windows sensor bounds, DPAPI, pipe ACLs/framing/cancellation, desktop permission denials, injected power-request success/refusal, harmless preset execution/failure/timeout, synthetic voice lifecycle/cancellation, fragmented WebSockets, authentication refusal, malformed push notifications, direct reconnect, and an actual loopback MQTT broker restart.
- Charging YAML decision templates: **13 passed**. Tests evaluate the actual blueprint's Jinja templates, including boundaries, middle band, unknown/unavailable/invalid/NaN battery, stale/future timestamps, override and threshold ordering.
- Self-contained Windows x64 service, WPF app and desktop launcher: **published successfully**, without a machine-wide .NET runtime prerequisite. Package SHA-256 manifest is generated and verified before installation.
- GitHub Windows CI runs are tracked in the PR; they use synthetic/loopback data and no deployment secrets.

## Native Windows and live integration

| Check | Observed result |
| --- | --- |
| First install, upgrade, uninstall and reinstall | Passed; service/task/shortcut created correctly; uninstall retained encrypted settings; reinstall reused registration |
| Setup preflight | Refused upgrade/uninstall with a running desktop before stopping monitoring |
| Boot service | Ran in the Windows service session and published while desktop app was absent; an actual OS reboot was not performed |
| Service crash recovery | Forced termination recovered through SCM in **6.6 seconds**; direct connection recovered |
| Replay after service crash | Previously completed harmless notification command was rejected as a duplicate after restart |
| Native UI crash recovery | Forced UI termination recovered through the native launcher in **5.6 seconds** |
| Deliberate UI exit | Exit closed the UI and launcher normally without respawning; background monitoring continued |
| Native UI Automation | Six tabs selectable; token/password inputs masked; diagnostics available and sanitized |
| Native settings flow | Notification permission toggled, saved, restored and saved again; encrypted credential preserved and direct connection remained usable |
| Local IPC | Owner client worked; malformed/unknown requests rejected; invalid settings did not replace valid settings; pipe DACL limited to owner/SYSTEM/administrators |
| Live HA sensors | Ten expected sensors registered; last-update timestamp fresh |
| Live notification | Local WebSocket push confirmed; harmless notification executed and final desktop completion observed |
| HA blueprint acceptance | Charging and direct-command blueprints saved without overwriting an existing blueprint; server-side input substitution passed; no automation/script executed |
| Privacy | Real token and private deployment addresses absent from tracked files and Git history; runtime directory ignored; diagnostics exclude endpoints and secrets |

Task Scheduler's configured restart policy did **not** recover a forced desktop termination during testing. The implementation was changed to supervise the UI with a separate native launcher; its actual crash recovery and normal-exit behavior then passed. SCM remains responsible for the separate boot service.

## Remaining acceptance and limits

| Check | Status and reason |
| --- | --- |
| Real microphone and spoken Assist response | **Not exercised**; requires the user present, Windows microphone access, and a configured HA speech-to-text pipeline. Synthetic audio lifecycle and wire protocol passed without activating a microphone |
| Actual lock/sleep/restart/shutdown | **Not exercised** on the workstation. Permission and power-request behavior tested through injected implementations; no forced application termination requested |
| Physical charger switching | **Not exercised**. Select and supervise the actual charger switch before enabling the automation |
| Production MQTT connection and TLS | **Not exercised** with deployment credentials. Loopback discovery, retained-command handling, malformed input and broker restart passed; endpoint/TLS settings policy validated |
| Overnight/24-hour endurance | **Not exercised**; observed operation and recovery checks are short runs, not a long-duration soak |
| Actual OS reboot, logout and resume | **Not exercised**. Service/session separation and process recovery passed; hardware sleep/resume needs a user-present check |
| Other Windows users/hardware/architectures | **Not exercised** beyond ACL inspection and the current Windows 11 x64 environment |
| Full settings wipe and interrupted installer transactions | **Not exercised** against real credentials. Normal uninstall retains settings; application-file swap rollback exists, while later registration failures may require rerunning setup |
| Code signing | **Not configured**; package is an unsigned private development build |

Power actions and switch commands were never used as unattended smoke tests. The preview is ready for review and supervised acceptance, not an assertion that the remaining checks have passed.

## Reproduce

```powershell
scripts\Build.ps1 -Publish
scripts\Test-DesktopUi.ps1
scripts\Test-DesktopUi.ps1 -TestSettings
```

The UI script requires an open companion window. `-TestSettings` changes only notification permission temporarily and restores its original state. `-TestNormalExit` deliberately exits the desktop app. The sanitized `Companion.Checks` tool supports service status, IPC failure cases, live sensors, notification completion, duplicate notification refusal, blueprint acceptance and Assist configuration checks. See [development.md](development.md).
