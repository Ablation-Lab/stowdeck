; Stowdeck's installer, for Inno Setup 6. Built by installer\build.ps1, which passes:
;   /DAppVer=<version>   from src\Stowdeck\Stowdeck.csproj
;   /DSrcExe=<file>      the self-contained single-file Stowdeck.exe (the same file as the release's Stowdeck.exe)
;
; Per user, no admin rights: installs into %LOCALAPPDATA%\Programs\Stowdeck, the folder install.cmd uses, so it upgrades a copy
; installed that way in place (its framework-dependent files are replaced by the single exe). The Start menu shortcut is
; Stowdeck.lnk, the same file the app's own "Start menu shortcut" setting manages; Start with Windows (the app's HKCU Run entry,
; pointing at this exe) keeps working because the exe keeps its path.
; Setup won't run while Stowdeck is open: AppMutex is the app's own single-instance lock. Copies running as the MCP connector
; (Stowdeck.exe --mcp) don't hold it; Windows' Restart Manager finds them because they lock the exe, and setup asks first.
; The app's data (%APPDATA%\Stowdeck: settings, session names, snapshots, logs) is never touched: uninstalling keeps it, and
; says where it is.
;
; /DUpgradeTest=1 (build.ps1 -UpgradeTest) makes an installer for testing only: its own AppId, program folder, shortcut names
; and Start with Windows key (all ending "UpgradeTest"), so a test never touches the real install. Never ship it.

#ifndef AppVer
  #error Pass /DAppVer=<version> (installer\build.ps1 does)
#endif
#ifndef SrcExe
  #error Pass /DSrcExe=<path to the single-file Stowdeck.exe> (installer\build.ps1 does)
#endif

#define Name "Stowdeck"
#define Exe "Stowdeck.exe"
#ifdef UpgradeTest
  #define AppGuid "{{A1C28E39-BB0E-4B47-A233-14000BC590A9}"
  #define Folder "Stowdeck UpgradeTest"
  #define FileTag "-UPGRADETEST"
  ; a scratch key standing in for the Run key, so the test never touches the real Start with Windows entry
  #define RunKey "Software\Stowdeck UpgradeTest\Run"
  #define ApprovedKey "Software\Stowdeck UpgradeTest\StartupApproved"
#else
  #define AppGuid "{{CB5950E7-9C97-4546-BBD5-A68B8E4DD36D}"
  #define Folder Name
  #define FileTag ""
  #define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
  #define ApprovedKey "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
#endif
; the value name the app uses for Start with Windows (WindowsIntegration.ValueName)
#define RunValue "Stowdeck"

