; Perchy installer (Inno Setup 6)
; Build:  iscc /DAppVersion=2.0.0 installer\Perchy.iss
; Output: dist\Perchy-Setup-<version>.exe

#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif
#define AppName "Perchy"
#define AppExe "Perchy.exe"
#define AppPublisher "Muhammad Yaseen Raja"
#define AppUrl "https://github.com/C33NIE/Perchy"

[Setup]
; Keep this AppId forever — it's how upgrades find the existing install.
AppId={{6F1C2B9E-4A7D-4E3B-9C41-D15B0A7E2F38}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
; Per-user install: no admin prompt, works on locked-down work PCs.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Perchy
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
OutputDir=..\dist
OutputBaseFilename=Perchy-Setup-{#AppVersion}
SetupIconFile=..\Assets\logo.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
MinVersion=10.0
; Close a running copy before installing/updating.
AppMutex=DesktopDisplayBoard.Running
CloseApplications=yes
RestartApplications=no

[InstallDelete]
; clean up files from when the app was called TaskDock
Type: files; Name: "{app}\TaskDock.exe"
Type: files; Name: "{app}\TaskDock.exe.config"
Type: files; Name: "{userprograms}\TaskDock.lnk"
Type: files; Name: "{userdesktop}\TaskDock.lnk"

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Open Perchy when Windows starts"; GroupDescription: "Options:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Options:"; Flags: unchecked

[Files]
Source: "..\bin\Release\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\bin\Release\{#AppExe}.config"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Same value the app's own "Open when Windows starts" switch uses.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DesktopDisplayBoard"; \
    ValueData: """{app}\{#AppExe}"""; Tasks: startup; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "DesktopDisplayBoard"; \
    Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Open Perchy now"; Flags: nowait postinstall skipifsilent

; Tasks and settings live in %LOCALAPPDATA%\DesktopDisplayBoard and are kept on uninstall,
; so reinstalling or upgrading never loses anyone's list.
