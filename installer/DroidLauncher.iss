; DroidLauncher installer (Inno Setup 6). Build it with ..\publish.ps1, which first creates dist\DroidLauncher.exe
; and then runs:  ISCC.exe /DAppVersion=x.y.z installer\DroidLauncher.iss
;
; What it does:
;  - asks "Install for me only" (no admin rights needed, goes to %LOCALAPPDATA%\Programs) or "for all users"
;    (asks for admin, goes to C:\Program Files)
;  - Start menu shortcut, optional desktop shortcut, uninstaller in Settings → Apps
;  - on uninstall, asks whether to also remove DroidLauncher's own settings and logs.
;    Your virtual devices, the Android SDK and screenshots are never touched.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#define AppName "DroidLauncher"
#define AppExe "DroidLauncher.exe"

[Setup]
; Never change AppId: Windows uses it to recognise updates of the same app.
AppId={{6F2C8E14-3B7A-4C55-9E0D-8A41D2B7C9F3}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Stelios Kaltsidis
AppComments=Manager and launcher for the official Android Emulator
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; "lowest" + "dialog": by default no admin rights; the first page lets you pick "all users" instead.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\src\DroidLauncher.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
; Shown on a page the user must accept before installing.
LicenseFile=..\LICENSE
; Close a running DroidLauncher before replacing its files (Windows Restart Manager).
CloseApplications=yes
OutputDir=..\dist
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
VersionInfoVersion={#AppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\dist\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion isreadme
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{autoprograms}\Uninstall {#AppName}"; Filename: "{uninstallexe}"; IconFilename: "{app}\{#AppExe}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F2C8E14-3B7A-4C55-9E0D-8A41D2B7C9F3}_is1';

// Where an existing installation registered its uninstaller: per-user (HKCU) or all users (HKLM, 64-bit view).
function ExistingUninstaller(var Version: String): String;
begin
  Result := '';
  Version := '';
  if not RegQueryStringValue(HKCU, UninstallKey, 'UninstallString', Result) then
    RegQueryStringValue(HKLM64, UninstallKey, 'UninstallString', Result);
  if not RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Version) then
    RegQueryStringValue(HKLM64, UninstallKey, 'DisplayVersion', Version);
  Result := RemoveQuotes(Result);
  if (Result <> '') and not FileExists(Result) then Result := '';
end;

// The same Setup file installs and uninstalls: if DroidLauncher is already installed, ask what to do.
function InitializeSetup(): Boolean;
var
  Uninstaller, Version: String;
  Labels: TArrayOfString;
  Choice, Code: Integer;
begin
  Result := True;
  Uninstaller := ExistingUninstaller(Version);
  if (Uninstaller = '') or WizardSilent then Exit; // silent runs just install/update

  SetArrayLength(Labels, 2);
  Labels[0] := 'Update / reinstall'#10'Install {#AppName} {#AppVersion} over the current version. Your settings are kept.';
  Labels[1] := 'Uninstall'#10'Remove {#AppName} from this PC.';
  Choice := TaskDialogMsgBox('{#AppName} ' + Version + ' is already installed.',
    'What do you want to do?', mbConfirmation, MB_YESNOCANCEL, Labels, 0);

  if Choice = IDNO then
  begin
    // ShellExec (not Exec), so Windows can ask for admin rights if it was installed for all users.
    if not ShellExec('', Uninstaller, '', '', SW_SHOW, ewNoWait, Code) then
      MsgBox('The uninstaller could not be started: ' + SysErrorMessage(Code), mbError, MB_OK);
    Result := False;
  end
  else if Choice = IDCANCEL then
    Result := False;
end;

// After uninstalling: offer to remove DroidLauncher's own data (settings.json and logs).
// Silent uninstalls (/SILENT, /VERYSILENT) keep them.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    if MsgBox('Also delete DroidLauncher''s settings and logs?' #13#10#13#10 +
              ExpandConstant('{userappdata}\DroidLauncher') + #13#10 +
              ExpandConstant('{localappdata}\DroidLauncher') + #13#10#13#10 +
              'Your virtual devices, the Android SDK and your screenshots are not affected either way.',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{userappdata}\DroidLauncher'), True, True, True);
      DelTree(ExpandConstant('{localappdata}\DroidLauncher'), True, True, True);
    end;
end;
