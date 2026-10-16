; ISCC receives all paths and the version from the CMake packaging target.
[Setup]
AppId={{1F4AC4BD-2DC8-473A-BE34-F2C085B3DA94}
AppName=Parergon
AppVersion={#AppVersion}
AppPublisher=zephyriusm
DefaultDirName={localappdata}\Programs\Parergon
DefaultGroupName=Parergon
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.14393
OutputDir={#OutputDirectory}
OutputBaseFilename={#OutputFilename}
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\Parergon.exe
LicenseFile={#SourceDirectory}\LICENSE
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
#ifdef SignedPackage
SignTool=parergon
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#SourceDirectory}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Parergon"; Filename: "{app}\Parergon.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Parergon"; Filename: "{app}\Parergon.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Parergon.exe"; Description: "{cm:LaunchProgram,Parergon}"; Flags: nowait postinstall skipifsilent
