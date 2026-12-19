#ifndef PackageDir
  #error PackageDir is required
#endif
#ifndef AppVersion
  #define AppVersion "0.2.0"
#endif

[Setup]
AppId=HAWindowsCompanion
AppName=Home Assistant Windows Companion
AppVersion={#AppVersion}
AppPublisher=Independent community project
AppPublisherURL=https://github.com/the-build-guild/home-assistant-windows-companion
DefaultDirName={autopf}\HAWindowsCompanion
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=Companion.InnerSetup
SetupMutex=Global\HomeAssistantWindowsCompanion.NativeSetup
CloseApplications=no
RestartApplications=no
UninstallDisplayIcon={app}\desktop\WindowsCompanion.exe
UninstallDisplayName=Home Assistant Windows Companion
DisableWelcomePage=no
InfoBeforeFile=setup-notice.txt

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PackageDir}\*"; DestDir: "{tmp}\companion-payload"; Flags: ignoreversion recursesubdirs createallsubdirs deleteafterinstall

[UninstallDelete]
Type: filesandordirs; Name: "{app}\service"
Type: filesandordirs; Name: "{app}\desktop"
Type: filesandordirs; Name: "{app}\setup"
Type: filesandordirs; Name: "{app}\blueprints"

[Code]
var OwnerSid: String;

function DesktopIsRunning: Boolean;
begin
  Result := CheckForMutexes('Local\HomeAssistantWindowsCompanion.Desktop,Local\HomeAssistantWindowsCompanion.DesktopHost');
end;

function InitializeSetup: Boolean;
begin
  OwnerSid := ExpandConstant('{param:OWNERSID|}');
  Result := (Length(OwnerSid) > 5) and (Copy(OwnerSid, 1, 4) = 'S-1-');
  if not Result then
    if not WizardSilent then
      MsgBox('Start the outer Setup.exe so the intended Windows account is captured before administrator permission is requested.', mbError, MB_OK);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if DesktopIsRunning then
    Result := 'Exit Windows Companion from its tray menu or Diagnostics tab, then retry. Background sensor monitoring will continue until setup begins.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var ExitCode: Integer; Parameters: String;
begin
  if CurStep = ssPostInstall then begin
    Parameters := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\companion-payload\Install.ps1') + '" -PackageRoot "' + ExpandConstant('{tmp}\companion-payload') + '" -OwnerSid "' + OwnerSid + '" -ManagedByInstaller';
    if not Exec(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'), Parameters, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
      RaiseException('Windows service setup could not start. No external downloads are required; obtain a complete package and retry.');
    if ExitCode <> 0 then
      RaiseException('Windows service setup failed. Exit Windows Companion, confirm that this installation belongs to the intended Windows account, and retry.');
    RegDeleteKeyIncludingSubkeys(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\HAWindowsCompanion');
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := not DesktopIsRunning;
  if not Result then
    if not UninstallSilent then MsgBox('Exit Windows Companion from its tray menu or Diagnostics tab before uninstalling.', mbError, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var ExitCode: Integer; Parameters: String;
begin
  if CurUninstallStep = usUninstall then begin
    Parameters := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\setup\Uninstall.ps1') + '" -KeepApplicationFiles';
    if not Exec(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'), Parameters, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
      RaiseException('Windows service cleanup could not start. Application files were not removed.');
    if ExitCode <> 0 then
      RaiseException('Windows service cleanup did not complete. Application files were not removed; retry after closing the companion.');
  end;
end;
