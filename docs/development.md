# Development and review

Install the .NET 10 SDK and Python 3.11+ on Windows. `global.json` allows current .NET 10 feature bands. Set `COMPANION_DOTNET` if the SDK is outside PATH. The development scripts also recognize the private SDK folder under LocalAppData used during initial setup.

```powershell
python -m venv .venv
.venv\Scripts\python.exe -m pip install -r scripts/requirements-dev.txt
scripts\Build.ps1
scripts\Build.ps1 -Publish
```

Build treats compiler and NuGet warnings as errors. Tests include pure policy checks, Windows APIs/DPAPI/pipe framing, real loopback MQTT, and an ASP.NET mock HA HTTP/WebSocket server. The mock fragments JSON, rejects authentication, sends malformed push data, and disconnects active sessions. Blueprint tests evaluate the actual YAML Jinja decision templates.

Do not run development binaries from build output while rebuilding them; Windows locks loaded assemblies. Copy an output directory under ignored `.local/` or use a published installation instead. Keep real credentials under `.local/` or encrypted ProgramData. The token-entry script stores a machine-DPAPI blob with restrictive directory ACLs; it never writes a plaintext token.

`tools/Companion.Checks` provides sanitized `status`, `ipc-faults`, `live <protected-data-directory>` and `notify <protected-data-directory>` checks. `notify` sends only a harmless test notification, requires a connected desktop app, and verifies final completion. `notify` can take a third argument for a fixed test command ID; `duplicate-notify` checks its refusal after restart. `blueprints` installs only missing project blueprints and checks server-side substitution without running an automation; `assist-config` checks provider configuration without microphone capture. Live checks do not test charger switching, power commands or microphone recording.

Use a feature branch and draft PR while developing. PR bodies must show final behavior and evidence, including tests not exercised. Never publish runtime directories, logs with personal data, screenshots of real connection settings, hostnames, credentials, webhook IDs, or test files that contain secrets. The GitHub workflow runs entirely on synthetic/loopback data without repository secrets.
