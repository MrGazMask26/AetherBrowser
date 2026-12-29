#ifndef MyAppVersion
  #define MyAppVersion "2.38.2"
#endif
#ifndef SrcDir
  #define SrcDir "C:\Users\Adahan\.gemini\antigravity\scratch\aether_v2\bin\Release\setup-publish"
#endif
#ifndef OutDir
  #define OutDir "C:\Temp"
#endif

[Setup]
AppId={{A7E4F21B-8D3C-4E91-9A55-7B1F2C3D4E5F}
AppName=Aether Browser
AppVersion={#MyAppVersion}
AppPublisher=Aether
DefaultDirName={localappdata}\AetherBrowser
DefaultGroupName=Aether Browser
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#OutDir}
OutputBaseFilename=AetherBrowser-v{#MyAppVersion}-Setup
SetupIconFile={#SrcDir}\Assets\aether_browser.ico
UninstallDisplayIcon={app}\Assets\aether_browser.ico
UninstallDisplayName=Aether Browser & Ekosistem
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Types]
Name: "full"; Description: "Tam Kurulum (Browser + Folio + Pulse + Medya Araçları + .NET 9)"
Name: "compact"; Description: "Sadece Aether Browser"
Name: "custom"; Description: "Özel Kurulum (Bileşenleri Tek Tek Seç)"; Flags: iscustom

[Components]
Name: "browser"; Description: "Aether Browser (Ana Tarayıcı)"; Types: full compact custom; Flags: fixed
Name: "folio"; Description: "Aether Folio (Kitap / Manga / PDF Okuyucu)"; Types: full
Name: "pulse"; Description: "Aether Pulse (Medya, Radyo & Podcast Oynatıcı — ~87 MB)"; Types: full
Name: "ytdlp"; Description: "yt-dlp (Medya Merkezi Video / Ses / Playlist İndirici — ~15 MB)"; Types: full
Name: "ffmpeg"; Description: "FFmpeg & FFprobe (Birleştirme, MP3/FLAC & Dönüştürücü — ~80 MB)"; Types: full
Name: "dotnet9"; Description: ".NET 9 Desktop Runtime (Sistemde yoksa otomatik indir & kur)"; Types: full compact custom

[Tasks]
Name: "desktopicon"; Description: "Masaüstü kısayolları oluştur"; GroupDescription: "Ek Görevler:"
Name: "cleanreset"; Description: "Mevcut Aether tarayıcı ayarlarını sıfırla (Temiz fabrika başlangıcı)"; GroupDescription: "Ek Görevler:"; Flags: unchecked

[Files]
Source: "{#SrcDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: browser
Source: "C:\AetherGuncelleme\install-components.ps1"; DestDir: "{tmp}"; Flags: deleteafterinstall

[Icons]
Name: "{group}\Aether Browser"; Filename: "{app}\Aether.exe"; IconFilename: "{app}\Assets\aether_browser.ico"; Components: browser
Name: "{group}\Aether Folio"; Filename: "{app}\Aether.exe"; Parameters: "--reader"; IconFilename: "{app}\Assets\folio_icon.ico"; Components: folio
Name: "{group}\Aether Kaldır (Uninstall)"; Filename: "{uninstallexe}"; IconFilename: "{app}\Assets\aether_browser.ico"
Name: "{autodesktop}\Aether Browser"; Filename: "{app}\Aether.exe"; IconFilename: "{app}\Assets\aether_browser.ico"; Tasks: desktopicon; Components: browser
Name: "{autodesktop}\Aether Folio"; Filename: "{app}\Aether.exe"; Parameters: "--reader"; IconFilename: "{app}\Assets\folio_icon.ico"; Tasks: desktopicon; Components: folio

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{tmp}\install-components.ps1"" -AppDir ""{app}"" -TempDir ""{tmp}"" -Folio {code:GetFolioFlag} -Pulse {code:GetPulseFlag} -YtDlp {code:GetYtDlpFlag} -Ffmpeg {code:GetFfmpegFlag} -DotNet9 {code:GetDotNet9Flag} -CleanReset {code:GetCleanResetFlag} -DesktopIcon {code:GetDesktopIconFlag}"; StatusMsg: "Seçilen bileşenler çıkarılıyor ve yapılandırılıyor..."; Flags: runhidden waituntilterminated
Filename: "{app}\Aether.exe"; Description: "Aether Browser'ı şimdi başlat"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command ""Get-Process Aether, AetherPlayer -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue"""; Flags: runhidden waituntilterminated; RunOnceId: "KillAetherApps"

[UninstallDelete]
Type: files; Name: "{autodesktop}\Aether Pulse.lnk"
Type: files; Name: "{group}\Aether Pulse.lnk"
Type: filesandordirs; Name: "{localappdata}\AetherPlayer"
Type: filesandordirs; Name: "{localappdata}\AetherV2\tools"
Type: filesandordirs; Name: "{app}"

[Code]
var
  DownloadPage: TDownloadWizardPage;

function BoolToStrFlag(B: Boolean): String;
begin
  if B then Result := 'true' else Result := 'false';
end;

function GetFolioFlag(Param: String): String; begin Result := BoolToStrFlag(WizardIsComponentSelected('folio')); end;
function GetPulseFlag(Param: String): String; begin Result := BoolToStrFlag(WizardIsComponentSelected('pulse')); end;
function GetYtDlpFlag(Param: String): String; begin Result := BoolToStrFlag(WizardIsComponentSelected('ytdlp')); end;
function GetFfmpegFlag(Param: String): String; begin Result := BoolToStrFlag(WizardIsComponentSelected('ffmpeg')); end;
function GetDotNet9Flag(Param: String): String; begin Result := BoolToStrFlag(WizardIsComponentSelected('dotnet9')); end;
function GetCleanResetFlag(Param: String): String; begin Result := BoolToStrFlag(WizardIsTaskSelected('cleanreset')); end;
function GetDesktopIconFlag(Param: String): String; begin Result := BoolToStrFlag(WizardIsTaskSelected('desktopicon')); end;

function IsDotNet9Installed: Boolean;
var
  FindRec: TFindRec;
  BaseDir: String;
begin
  Result := False;
  BaseDir := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App');
  if FindFirst(BaseDir + '\9.*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Result := True;
          Break;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(
    'Seçilen Bileşenler İndiriliyor',
    'Seçtiğiniz Aether bileşenleri ve araçlar güvenli bağlantı ile indiriliyor...',
    nil);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  HasDownloads: Boolean;
begin
  Result := True;
  if CurPageID = wpReady then
  begin
    DownloadPage.Clear;
    HasDownloads := False;

    if WizardIsComponentSelected('dotnet9') and (not IsDotNet9Installed) then
    begin
      DownloadPage.Add('https://aka.ms/dotnet/9.0/windowsdesktop-runtime-win-x64.exe', 'dotnet9-desktop.exe', '');
      HasDownloads := True;
    end;

    if WizardIsComponentSelected('pulse') then
    begin
      DownloadPage.Add('https://github.com/MrGazMask26/AetherBrowser/releases/download/player-latest/AetherPlayer.zip', 'AetherPlayer.zip', '');
      HasDownloads := True;
    end;

    if WizardIsComponentSelected('ytdlp') then
    begin
      DownloadPage.Add('https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe', 'yt-dlp.exe', '');
      HasDownloads := True;
    end;

    if WizardIsComponentSelected('ffmpeg') then
    begin
      DownloadPage.Add('https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip', 'aether_ffmpeg.zip', '');
      HasDownloads := True;
    end;

    if HasDownloads then
    begin
      DownloadPage.Show;
      try
        try
          DownloadPage.Download;
        except
          if DownloadPage.AbortedByUser then
          begin
            Result := False;
          end
          else
          begin
            if MsgBox('Bazı seçili bileşenler indirilemedi:' + #13#10 + GetExceptionMessage + #13#10 + #13#10 + 'Yine de Aether Browser kurulumuna devam edilsin mi?', mbError, MB_YESNO) = IDNO then
              Result := False;
          end;
        end;
      finally
        DownloadPage.Hide;
      end;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  V2Dir: String;
  Res: Integer;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    V2Dir := ExpandConstant('{localappdata}\AetherV2');
    if DirExists(V2Dir) then
    begin
      Res := MsgBox('Kişisel Aether tarayıcı verileriniz (yer imleri, ayarlar, geçmiş, profiller) de kalıcı olarak silinsin mi?' + #13#10 + #13#10 + 'Hayır derseniz yeniden kurduğunuzda verileriniz korunur.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2);
      if Res = IDYES then
        DelTree(V2Dir, True, True, True);
    end;
  end;
end;
