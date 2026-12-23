; Inno Setup script — creates the single universal CPU-compatible installer.
#ifndef PublishDir
  #define PublishDir "..\\publish"
#endif
#ifndef OutputBaseFilename
  #define OutputBaseFilename "FLAFYO-GAME-TRANSLATOR-Setup"
#endif
[Setup]
AppName=FLAFYO GAME TRANSLATOR
AppVersion=0.3.20
AppPublisher=FLAFYO
DefaultDirName={autopf}\\FLAFYO Game Translator
DefaultGroupName=FLAFYO
OutputDir=..\\installer-out
OutputBaseFilename={#OutputBaseFilename}
CloseApplications=yes
RestartApplications=yes
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\\FLAFYO.GameTranslator.exe
LicenseFile=..\\THIRD_PARTY_LICENSES.txt
SetupIconFile=..\\src\\Flafyo.App\\Assets\\flafyo.ico

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"

[Files]
Source: "{#PublishDir}\\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\\THIRD_PARTY_LICENSES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\\FLAFYO GAME TRANSLATOR"; Filename: "{app}\\FLAFYO.GameTranslator.exe"
Name: "{autodesktop}\\FLAFYO GAME TRANSLATOR"; Filename: "{app}\\FLAFYO.GameTranslator.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\\FLAFYO.GameTranslator.exe"; Description: "Launch FLAFYO GAME TRANSLATOR"; Flags: nowait postinstall skipifsilent
