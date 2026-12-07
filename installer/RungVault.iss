; Inno Setup script for the RungVault Local edition (Windows, per-user install, no admin rights needed).
; Build: iscc /DAppVersion=0.1.0 /DSourceDir=..\publish installer\RungVault.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif

[Setup]
AppId={{6B1D2F0E-7A53-4C1B-9E52-0A1B2C3D4E5F}
AppName=RungVault
AppVersion={#AppVersion}
AppPublisher=RungVault
DefaultDirName={autopf}\RungVault
DefaultGroupName=RungVault
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=RungVault-{#AppVersion}-win-x64-setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\LICENSE
UninstallDisplayIcon={app}\RungVault.exe
WizardStyle=modern

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\RungVault"; Filename: "{app}\RungVault.exe"
Name: "{autodesktop}\RungVault"; Filename: "{app}\RungVault.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Run]
Filename: "{app}\RungVault.exe"; Description: "{cm:LaunchProgram,RungVault}"; Flags: nowait postinstall skipifsilent

; Uninstalling never deletes the data folder (%LOCALAPPDATA%\RungVault): the vault stays on disk.
