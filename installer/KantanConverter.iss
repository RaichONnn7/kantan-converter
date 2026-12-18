; かんたんこんばーたん installer (Inno Setup 6.1 or later)
;
; Built by tools\make_release.ps1, or by hand:
; 1. dotnet publish src\KantanConverter.App -p:PublishProfile=win-x64-fd
;    (output: artifacts\publish\win-x64-fd: the app without .NET, ffmpeg and licenses included)
; 2. iscc installer\KantanConverter.iss
;    (output: artifacts\installer\KantanConverter-Setup-<version>.exe)
;
; Installs per user (no administrator rights needed) under %LocalAppData%\Programs.
; The app needs the .NET 10 Desktop Runtime (x64). When it is missing, the installer downloads Microsoft's
; official runtime installer and runs it; only that step asks for administrator rights.
; Settings in %AppData%\KantanConverter are left in place on uninstall.

#define AppName "かんたんこんばーたん"
#define AppExe "KantanConverter.exe"
#define PublishDir "..\artifacts\publish\win-x64-fd"
#define AppVersion GetVersionNumbersString(PublishDir + "\" + AppExe)
#define DotNetMajor "10"
#define DotNetUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"

[Setup]
; keep this id: it is how updates and uninstall find the installed app
AppId={{BBD7DC9E-3BC2-44C3-85A5-53405A86C18F}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=RaichONnn7
AppPublisherURL=https://github.com/RaichONnn7/kantan-converter
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\KantanConverter
DefaultGroupName={#AppName}
; always let the user pick the folder, also when updating (default 'auto' skips it then)
DisableDirPage=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts\installer
OutputBaseFilename=KantanConverter-Setup-{#AppVersion}
SetupIconFile=..\src\KantanConverter.App\Assets\app.ico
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

[Code]
var
  DownloadPage: TDownloadWizardPage;

{ True when some 10.x version of Microsoft.WindowsDesktop.App (x64) is installed. }
function DotNetDesktopInstalled(): Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\{#DotNetMajor}.*'), Found) then
  begin
    try
      repeat
        if (Found.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          Result := True;
      until Result or not FindNext(Found);
    finally
      FindClose(Found);
    end;
  end;
end;

procedure InitializeWizard();
begin
  DownloadPage := CreateDownloadPage('.NET ランタイムのダウンロード',
    'このアプリに必要な .NET {#DotNetMajor} デスクトップランタイム（Microsoft 公式）をダウンロードしています。', nil);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ResultCode: Integer;
  Runtime: String;
begin
  Result := True;
  if (CurPageID <> wpReady) or DotNetDesktopInstalled() then
    Exit;

  if MsgBox('このアプリには .NET {#DotNetMajor} デスクトップランタイムが必要ですが、この PC には入っていません。' + #13#10 +
            'Microsoft のサイトからダウンロードして入れます（約 60MB、管理者の確認が 1 回出ます）。よろしいですか？',
            mbConfirmation, MB_YESNO) <> IDYES then
  begin
    MsgBox('.NET {#DotNetMajor} デスクトップランタイムがないとアプリは起動しません。' + #13#10 +
           '後で入れる場合は https://dotnet.microsoft.com/download/dotnet/{#DotNetMajor}.0 から「.NET デスクトップ ランタイム」(x64) を入れてください。',
           mbInformation, MB_OK);
    Exit;
  end;

  DownloadPage.Clear;
  DownloadPage.Add('{#DotNetUrl}', 'windowsdesktop-runtime-win-x64.exe', '');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      if DownloadPage.AbortedByUser then
        Result := False
      else
      begin
        MsgBox('.NET ランタイムをダウンロードできませんでした。インターネットの接続を確かめてください。' + #13#10 +
               GetExceptionMessage, mbError, MB_OK);
        Result := False;
      end;
      Exit;
    end;
  finally
    DownloadPage.Hide;
  end;

  Runtime := ExpandConstant('{tmp}\windowsdesktop-runtime-win-x64.exe');
  WizardForm.StatusLabel.Caption := '.NET ランタイムを入れています…';
  if not ShellExec('runas', Runtime, '/install /quiet /norestart', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
  begin
    MsgBox('.NET ランタイムのインストールを始められませんでした（' + SysErrorMessage(ResultCode) + '）。', mbError, MB_OK);
    Result := False;
    Exit;
  end;
  { 0 = done, 3010 = done but needs a restart, 1638 = a newer version is already there }
  if (ResultCode <> 0) and (ResultCode <> 3010) and (ResultCode <> 1638) then
  begin
    MsgBox('.NET ランタイムのインストールに失敗しました（コード ' + IntToStr(ResultCode) + '）。', mbError, MB_OK);
    Result := False;
  end;
end;
