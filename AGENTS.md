# Repository safety rules

These rules apply to every agent and contributor working in this repository.

## Private deployment data must never enter GitHub

- Never commit, push, publish, quote in an issue/PR, or include in a build artifact any real Home Assistant URL/hostname/IP, access token, webhook ID, MQTT username/password, certificate/private key, Windows user/SID, machine name, serial number, network inventory, or other deployment-specific personal data.
- Treat `.local/`, `%ProgramData%\HAWindowsCompanion`, `%LOCALAPPDATA%\HAWindowsCompanion`, application logs, setup logs, crash dumps, test results from a real deployment, and screenshots as private by default. Do not stage or upload them.
- Never print credentials or decrypted settings in tool output, logs, test failures, command lines, or assistant messages. Read secrets only in memory when strictly needed. Use synthetic fixtures in tests and documentation.
- Do not copy a live settings file into the repository or package. Do not inspect, export, or transmit a credential unless the task specifically requires a local check; even then, report only a sanitized pass/fail result.
- Keep diagnostics and bug reports sanitized. Redact endpoints, tokens, webhook values, usernames, SIDs, device identifiers, and local paths before sharing.

## Before any commit, push, PR, issue, release, or artifact upload

1. Inspect the exact staged diff and staged file list. Stage explicit paths; never blindly stage the whole workspace.
2. Check tracked and staged content for secrets and real deployment identifiers. Review relevant Git history when preparing a public release or changing repository visibility.
3. Verify that generated files, local configuration, logs, test recordings, and private hardware inventories are excluded by `.gitignore` and are not already tracked.
4. If a possible secret is found, stop publication. Remove it from the proposed change and, if it was committed, coordinate a history rewrite and credential rotation before any public exposure. Deleting it in a later commit does not make the earlier commit safe.
5. Share only sanitized results. Never paste matched private values into an issue, PR, chat, or tool output.

Repository visibility changes, public releases, and external artifact uploads require the user's explicit instruction for that specific action, after the exact content has been reviewed.

## Safe examples

- Use reserved example domains and synthetic IPs/tokens in tests; label them clearly as fixtures.
- Assert that diagnostics omit private values without showing those values in test output.
- Keep real credentials in Windows DPAPI-protected local storage or ignored `.local/` files.
- Report “privacy scan passed” and the categories checked; do not report the matching values.
