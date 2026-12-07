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
AppPublisher=Stelios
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

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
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