[Setup]
AppId={#AppGuid}
AppName={#Folder}
AppVersion={#AppVer}
AppVerName={#Folder} {#AppVer}
AppPublisher=Ablation Lab
AppPublisherURL=https://github.com/Ablation-Lab/stowdeck
AppSupportURL=https://github.com/Ablation-Lab/stowdeck/issues
AppUpdatesURL=https://github.com/Ablation-Lab/stowdeck/releases/latest
VersionInfoVersion={#AppVer}
VersionInfoProductName={#Name}
VersionInfoDescription={#Name} setup
VersionInfoCopyright=Copyright (c) 2026 Ablation Lab (MIT License)
; per user: {autopf} is %LOCALAPPDATA%\Programs
DefaultDirName={autopf}\{#Folder}
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\src\Stowdeck\app.ico
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#Folder}
WizardStyle=modern
; the exe is already compressed inside (single-file compression), so heavier settings gain almost nothing
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
AppMutex=Local\Stowdeck.Instance
OutputDir=out
OutputBaseFilename=Stowdeck-{#AppVer}-setup{#FileTag}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupAppRunningError=Stowdeck is open, perhaps only as its icon in the system tray.%n%nClose it (right-click the tray icon > Exit), then click OK to continue, or Cancel to exit.
UninstallAppRunningError=Stowdeck is open, perhaps only as its icon in the system tray.%n%nClose it (right-click the tray icon > Exit), then click OK to continue, or Cancel to exit.

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[InstallDelete]
; a copy installed by install.cmd is framework-dependent: its other files go, as the single exe replaces them
Type: files; Name: "{app}\Stowdeck.dll"
Type: files; Name: "{app}\Stowdeck.pdb"
Type: files; Name: "{app}\Stowdeck.deps.json"
Type: files; Name: "{app}\Stowdeck.runtimeconfig.json"

[Files]
Source: "{#SrcExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
; {autoprograms}\Stowdeck.lnk is also what the app's "Start menu shortcut" setting manages, so it's one shortcut, not two
Name: "{autoprograms}\{#Folder}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Comment: "See, save and reopen Claude Code sessions"
Name: "{autodesktop}\{#Folder}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Comment: "See, save and reopen Claude Code sessions"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Exe}"; Description: "Start Stowdeck"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; the marker written below, and the program folder once empty (the app writes nothing else there)
Type: files; Name: "{app}\.stowdeck-install"
Type: dirifempty; Name: "{app}"
#ifndef UpgradeTest
; the native libraries the single-file exe unpacks on first start (a cache: it unpacks them again if needed)
Type: filesandordirs; Name: "{%TEMP|{localappdata}\Temp}\.net\Stowdeck"
#endif

[Code]
{ The app's Settings shows "This copy isn't installed" unless this marker sits next to the exe (InstallLocation.cs); only its
  presence matters. install.ps1 writes the same file. }
procedure CurStepChanged(CurStep: TSetupStep);
var Marker: String;
begin
  if CurStep <> ssPostInstall then Exit;
  Marker := ExpandConstant('{app}\.stowdeck-install');
  if not SaveStringToFile(Marker, '{"installedAt": "' + GetDateTimeString('yyyy/mm/dd hh:nn:ss', '-', ':') +
                                  '", "installedBy": "Stowdeck-{#AppVer}-setup.exe"}', False) then
    Log('Could not write ' + Marker);
end;

{ Start with Windows is the app's own HKCU Run entry. It's removed only if it starts this copy (so a copy elsewhere keeps its
  entry), together with Windows' on/off record for it. }
procedure RemoveStartupEntry();
var Command, Exe: String;
begin
  Exe := Lowercase(ExpandConstant('{app}\{#Exe}'));
  if RegQueryStringValue(HKCU, '{#RunKey}', '{#RunValue}', Command) and (Pos(Exe, Lowercase(Command)) > 0) then
  begin
    RegDeleteValue(HKCU, '{#RunKey}', '{#RunValue}');
    RegDeleteValue(HKCU, '{#ApprovedKey}', '{#RunValue}');
    Log('Removed the Start with Windows entry: ' + Command);
  end;
end;

{ Uninstalling keeps the data and says where it is. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Data, Snapshots, Text: String;
begin
  if CurUninstallStep = usUninstall then RemoveStartupEntry();
  if CurUninstallStep <> usPostUninstall then Exit;
  Data := ExpandConstant('{userappdata}\Stowdeck');
  Text := 'Stowdeck and its shortcuts have been removed.' + #13#10#13#10 +
          'Your settings, session names, groups and snapshots are kept, in:' + #13#10 + Data + #13#10;
  Snapshots := GetEnv('STOWDECK_SNAPSHOTS');
  if Snapshots <> '' then Text := Text + #13#10 + 'Your snapshots are in the folder STOWDECK_SNAPSHOTS names:' + #13#10 + Snapshots + #13#10;
  Text := Text + #13#10 + 'Installing Stowdeck again picks them up.' + #13#10#13#10 +
          'Stowdeck Building keeps its names and groups in that folder too. If you use it, please keep the folder.' + #13#10 +
          'Otherwise, if you don''t need them, you can delete it.';
  Log(Text);
  if not UninstallSilent then MsgBox(Text, mbInformation, MB_OK);
end;
