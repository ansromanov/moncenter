[Setup]
AppId=MonCenter.Windows
AppName=MonCenter
AppVersion=0.1.0-preview.2
AppPublisher=ansromanov
AppPublisherURL=https://github.com/ansromanov/moncenter
DefaultDirName={localappdata}\Programs\MonCenter
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
AppMutex=Local\MonCenter
UninstallDisplayIcon={app}\MonCenter.Windows.exe
OutputDir=..\dist
OutputBaseFilename=MonCenter-Windows-x64-Setup
SolidCompression=yes

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\MonCenter"; Filename: "{app}\MonCenter.Windows.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\MonCenter.Windows.exe"; Description: "Launch MonCenter"; Flags: nowait postinstall skipifsilent
