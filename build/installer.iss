; RDPManager per-user installer. Built by build/package.ps1 -Installer; not meant to be compiled by hand.
; Installs for the current user only, without admin rights, to %LOCALAPPDATA%\Programs\RDPManager.
; The library and settings (%APPDATA%\RDPManager) are not touched by install, update or uninstall.

#ifndef AppVersion
  #error AppVersion is passed by build/package.ps1
#endif
#ifndef SourceDir
  #error SourceDir is passed by build/package.ps1
#endif
#ifndef OutputDir
  #error OutputDir is passed by build/package.ps1
#endif
#ifndef FileVersion
  #define FileVersion "0.0.0"
#endif

[Setup]
; Never change the AppId: updates replace the installed version because it stays the same.
AppId={{6F1D2C1B-5E57-4B8B-9C0F-2B7B1D0E4A31}
AppName=RDPManager
AppVersion={#AppVersion}
AppVerName=RDPManager {#AppVersion}
VersionInfoVersion={#FileVersion}
AppPublisher=RDPManager
#ifdef Repository
AppPublisherURL=https://github.com/{#Repository}
AppUpdatesURL=https://github.com/{#Repository}/releases
#endif
DefaultDirName={autopf}\RDPManager
DefaultGroupName=RDPManager
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=RDPManager-{#AppVersion}-setup
SetupIconFile=..\src\RDPManager.Desktop\Assets\app.ico
UninstallDisplayIcon={app}\RDPManager.exe
UninstallDisplayName=RDPManager
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; An open RDPManager is asked to close before files are replaced, and started again afterwards.
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; An update removes the files of the previous version first, so no stale DLL is left next to the new ones.
Type: filesandordirs; Name: "{app}\*"

[UninstallDelete]
; After an update the uninstaller no longer knows that the first setup made the folder.
Type: dirifempty; Name: "{app}"

[Icons]
Name: "{autoprograms}\RDPManager"; Filename: "{app}\RDPManager.exe"
Name: "{autodesktop}\RDPManager"; Filename: "{app}\RDPManager.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\RDPManager.exe"; Description: "Start RDPManager"; Flags: nowait postinstall skipifsilent
; The app's own update (Services/UpdateInstaller.cs) runs this setup silently and wants to be started again.
Filename: "{app}\RDPManager.exe"; Flags: nowait skipifnotsilent; Check: StartsAppAgain

[Code]
function OpenProcess(Access: DWORD; Inherit: BOOL; Pid: DWORD): THandle; external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: DWORD): DWORD; external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';

function StartsAppAgain: Boolean;
begin
  Result := ExpandConstant('{param:startapp|0}') = '1';
end;

{ The app starts this setup and then closes: no file may be replaced before it is gone. }
function InitializeSetup: Boolean;
var
  Pid: Integer;
  App: THandle;
begin
  Pid := StrToIntDef(ExpandConstant('{param:waitpid|0}'), 0);
  if Pid <> 0 then
  begin
    App := OpenProcess($100000 { SYNCHRONIZE }, False, Pid);
    if App <> 0 then
    begin
      WaitForSingleObject(App, 60000);
      CloseHandle(App);
    end;
  end;
  Result := True;
end;
