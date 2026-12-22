#define MyAppName "AquaRise Plant Monitoring"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\\..\\publish"
#endif
[Setup]
AppId={{A9C1D8B1-9B2C-4F65-9E2E-9B7A2F34C601}
AppName={#MyAppName}
AppVersion={#AppVersion}
DefaultDirName={autopf}\AquaRise Plant Monitoring
DefaultGroupName=AquaRise Plant Monitoring
OutputDir=..\..\dist
OutputBaseFilename=AquaRise-Plant-Monitoring-Setup
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=lowest
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\aquarise.ico
AppPublisher=AquaRise
UninstallDisplayIcon={app}\AquaRise Plant Monitoring.exe
[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\AquaRise Plant Monitoring"; Filename: "{app}\AquaRise Plant Monitoring.exe"
Name: "{autodesktop}\AquaRise Plant Monitoring"; Filename: "{app}\AquaRise Plant Monitoring.exe"; Tasks: desktopicon
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"
[Run]
Filename: "{app}\AquaRise Plant Monitoring.exe"; Description: "Launch AquaRise Plant Monitoring"; Flags: postinstall nowait skipifsilent
