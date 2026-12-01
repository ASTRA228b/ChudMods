#define AppVersion "0.0.1-alpha.1"
[Setup]
AppId={{C22DD8AC-7698-4372-9F1B-B60CAC4C0598}
AppName=ChudMods
AppVersion={#AppVersion}
AppPublisher=ChudAI
DefaultDirName={localappdata}\Programs\ChudMods
DefaultGroupName=ChudMods
PrivilegesRequired=lowest
OutputDir=..\artifacts
OutputBaseFilename=ChudMods-Setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
[Files]
Source: "..\artifacts\desktop\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\ChudMods"; Filename: "{app}\ChudMods.exe"
[Registry]
Root: HKCU; Subkey: "Software\Classes\chudmods"; ValueType: string; ValueData: "URL:ChudMods Protocol"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\chudmods"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\chudmods\shell\open\command"; ValueType: string; ValueData: """{app}\ChudMods.exe"" ""%1"""
