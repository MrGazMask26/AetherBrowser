# Aether Pulse

Aether Pulse, Windows icin .NET 9 WPF, LibVLC ve LibVLCSharp tabanli ses/video oynaticisidir. Kaynak kodu `AetherPlayer.csproj` ile uygulamayi derler; `AetherPlayerSetup.cs` bu projeden bilerek haric tutulmustur ve ayri kurulum paketi olusturmaz.

Kaynak surumu: `1.3.15`.

## Gereksinimler ve derleme

- Windows x64
- .NET 9 SDK

PowerShell'de proje klasorunden:

```powershell
dotnet restore .\AetherPlayer.csproj
dotnet build .\AetherPlayer.csproj -c Release -r win-x64
```

## Kurulum paketi üretme

`AetherPlayerSetup.csproj` oynatıcı derlemesinden ayrı bir Windows Forms kurulum uygulamasıdır. Kurulum uygulaması önce oynatıcıyı yayımlar, yayımlanan dosyaları `AetherPlayer.zip` içine alır ve ZIP'i setup EXE'sine gömer. Windows PowerShell'de proje klasöründen çalıştırın:

```powershell
.\build-setup.ps1
```

Çıktı `work\setup-publish\AetherPlayerSetup.exe` konumunda oluşur.

## UI duzeltmeleri (1.3.13)

- Studio EQ kaydiricilari artik yon bazli global `Template` trigger'ina bagli degil; kendi dikey stilini ve dikey `Track` yonunu kullaniyor. Bu, Studio acilirken kaydedilen WPF `Template` istisnasini giderir.
- Dikey ve yatay kaydirma cubuklari tek bir yon-duyarli control template'i kullaniyor.
- Devre disi dugme, secim ve kaydirici kontrolleri tiklanabilir hover gorunumu veya el imleci gostermiyor.
- Bu duzeltmeler Pulse `1.3.13` surumunun parcasidir.

## Acik akislar

- Dogrudan medya ve liste dosyalari: `.mp4`, `.m4v`, `.mkv`, `.webm`, `.avi`, `.mov`, `.ts`, `.m2ts`, `.flv`, `.3gp`, `.mp3`, `.flac`, `.wav`, `.ogg`, `.oga`, `.opus`, `.m4a`, `.aac`, `.wma`, `.m3u8`, `.mpd`, `.pls`, `.m3u`, `.xspf`.
- Uzantisiz, herkese acik Icecast/Shoutcast, HLS, DASH ve podcast/RSS baglantilari uygun HTTP basliklariyla algilanir.
- RSS/Atom adresi dogrudan acildiginda bulunan ilk bolum oynatilir; **Oynatma Listesi Cek** akisiyla bolumler listeye eklenebilir. `.pls` ve `.m3u` listeleri de dogrudan okunabilir.
- YouTube, Twitch ve benzeri desteklenen platform URL'leri yt-dlp ile cozumlenir; ilk kullanimda yt-dlp kullanici verisi altina indirilebilir.
- Erisim/uyelik kisitlamasi, bolge engeli veya DRM asilmaya calisilmaz. Acik olmayan icerik oynatilamaz; hata mesaji ve tani kaydi sunulur.

Akis URL'lerinin erisilebilirligi, codec destegi ve uzak sunucu davranisi degisken oldugundan, gercek yayin adresleriyle test edilmesi gerekir. Derleme basarisi canli akisin calisacagini garanti etmez.

## Guncelleme ve kullanici verisi

Oynatici `player-latest` GitHub Release'ini kontrol eder ve ZIP paketini `%LOCALAPPDATA%\AetherPulseData\updater` altina indirip acik uygulama kapandiktan sonra yerlestirir. Release ZIP'i `AetherPlayer.exe` ve `AetherPlayer.dll` icermelidir. Kurulu ikili klasoru `%LOCALAPPDATA%\AetherPlayer`, kullanici ayarlari ve oynatma verileri `%LOCALAPPDATA%\AetherPulseData` altindadir; guncellemeler kullanici verilerini silmez.

Surum/yama penceresinde veya **Araclar** menusunde guncelleme kontrolu yapilabilir. Tani gunlugu `%LOCALAPPDATA%\AetherPulseData\pulse.log` konumundadir.

`AetherPlayerSetup.cs` ayri kurulum kaynagidir ve ana uygulama derlemesine dahil degildir. Setup paketi hazirlanirken bu kaynaktaki surum bilgisini, release ZIP'ini ve `player-latest` release notlarini birlikte guncel tutun.

## Ana kaynaklar

- `Core/StreamResolverService.cs`: URL, radyo listesi ve podcast cozumleme
- `Core/PlayerUpdateService.cs`: GitHub release kontrolu ve ZIP guncelleyicisi
- `Core/PulseChangelog.cs`: uygulama ici surum ve yama notlari
- `MainWindow.xaml`, `MainWindow.xaml.cs`: oynatici arayuzu ve akis acma
