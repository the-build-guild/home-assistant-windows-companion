param(
    [string]$PackageRoot = $PSScriptRoot,
    [string]$OwnerSid,
    [string]$ImportSettings,
    [switch]$ManagedByInstaller
)
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run Install.ps1 as administrator. Administrative access installs the boot service, protects its files, and creates the sign-in task.'
}
if (-not $OwnerSid) { $OwnerSid = $identity.User.Value }
$ownerIdentity = New-Object Security.Principal.SecurityIdentifier($OwnerSid)
$ownerAccount = $ownerIdentity.Translate([Security.Principal.NTAccount]).Value
$package = (Resolve-Path -LiteralPath $PackageRoot).Path
foreach ($relative in @('service/Companion.Service.exe','desktop/WindowsCompanion.exe','desktop/Companion.DesktopHost.exe')) {
    if (-not (Test-Path -LiteralPath (Join-Path $package $relative))) { throw 'Package is incomplete. Run scripts/Build.ps1 -Publish first.' }
}
if (Test-Path -LiteralPath (Join-Path $package 'SHA256SUMS.txt')) {
    foreach ($line in Get-Content -LiteralPath (Join-Path $package 'SHA256SUMS.txt')) {
        if ($line -notmatch '^([a-fA-F0-9]{64})  (.+)$') { throw 'Invalid package checksum manifest.' }
        $expectedHash = $Matches[1]
        $filePath = [IO.Path]::GetFullPath((Join-Path $package $Matches[2]))
        if (-not $filePath.StartsWith($package.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Package manifest references a file outside the package.' }
        if (-not (Test-Path -LiteralPath $filePath) -or (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash -ne $expectedHash) { throw 'Package verification failed. Publish or obtain a complete package before installing.' }
    }
}
$installDirectory = Join-Path $env:ProgramFiles 'HAWindowsCompanion'
$dataDirectory = Join-Path $env:ProgramData 'HAWindowsCompanion'
$service = Get-Service -Name HAWindowsCompanion -ErrorAction SilentlyContinue
$desktopPath = Join-Path $installDirectory 'desktop/WindowsCompanion.exe'
$desktopHostPath = Join-Path $installDirectory 'desktop/Companion.DesktopHost.exe'
$runningDesktop = Get-Process -Name WindowsCompanion -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $desktopPath }
if ($runningDesktop) { throw 'Exit the installed desktop companion from its tray menu before upgrading.' }
$runningHost = Get-Process -Name Companion.DesktopHost -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $desktopHostPath }
if ($runningHost) { throw 'Exit the installed desktop companion and allow its launcher to stop before upgrading.' }
if ($ImportSettings) {
    if (-not (Test-Path -LiteralPath $ImportSettings)) { throw 'The import settings file does not exist.' }
    if (Test-Path -LiteralPath (Join-Path $dataDirectory 'settings.dpapi')) { throw 'Settings already exist. Import is only supported on first installation.' }
}
if (Test-Path -LiteralPath (Join-Path $dataDirectory 'owner.sid')) {
    if ((Get-Content -Raw -LiteralPath (Join-Path $dataDirectory 'owner.sid')).Trim() -ne $OwnerSid) { throw 'This installation belongs to another Windows account. Specify the existing owner SID.' }
}
New-Item -ItemType Directory -Path $installDirectory,$dataDirectory -Force | Out-Null
# Installed executables are writable only by administrators and SYSTEM.
& icacls.exe $installDirectory /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not protect the install directory.' }
# The owner can read encrypted settings and logs; only the service/admin writes authoritative settings.
& icacls.exe $dataDirectory /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' ('*'+$OwnerSid+':(OI)(CI)RX') | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not protect the data directory.' }
$stageDirectory = [IO.Path]::GetFullPath((Join-Path $installDirectory ('.staging-' + [guid]::NewGuid().ToString('N'))))
$backupDirectory = [IO.Path]::GetFullPath((Join-Path $installDirectory ('.rollback-' + [guid]::NewGuid().ToString('N'))))
foreach ($checkedPath in @($stageDirectory,$backupDirectory)) {
    if (-not $checkedPath.StartsWith($installDirectory.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid staging path.' }
}
New-Item -ItemType Directory -Path $stageDirectory,$backupDirectory -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $package 'service'),(Join-Path $package 'desktop') -Destination $stageDirectory -Recurse -Force
$wasRunning = $service -and $service.Status -eq 'Running'
if ($service) {
    $oldServicePid = (Get-CimInstance Win32_Service -Filter "Name='HAWindowsCompanion'").ProcessId
    Stop-Service -Name HAWindowsCompanion -ErrorAction Stop
    $service.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(30))
    if ($oldServicePid -gt 0) {
        $oldProcess = Get-Process -Id $oldServicePid -ErrorAction SilentlyContinue
        if ($oldProcess -and -not $oldProcess.WaitForExit(10000)) { throw 'The old service process did not exit. No application files have been replaced.' }
    }
}
try {
    foreach ($component in @('service','desktop')) {
        $destination = Join-Path $installDirectory $component
        if (Test-Path -LiteralPath $destination) { Move-Item -LiteralPath $destination -Destination $backupDirectory }
        Move-Item -LiteralPath (Join-Path $stageDirectory $component) -Destination $installDirectory
    }
} catch {
    foreach ($component in @('service','desktop')) {
        $previous = Join-Path $backupDirectory $component
        $destination = [IO.Path]::GetFullPath((Join-Path $installDirectory $component))
        if (-not $destination.StartsWith($installDirectory.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid rollback path.' }
        if (Test-Path -LiteralPath $previous) {
            if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
            Move-Item -LiteralPath $previous -Destination $installDirectory
        }
    }
    if ($wasRunning) { Start-Service -Name HAWindowsCompanion -ErrorAction SilentlyContinue }
    throw 'Installing application files failed. Previous application files were restored where available.'
}
Set-Content -LiteralPath (Join-Path $dataDirectory 'owner.sid') -Value $OwnerSid -Encoding ASCII
if ($ImportSettings) {
    Copy-Item -LiteralPath (Resolve-Path -LiteralPath $ImportSettings).Path -Destination (Join-Path $dataDirectory 'settings.dpapi')
}
$serviceExe = Join-Path $installDirectory 'service/Companion.Service.exe'
if (-not $service) {
    New-Service -Name HAWindowsCompanion -BinaryPathName ('"'+$serviceExe+'"') -DisplayName 'Home Assistant Windows Companion' -StartupType Automatic -Description 'Reports PC sensors to Home Assistant. Desktop actions run separately in the authorized user session.' | Out-Null
}
& sc.exe config HAWindowsCompanion start= delayed-auto | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not configure delayed service startup.' }
& sc.exe failure HAWindowsCompanion reset= 86400 actions= restart/5000/restart/15000/restart/60000 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not configure service crash recovery.' }
& sc.exe failureflag HAWindowsCompanion 1 | Out-Null
$action = New-ScheduledTaskAction -Execute $desktopHostPath -Argument '--tray'
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $ownerAccount
$taskPrincipal = New-ScheduledTaskPrincipal -UserId $ownerAccount -LogonType Interactive -RunLevel Limited
$taskSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval ([TimeSpan]::FromMinutes(1)) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName HAWindowsCompanion -Action $action -Trigger $trigger -Principal $taskPrincipal -Settings $taskSettings -Description 'Native Windows Companion tray app. Runs only as the authorized signed-in user, without elevation.' -Force | Out-Null
$shortcutDirectory = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Home Assistant Windows Companion'
New-Item -ItemType Directory -Path $shortcutDirectory -Force | Out-Null
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut((Join-Path $shortcutDirectory 'Windows Companion.lnk'))
$shortcut.TargetPath = $desktopHostPath
$shortcut.IconLocation = (Join-Path $installDirectory 'desktop/WindowsCompanion.ico') + ',0'
$shortcut.WorkingDirectory = Split-Path -Parent $desktopPath
$shortcut.Save()
$uninstallDirectory = Join-Path $installDirectory 'setup'
New-Item -ItemType Directory -Path $uninstallDirectory -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $package 'Uninstall.ps1') -Destination $uninstallDirectory -Force
New-Item -ItemType Directory -Path (Join-Path $installDirectory 'blueprints') -Force | Out-Null
foreach ($blueprint in @('laptop_charging.yaml','direct_pc_command.yaml')) {
    if (Test-Path -LiteralPath (Join-Path $package $blueprint)) { Copy-Item -LiteralPath (Join-Path $package $blueprint) -Destination (Join-Path $installDirectory 'blueprints') -Force }
}
$registryPath = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HAWindowsCompanion'
$nativeRegistryPath = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HAWindowsCompanion_is1'
if (Test-Path -LiteralPath $nativeRegistryPath) { $ManagedByInstaller = $true }
if (-not $ManagedByInstaller) {
New-Item -Path $registryPath -Force | Out-Null
New-ItemProperty -Path $registryPath -Name DisplayName -Value 'Home Assistant Windows Companion' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $registryPath -Name DisplayVersion -Value ((Get-Item -LiteralPath $serviceExe).VersionInfo.ProductVersion.Split('+')[0]) -PropertyType String -Force | Out-Null
New-ItemProperty -Path $registryPath -Name Publisher -Value 'Independent community project' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $registryPath -Name UninstallString -Value ('powershell.exe -NoProfile -ExecutionPolicy Bypass -File "'+(Join-Path $uninstallDirectory 'Uninstall.ps1')+'"') -PropertyType String -Force | Out-Null
New-ItemProperty -Path $registryPath -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null
}
Start-Service -Name HAWindowsCompanion
(Get-Service -Name HAWindowsCompanion).WaitForStatus('Running',[TimeSpan]::FromSeconds(30))
foreach ($checkedPath in @($stageDirectory,$backupDirectory)) {
    $resolved = [IO.Path]::GetFullPath($checkedPath)
    if (-not $resolved.StartsWith($installDirectory.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid cleanup path.' }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
Write-Output 'Installed. Open Windows Companion from the Start menu to review connections and permissions.'
