# Claude repository instructions

Claude must follow all rules in [AGENTS.md](AGENTS.md). In particular, real Home Assistant connection details, credentials, Windows identity/device information, local logs, and deployment test data must never be committed, pushed, pasted into GitHub, or uploaded as artifacts.

Before preparing any commit or external publication, inspect the exact staged diff and run a sanitized privacy review. Never disclose matched values in output. Stop and ask the repository owner before changing repository visibility, creating a public release, or uploading artifacts externally. A secret already present in Git history must be treated as exposed; removing it in a later commit is insufficient.
