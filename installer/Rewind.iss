; The Rewind installer. tools\publish.ps1 builds the app and then runs this with Inno Setup.
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif

[Setup]
; WindowsAppInstaller.cs reads this id
AppId={{3E0B7C52-91D4-4A8E-B6F3-5C1A9D27E4B8}
AppName=Rewind
AppVersion={#AppVersion}
AppPublisher=Rewind
DefaultDirName={autopf}\Rewind
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\Rewind.Desktop.exe
LicenseFile=..\LICENSE
; Rewind's updater looks for a release file ending in -setup.exe
OutputBaseFilename=Rewind-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
Uninstallable=not IsPortableUpdate
CreateUninstallRegKey=not IsPortableUpdate

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"

[Icons]
Name: "{autoprograms}\Rewind"; Filename: "{app}\Rewind.Desktop.exe"; Check: not IsPortableUpdate
Name: "{autodesktop}\Rewind"; Filename: "{app}\Rewind.Desktop.exe"; Tasks: desktopicon; Check: not IsPortableUpdate

[Run]
Filename: "{app}\Rewind.Desktop.exe"; Description: "Run Rewind"; Flags: nowait postinstall skipifsilent
; After an update started from inside the app
Filename: "{app}\Rewind.Desktop.exe"; Flags: nowait; Check: IsRelaunch

[Code]
function IsPortableUpdate: Boolean;
begin
  Result := ExpandConstant('{param:portable|0}') = '1';
end;

function IsRelaunch: Boolean;
begin
  Result := ExpandConstant('{param:relaunch|0}') = '1';
end;
