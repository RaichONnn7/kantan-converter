; かんたんこんばーたん installer (Inno Setup 6)
;
; 1. dotnet publish src\KantanConverter.App -p:PublishProfile=win-x64
;    (output: artifacts\publish\win-x64, ffmpeg.exe and licenses included)
; 2. iscc installer\KantanConverter.iss
;    (output: artifacts\installer\KantanConverter-Setup-<version>.exe)
;
; Installs per user (no administrator rights needed) under %LocalAppData%\Programs.
; Settings in %AppData%\KantanConverter are left in place on uninstall.

#define AppName "かんたんこんばーたん"
#define AppExe "KantanConverter.exe"
#define PublishDir "..\artifacts\publish\win-x64"
#define AppVersion GetVersionNumbersString(PublishDir + "\" + AppExe)

[Setup]
; keep this id: it is how updates and uninstall find the installed app
AppId={{BBD7DC9E-3BC2-44C3-85A5-53405A86C18F}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=RaichONnn7
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\KantanConverter
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts\installer
OutputBaseFilename=KantanConverter-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
CloseApplications=yes

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\ライセンス情報"; Filename: "{app}\licenses"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
