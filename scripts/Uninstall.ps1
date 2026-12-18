param([switch]$RemoveSettings, [switch]$KeepApplicationFiles)
$ErrorActionPreference = 'Stop'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run the uninstaller as administrator.' }
if (-not $KeepApplicationFiles -and (Test-Path -LiteralPath 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HAWindowsCompanion_is1')) { throw 'This app is managed by the native installer. Uninstall through Windows Installed apps.' }
$installDirectory = [IO.Path]::GetFullPath((Join-Path $env:ProgramFiles 'HAWindowsCompanion'))
$dataDirectory = [IO.Path]::GetFullPath((Join-Path $env:ProgramData 'HAWindowsCompanion'))
# Refuse recursive operations outside the two explicitly named product directories.
if ((Split-Path -Leaf $installDirectory) -ne 'HAWindowsCompanion' -or (Split-Path -Leaf $dataDirectory) -ne 'HAWindowsCompanion') { throw 'Unexpected uninstall path.' }
$running = Get-Process -Name WindowsCompanion -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $installDirectory 'desktop/WindowsCompanion.exe') }
if ($running) { throw 'Exit Windows Companion from the tray menu before uninstalling.' }
$runningHost = Get-Process -Name Companion.DesktopHost -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $installDirectory 'desktop/Companion.DesktopHost.exe') }
if ($runningHost) { throw 'Exit Windows Companion and allow its launcher to stop before uninstalling.' }
Unregister-ScheduledTask -TaskName HAWindowsCompanion -Confirm:$false -ErrorAction SilentlyContinue
$service = Get-Service -Name HAWindowsCompanion -ErrorAction SilentlyContinue
if ($service) {
    $oldServicePid = (Get-CimInstance Win32_Service -Filter "Name='HAWindowsCompanion'").ProcessId
    Stop-Service -Name HAWindowsCompanion
    $service.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(30))
    if ($oldServicePid -gt 0) {
        $oldProcess = Get-Process -Id $oldServicePid -ErrorAction SilentlyContinue
        if ($oldProcess -and -not $oldProcess.WaitForExit(10000)) { throw 'The service process has not exited. No application files were removed.' }
    }
    & sc.exe delete HAWindowsCompanion | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not remove the service.' }
}
$shortcutDirectory = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Home Assistant Windows Companion'
if ((Split-Path -Leaf $shortcutDirectory) -eq 'Home Assistant Windows Companion' -and (Test-Path -LiteralPath $shortcutDirectory)) { Remove-Item -LiteralPath $shortcutDirectory -Recurse -Force }
Remove-Item -LiteralPath 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HAWindowsCompanion' -Force -ErrorAction SilentlyContinue
if (-not $KeepApplicationFiles -and (Test-Path -LiteralPath $installDirectory)) { Remove-Item -LiteralPath $installDirectory -Recurse -Force }
if ($RemoveSettings -and (Test-Path -LiteralPath $dataDirectory)) { Remove-Item -LiteralPath $dataDirectory -Recurse -Force }
Write-Output 'Uninstalled. Encrypted settings are retained unless -RemoveSettings was specified. Remove the companion device from Home Assistant separately if no longer needed.'
