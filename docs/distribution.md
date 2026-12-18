# Native installation and Store distribution

The private preview builds an offline, self-contained Windows 11 x64 installer named `HomeAssistantWindowsCompanion-0.2.0-Setup.exe`. It includes the .NET runtime; installation needs no package downloads. The native wizard requests administrator permission to register the boot service, protect files, and create the limited user sign-in task. The outer bootstrap captures the intended Windows user before elevation, verifies the embedded installer hash, and forwards only supported setup options.

Exit the desktop companion through its tray menu or Diagnostics tab before installing, upgrading, or removing it. The background service continues until setup begins. Open Windows Companion from the Start menu afterward. Windows Installed apps provides the native uninstaller. Removal retains encrypted settings in the product's ProgramData directory so reinstall can reuse the connection. Remove the HA device separately if it is no longer needed.

The installer migrates the earlier PowerShell installation to one Installed apps entry. It uses the same service, task, encrypted configuration and device identity. Unsupported hardware sensors remain unavailable. No hardware driver, microphone activation or physical charger action is part of installation.

## Build

```powershell
scripts\Install-InnoSetup.ps1
scripts\Build-Installer.ps1
```

The compiler helper pins the official Inno Setup release, validates its SHA-256 and trusted publisher signature, and installs it for the current user. The build runs the normal release checks, publishes the complete package, compiles the native wizard, and embeds it in a self-contained bootstrap. The final EXE and `.sha256` sidecar are under `artifacts`. Generated packages and setup logs are ignored by Git.

Supported unattended options include `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` and `/LOG=absolute-local-path`. The bootstrap rejects caller-supplied installation paths, owner overrides, and unsupported switches. UAC may still require interaction. An unsigned preview can display Windows publisher/reputation warnings; do not describe it as a signed production release.

## Microsoft Store release gates

The planned Store route is the existing EXE installer submission process. Microsoft accepts offline EXE/MSI installers with silent installation, trusted code signatures, and a versioned immutable HTTPS download URL. See the [official EXE/MSI package requirements](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msi/app-package-requirements).

Before submission:

- Obtain the publisher account and verify naming, branding, privacy disclosures and support details.
- Establish trusted signing for the installer and all required PE files, including bundled dependencies. `Build-Installer.ps1 -StoreReady` refuses unsigned package inputs and installers; it does not obtain a certificate or sign them.
- Publish each approved signed version at its own immutable HTTPS URL; never host credentials or local configuration with it.
- Complete silent installation/removal, alternate-account elevation, clean-machine, reboot/resume, upgrade-failure and endurance acceptance on a broader Windows test matrix.
- Submit to Microsoft and resolve certification feedback before claiming Store availability.

No Store submission, public release, certificate purchase, or driver distribution has been performed. Private development builds remain unsigned. The EXE route preserves the service/session architecture; MSIX conversion and Store approval would require their own evaluation rather than renaming this package.
