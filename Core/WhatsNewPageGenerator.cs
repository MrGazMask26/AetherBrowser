using System.IO;
using System.Text;

namespace AetherV2.Core;

public sealed record ReleaseNoteEntry(
    string Version,
    string Date,
    string Title,
    string Tag,
    string[] Highlights);

public sealed record PatchNoteEntry(
    string Version,
    string Date,
    string Category,
    string Summary);

/// <summary>
/// Generates a 3D interactive Coverflow / Perspective Slide Deck (whatsnew.html)
/// opened automatically in a browser tab after each Aether v2 update,
/// and maintains the complete structured release changelog archive for aether://settings.
/// </summary>
public static class WhatsNewPageGenerator
{
    // Bump this ID on every feature update so existing users automatically see the 3D What's New tab once!
    public const string CurrentReleaseId = "2.38.30";

    public static readonly List<ReleaseNoteEntry> ReleaseHistory =
    [
        new("2.38.30", "2027-01-02", "Aether Ekosistem v2.38.30 — Çok Sayfalı Seri & Tam Bölüm Kitap Motoru", "Güncel",
        [
            "Çok Sayfalı Seri Tarayıcısı: URL sayfalaması (?page=2..N, /page/2..N/), SPA buton sayfalaması, çoklu 'Daha Fazla Göster' ve iç kaydırmalı listeler otomatik taranıyor.",
            "Aynı-Kitap Akıllı Filtresi: Yan panel ve öneri serileri elenerek yalnızca açık olan kitabın tüm bölümleri doğal sayısal sırayla listeleniyor.",
            "Tam Bölüm Görsel Çıkarıcı: Astro, Next.js RSC, Laravel MediaLibrary, MangaThemesia, Madara ve 900.000px dinamik kaydırmalı lazy-load sayfalar eksiksiz indiriliyor.",
            "Yerel Chromium CDP Köprüsü & Modern Medya Merkezi: WebView2 Runtime.evaluate Promise motoru, yenilenmiş Medya Merkezi arayüzü ve Tarayıcı Modları Otomasyon Stüdyosu."
        ]),
        new("2.38.29", "2027-01-02", "Aether Ekosistem v2.38.29 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."
        ]),
        new("2.38.28", "2027-01-02", "Aether Ekosistem v2.38.28 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."
        ]),
        new("2.38.27", "2027-01-02", "Aether Ekosistem v2.38.27 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."
        ]),
        new("2.38.26", "2027-01-02", "Aether Ekosistem v2.38.26 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."
        ]),
        new("2.38.25", "2027-01-02", "Aether Ekosistem v2.38.25 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."
        ]),
        new("2.38.24", "2027-01-02", "Aether Ekosistem v2.38.24 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."
        ]),
        new("2.38.23", "2027-01-02", "Aether Ekosistem v2.38.23 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."
        ]),
        new("2.38.22", "2027-01-02", "Aether Ekosistem v2.38.22 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."
        ]),
        new("2.38.21", "2027-01-02", "Aether Ekosistem v2.38.21 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."
        ]),
        new("2.38.20", "2027-01-02", "Aether Ekosistem v2.38.20 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."
        ]),
        new("2.38.19", "2027-01-02", "Aether Ekosistem v2.38.19 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."
        ]),
        new("2.38.18", "2027-01-01", "Aether Ekosistem v2.38.18 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi).",
            "Aether Pulse Desktop v1.4.17 iyileştirmeleri (5 dosya güncellendi).",
            "Aether Pulse Mobile v1.2.1 Android APK güncellemesi."
        ]),
        new("2.38.17", "2026-12-31", "Aether Ekosistem v2.38.17 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi).",
            "Aether Pulse Desktop v1.4.17 iyileştirmeleri (5 dosya güncellendi).",
            "Aether Pulse Mobile v1.2.1 Android APK güncellemesi."
        ]),
        new("2.38.16", "2026-12-31", "Aether Ekosistem v2.38.16 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi).",
            "Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi)."
        ]),
        new("2.38.15", "2026-12-31", "Aether Ekosistem v2.38.15 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi.",
            "Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi)."
        ]),
        new("2.38.14", "2026-12-31", "Aether Ekosistem v2.38.14 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."
        ]),
        new("2.38.13", "2026-12-30", "Aether Ekosistem v2.38.13 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg).",
            "Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."
        ]),
        new("2.38.12", "2026-12-30", "Aether Ekosistem v2.38.12 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak çözümlenip yüksek kalite MP3 olarak indirilir.",
            "Aether Pulse v1.4.8: Canlı radyo, podcast ve URL/yayın çözümleyici geliştirildi.",
            "Kurulum (Setup) & Uninstaller güncellendi: bileşen bazlı canlı indirme ve tam kaldırma desteği.",
            "Aether Pulse Mobile v1.0.0 Android APK güncellemesi.",
            "Aether Pulse Desktop v1.4.9 iyileştirmeleri (1 dosya güncellendi).",
            "Aether Pulse Desktop v1.4.13 iyileştirmeleri (1 dosya güncellendi)."
        ]),
        new("2.38.11", "2026-12-30", "Aether Ekosistem v2.38.11 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak çözümlenip yüksek kalite MP3 olarak indirilir.",
            "Aether Pulse v1.4.8: Canlı radyo, podcast ve URL/yayın çözümleyici geliştirildi.",
            "Kurulum (Setup) & Uninstaller güncellendi: bileşen bazlı canlı indirme ve tam kaldırma desteği.",
            "Aether Pulse Mobile v1.0.0 Android APK güncellemesi.",
            "Aether Pulse Desktop v1.4.9 iyileştirmeleri (1 dosya güncellendi).",
            "Aether Pulse Desktop v1.4.13 iyileştirmeleri (1 dosya güncellendi)."
        ]),
        new("2.38.10", "2026-12-30", "Aether Ekosistem v2.38.10 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak çözümlenip yüksek kalite MP3 olarak indirilir.",
            "Aether Pulse v1.4.8: Canlı radyo, podcast ve URL/yayın çözümleyici geliştirildi.",
            "Kurulum (Setup) & Uninstaller güncellendi: bileşen bazlı canlı indirme ve tam kaldırma desteği.",
            "Aether Pulse Mobile v1.0.0 Android APK güncellemesi.",
            "Aether Pulse Desktop v1.4.9 iyileştirmeleri (1 dosya güncellendi)."
        ]),
        new("2.38.9", "2026-12-30", "Aether Ekosistem v2.38.9 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak çözümlenip yüksek kalite MP3 olarak indirilir.",
            "Aether Pulse v1.4.8: Canlı radyo, podcast ve URL/yayın çözümleyici geliştirildi.",
            "Kurulum (Setup) & Uninstaller güncellendi: bileşen bazlı canlı indirme ve tam kaldırma desteği.",
            "Aether Pulse Mobile v1.0.0 Android APK güncellemesi.",
            "Aether Pulse Desktop v1.4.9 iyileştirmeleri (1 dosya güncellendi)."
        ]),
        new("2.38.8", "2026-12-30", "Aether Ekosistem v2.38.8 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak çözümlenip yüksek kalite MP3 olarak indirilir.",
            "Aether Pulse v1.4.8: Canlı radyo, podcast ve URL/yayın çözümleyici geliştirildi.",
            "Kurulum (Setup) & Uninstaller güncellendi: bileşen bazlı canlı indirme ve tam kaldırma desteği.",
            "Aether Pulse Mobile v1.0.0 Android APK güncellemesi.",
            "Aether Pulse Desktop v1.4.9 iyileştirmeleri (1 dosya güncellendi)."
        ]),
        new("2.38.7", "2026-12-30", "Aether Ekosistem v2.38.7 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak çözümlenip yüksek kalite MP3 olarak indirilir.",
            "Aether Pulse v1.4.8: Canlı radyo, podcast ve URL/yayın çözümleyici geliştirildi.",
            "Kurulum (Setup) & Uninstaller güncellendi: bileşen bazlı canlı indirme ve tam kaldırma desteği.",
            "Aether Pulse Mobile v1.0.0 Android APK güncellemesi.",
            "Aether Pulse Desktop v1.4.9 iyileştirmeleri (1 dosya güncellendi)."
        ]),
        new("2.38.6", "2026-12-30", "Aether Ekosistem v2.38.6 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak çözümlenip yüksek kalite MP3 olarak indirilir.",
            "Aether Pulse v1.4.8: Canlı radyo, podcast ve URL/yayın çözümleyici geliştirildi.",
            "Kurulum (Setup) & Uninstaller güncellendi: bileşen bazlı canlı indirme ve tam kaldırma desteği.",
            "Aether Pulse Mobile v1.0.0 Android APK güncellemesi."
        ]),
        new("2.38.5", "2026-12-30", "Aether Browser v2.38.5 — Medya Merkezi Spotify MP3 İndirme Düzeltmesi", "Önceki",
        [
            "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak çözümlenip yüksek kalite MP3 olarak indirilir."
        ]),
        new("2.38.4", "2026-12-29", "Aether Ekosistem v2.38.4 — Güncel İyileştirmeler & Düzeltmeler", "Önceki",
        [
            "Aether Ekosistem Güncellemesi (Browser/Folio v2.38.4 • Pulse PC v1.4.8 • Pulse Mobile v1.0.0)",
            "Aether Browser v2.38.3 + Pulse v1.4.7 + Mobile v1.0.0",
            "Aether Browser v2.38.1 + Pulse v1.4.5",
            "Aether Browser v2.38.0 + Pulse v1.4.2",
            "Aether Browser v2.38.0 + Pulse v1.4.2"
        ]),
        new("2.38.1", "2026-12-29", "Aether Ekosistem v2.38.1 — Native Gradient Stüdyosu, Yeni Medya Merkezi, Aether Pulse Radyo & Birleşik Güncelleme Merkezi", "Önceki",
        [
            "Temiz & Özgür Aether Browser: Kişisel özellikler (War Thunder vb.) kaldırıldı, fabrika varsayılanları sıfırlandı, Ayarlar ve tüm native aether:// sekmeleri için canlı gradient/renk tema stüdyosu, YouTube uyumlu görünür alan ekran görüntüsü ve genişletilmiş sağ tık menüsü (CSS/Overlay görsel açma, panoya görsel kopyalama, Pulse & Medya Merkezi gönderimi) eklendi.",
            "Yeni Nesil Medya Merkezi: Tek tıkla yt-dlp & FFmpeg kurulum/güncelleme, MP4/MKV/WEBM/MP3/M4A/FLAC/OPUS/WAV format seçici, zaman aralığı klip kesme, tüm çalma listesi indirme ve yerel FFmpeg medya dönüştürücü eklendi.",
            "Aether Pulse v1.4.5 & Bileşen Bazlı Setup/Güncelleme Merkezi: kafaradyo.com ve canliradyodinle.fm gibi radyo siteleri için çok katmanlı akış çıkarıcı + 3 sekmeli Yayın/Radyo/Podcast Merkezi, Spotify oEmbed + RSS bölüm eşleştirici ve Setup ile Ayarlar Güncelleme Merkezi'nde her bileşeni ayrı ayrı kurup güncelleme desteği geldi."
        ]),
        new("2.37.0", "2026-12-29", "Aether Ekosistem v2.37.0 — Pro Özelleştirme Stüdyoları, AppBar WindowShade, OPDS, Bionic & RSS", "Önceki",
        [
            "Aether Browser Pro: Sayfa bağlantılı Markdown Hızlı Notlar & reklamsız RSS/Atom Akışı Okuyucu, Arc tarzı Arşivlenen Sekmeler çekmecesi (pasif sekmeleri tek tıkla arşivle/geri getir) ve Vivaldi tarzı Hazır Komut Zincirleri (Makrolar) eklendi (Ctrl+K).",
            "Aether Folio Pro: 3 sekmeli yeni Aa Stüdyosu (8 tema, 6 dairesel canlı vurgu rengi, 8 font, paragraf/kenar boşluğu, girinti, kalınlık, sayfa çerçevesi), Okuma Cetveli, Bionic Okuma, Özel Kitaplık Rafları (+ Raf), dahili OPDS Katalog tarayıcı (Standard Ebooks / Gutenberg / Calibre) ve .md / .fb2 desteği eklendi.",
            "Aether Pulse v1.4.0: Windows AppBar (SHAppBarMessage) destekli WindowShade (diğer pencerelerin başlık çubukları artık şerit altında kalmaz!), 4 sekmeli Görünüm & Özelleştirme Stüdyosu (8 tema, 8 vurgu rengi, 3 kontrol çubuğu düzeni, cam opaklığı, albüm kapağı şekli), 4×4 Sahne Önizleme Izgarası (Storyboard + PNG özet kartı), Akıllı Çalma Listeleri, ReplayGain ses normalizasyonu, Deinterlace ve piksel-merkezli önizleme balonu eklendi."
        ]),
        new("2.36.6", "2026-12-29", "2. Tur Derin Hata & Tasarım Denetimi (45 Yeni Düzeltme)", "Önceki",
        [
            "Aether Browser (12 Düzeltme): Yeni sekme açıldığında adres çubuğu anında odaklanır (yazmaya hazır); canlı video duvar kağıdı adres çubuğu odaklandığında artık donmaz; ffmpeg/yt-dlp indirme pipe kilitlenmeleri, JumpList --settings/--new-tab, 5 canlı arayüz ayarı, TabAccentLine, Shift+Tık çalışma alanı filtresi ve Medya Merkezi hata korumaları giderildi.",
            "Aether Folio (16 Düzeltme): Uzun EPUB içindekiler listesi için kaydırılabilir menü, ortak klasördeki tekil EPUB/PDF kitapların vitrinde görünmesi, Çift Sayfa %100 tamamlama, Tam Ekran Odak Modu geçişi, Pamuk/Sepya tema kontrastı, Panel Büyüteç kapanma ve kapak önbelleği eklendi.",
            "Aether Pulse v1.3.15 (17 Düzeltme): Tüm uygulama genelinde koyu Obsidian ToolTip & menü ayırıcıları, küçük/yüksek DPI ekranlar için WindowShade taşma düzeltmesi, canlı altyazı stil önizlemesi, asenkron Durdurma yarış koruması, Tekrar Modu OSD temizliği ve akışta kare yakalama eklendi."
        ]),
        new("2.36.5", "2026-12-29", "Kapsamlı Ekosistem Hata Denetimi & 43 Kararlılık Düzeltmesi", "Önceki",
        [
            "Aether Browser (10 Düzeltme): Taşınabilir .aetherbackup yedekleri artık başka bilgisayarda da şifre çözebiliyor; MP3 toplu indirme pipe kilitlenmesi giderildi; çoklu pencere güncelleme yeniden başlatmasında tüm sekmeler korunuyor; profil senkronizasyonunda dil/anahtar kelime ayarları eklendi ve zamanlayıcı sızıntıları kapatıldı.",
            "Aether Folio (17 Düzeltme): 4 renkli Vurgula alt menüsü açılma hatası, hızlı sayfa çevirmede CBZ/ZIP yarış durumu, bağımsız güncelleme sonrası --reader ile geri açılma, TTS süreç koruması, Pamuk/Sepya tema kontrastı ve tekil pencere odaklaması giderildi.",
            "Aether Pulse v1.3.14 (16 Düzeltme): Asenkron durdurma (UI donmaz), WindowShade/Kenar Çubuğu kenar sabitleme ve HUD sızıntısı koruması, 90° döndürmede D3D11VA uyumu, yüksek DPI sürükleme, SQLite yarış koruması, WatchTogether bağlantı kopma tespiti ve oynatma listesi kararlılığı sağlandı."
        ]),
        new("2.36.4", "2026-12-28", "Güncelleme Kararlılık Yaması & Aether Pulse v1.3.12", "Önceki",
        [
            "Güncelleme Hatası Giderildi: Son pencere kapandığında gizli yardımcı pencereler yüzünden arka planda penceresiz kalan Aether süreci artık tamamen kapanıyor; bu 'hayalet' süreç dosyaları kilitleyip yerinde güncellemeyi geri aldırıyordu.",
            "Daha Güvenli Yerinde Güncelleme: Güncelleyici artık tüm Aether örnekleri kapanana kadar gerçekten bekliyor (~60 sn) ve dosyalar hâlâ kilitliyse kuruluma hiç dokunmadan güncellemeyi bir sonraki açılışa bırakıyor.",
            "Aether Pulse v1.3.12: Uzantısız Icecast/Shoutcast radyo, HLS/DASH akışları, açık Podcast/RSS beslemeleri (tüm bölümleri listeye çekme), .pls/.m3u radyo listeleri ve anlaşılır Türkçe hata mesajları."
        ]),
        new("2.36.3", "2026-12-28", "Tam Ekosistem Otomatik Güncelleme, Yama Günlükleri & Sıfır Kişisel Veri Dağıtımı", "Önceki",
        [
            "Aether Folio Bağımsız Otomatik Güncelleyici & Yama Günlüğü: Aether Folio tek başına açıldığında bile GitHub Releases üzerinden arka planda ETag 304 ile güncelleme denetler, Setup açmadan yerinde günceller ve üst çubuktaki sürüm rozetinden tüm Folio yama geçmişini gösterir.",
            "Aether Pulse v1.3.11 Sürüm & Yama Notları Merkezi: Üst çubuktaki sürüm rozeti (ve Araçlar menüsü) ile tüm geçmiş sürümleri, yamaları ve canlı GitHub player-latest otomatik güncelleme durumunu tek pencerede takip etme.",
            "Sıfır Kişisel Veri Dağıtımı: Hem Aether Browser/Folio hem de Aether Pulse kurulum paketleri tamamen boş/temiz (0 kişisel veri) olarak dağıtılır; Setup içinde Folio ve Pulse isteğe bağlı tiklenerek kurulur."
        ]),
        new("2.36.2", "2026-12-28", "Aether Ekosistem Pro Yükseltmesi — Aether Folio Pro, Bağımsız Tanı Merkezi & Aether Pulse v1.3.10", "Önceki",
        [
            "Bağımsız Sistem & Tanı Günlüğü Merkezi: Log sistemi Medya Merkezi'nden tamamen çıkarılarak Kenar Çubuğu, Araçlar Menüsü, Komut Paleti ve Ctrl+Alt+L ile açılan 4 sekmeli ekosisteme (Browser Canlı Logu, Aether Folio, Aether Pulse, Çökme Kayıtları) taşındı; Medya Merkezi artık %100 saf medya ve indirme odaklı.",
            "Aether Folio Pro Okuyucu Yükseltmesi: Vitrin favori yıldızları ve filtre sekmeleri (Tümü / Favoriler / Okunuyor / Tamamlanan + canlı vitrin arama), 4 renkli metin vurgulama + kişisel okuma notları + Markdown (.md) dışa aktarma, engelleyici olmayan yüzen metin içi arama çubuğu (Ctrl+F), gece okuma parlaklık karartıcısı (%45–%100), bölüm sonu 'Sonraki Bölüm' geçişi ve folio.log tanı günlüğü eklendi.",
            "Aether Pulse v1.3.10: Evrensel 4 Kenar WindowShade Şerit Modu (Üst/Alt/Sol/Sağ sürükle-sabitle + mini spektrum), sıfır çakışmalı yeni Mini Oynatıcı ve Kenar Çubuğu modu, seçilebilir Oynatma Listesi Kütüphanesi (liste rafı + anlık şarkı listesi + sağ tıkla listeye ekleme), ~5× hızlandırılmış paralel açılış (~0.5 sn), pulse.log ve Ses & Görüntü Stüdyosu (10-Bant EQ + Renk) tam kararlılık düzeltmesi."
        ]),
        new("2.36.1", "2026-12-28", "Aether Ekosistem Marka Kimliği — Aether Folio & Aether Pulse İkiz Logoları", "Önceki",
        [
            "Ekosistem Logo & İsim Ailesi: Aether Browser'ın mevcut katlanmış 'A' logosu ve adı aynen korunurken, okuyucu 'Aether Folio' (amber-terakota açılan kitap sayfalı katlanmış A logosu) ve medya oynatıcı 'Aether Pulse' (elektrik mor-turuncu katlanmış Play üçgeni logosu) kimliğine kavuştu; pencere ikonları, kenar çubuğu ve kısayollar güncellendi."
        ]),
        new("2.36.0", "2026-12-27", "Aether v2.36.0 — Ekosistem Güç Yükseltmesi: Reader V3, Player v1.3, Anlık Görüntüler, Aether Sync & İndirme Zamanlayıcı", "Önceki",
        [
            "Aether Reader V3 Yükseltmesi: CBZ/PDF ilerleme çubuğunda canlı sayfa önizleme şeridi (Thumbnail Scrubber), manga/çizgi romanda sağ tık basılı tutma veya çift tıkla 2.2x GPU panel büyüteç (Lens Zoom), EPUB içi gömülü illüstrasyonların paragraf akışında doğrudan gösterimi ve Kapak Vitrini'nde sade günlük/toplam okuma istatistikleri eklendi.",
            "Sekme Oturumu Anlık Görüntüleri (Workspace Snapshots) & Aether Sync (AES-256-GCM): Çalışma alanındaki açık sekmeleri özel isimle anlık görüntü olarak kaydetme, tek tıkla geri yükleme, silme ve yönetme (Çalışma Alanı menüsü + Komut Paleti + 16 dil) eklendi. Ayarlar → Yedekleme bölümüne OneDrive / Google Drive / yerel klasör üzerinden AES-256 şifreli Aether Sync (manuel + açılış/kapanış otomatik senkron) getirildi.",
            "Akıllı İndirme Zamanlayıcı & Aether Player v1.3.0: Medya/İndirme Merkezi'ne ileri saate indirme planlama (+15 dk, +30 dk, +1 saat veya özel SS:DD) ve 'Tüm indirmeler bitince bilgisayarı uyut / kapat' (15 sn iptal korumalı sayaç) eklendi. Aether Media Player v1.3.0 ile A-B görsel zaman çizelgesi, çoklu monitör tam ekran seçici, canlı altyazı stil stüdyosu ve Setup'sız GitHub otomatik güncelleyici geldi."
        ]),
        new("2.35.1", "2026-12-27", "Aether v2.35.1 — Tek Görev Çubuğu Simgesi & 'Aether Browser' Uygulama Kimliği", "Önceki",
        [
            "Çift Görev Çubuğu Simgesi & İsim Birliği Kökünden Çözüldü: Uygulama adı (AssemblyTitle, Product, Pencere Başlığı ve Windows MUI önbelleği) her yerde 'Aether Browser' olarak birleştirildi; Başlat Menüsü, Masaüstü ve Görev Çubuğuna sabitlenmiş kısayollara System.AppUserModel.ID ('Aether.Browser.2') işlenerek sabitli simge ile çalışan pencerenin tek simgede birleşmesi sağlandı."
        ]),
        new("2.35.0", "2026-12-27", "Aether v2.35.0 — Setup'sız Doğrudan GitHub Arka Plan Güncelleyici (Chrome/Brave Mimari)", "Önceki",
        [
            "Setup.exe Çalıştırmadan Doğrudan Yerinde Güncelleme (In-Place): GitHub Releases'e yeni sürüm yayınlandığında açık tarayıcı bunu otomatik algılar (ETag 304 ile 0 kota & 3 dk'da bir kontrol), paketi arka planda sessizce indirir, PE metaverisinden AetherApp.zip'i doğrudan C# ile açıp doğrular — hiçbir kurulum sihirbazı veya SmartScreen uyarısı çıkmaz.",
            "Atomik Değişim, Otomatik Geri Alma (Rollback) & 1 Tıkla Yeniden Başlat: Güncelleme arka planda hazır olduğunda üst çubukta 'Yeniden Başlat (vX.Y.Z)' görünür; tıklayınca tüm açık sekmeler kaydedilir, eski dosyalar yedeklenerek yeni sürüm ~1 saniyede uygulanır (hata olursa otomatik eski sürüme döner) ve tarayıcı sekmelerinle geri açılır."
        ]),
        new("2.34.2", "2026-12-27", "Aether v2.34.2 — Aether Reader Baştan Sona Onarım & Eksiksiz Okuma Stüdyosu", "Önceki",
        [
            "Tam Çalışan Tema & Özelleştirme Motoru: Espresso, Pamuk Kağıt, Sepya ve Sinema temaları artık yalnızca metin alanını değil, üst/alt çubukları, kütüphane kenar çubuğunu ve kapak vitrinini canlı olarak temalar; Aa Okuma Stüdyosu'ndaki tüm aktif ayarlar terakota halka ile vurgulanır, dışarı tıklayınca veya Esc ile kapanır.",
            "Eksiksiz Tipografi, Vurgu & Görsel Kontrolleri: EPUB/Novel için Yazı Boyutu (A-/A+), Satır Aralığı (Sıkı/Rahat/Geniş), Sütun Genişliği (Dar/Normal/Geniş), kalıcı Vurgu geri yükleme/listeleme, hassas EPUB İçindekiler (TOC) ve güvenli UTF-8 Sesli Oku (TTS) eklendi; Manga/PDF için Sığdırma Modu, 0px/10px Sayfa Boşluğu ve konumu koruyan yerinde Kenar Kırpma eklendi.",
            "Sorunsuz Gezinme & Kaydırma Düzeltmeleri: Kütüphane vitrinine dönen Ana Ekran butonu, tıklanabilir alt ilerleme çubuğu, mod değişiminde sayfa koruma, pencere yeniden boyutlandırmada otomatik sığdırma, yatay/dikey kaydırma çubuğu, kırık yer imi ikonu düzeltmesi ve tek/çift sayfada kenara tıklayarak + yan fare tuşlarıyla sayfa çevirme eklendi."
        ]),
        new("2.34.1", "2026-12-27", "Aether v2.34.1 — Kapsamlı Beta-Tester Denetimi, Güncel 3D Slaytlar & Arayüz Kusursuzlaştırma", "Önceki",
        [
            "Güncel 3D Yenilikler Slaytları & Sürüm Günlüğü: aether://whatsnew ve Ayarlar → Sürüm Geçmişi v2.34.1'e kadar tüm sürümler ve yama notlarıyla güncellendi; ilk slayttaki çift 'Aether vX.Y.Z' başlığı, beyaz kalan sürüm seçici (<select>) açılır menüsü ve eski yapay zeka yol haritası metni düzeltildi.",
            "Temiz aether:// Adres Çubuğu & Çift Sekme Önleme: ?lang= veya #sec= ekli dahili sayfalarda ve eski sürüm slaytlarında adres çubuğuna ham file:///... yolu sızması tamamen kapatıldı; sürüm seçiciden farklı bir sürüme geçince yeni sekme açmak yerine mevcut Yenilikler sekmesinde yerinde geçiş yapılır.",
            "Tema Uyumlu Ctrl+Tab HUD, Tam Ekran & Aether Reader Cilası: Ctrl+Tab sekme değiştiricisi artık aktif temanın gerçek vurgu rengini kullanır; video tam ekranında açık Yan Web Paneli ve Ctrl+F Bul çubuğu otomatik gizlenip çıkışta geri yüklenir; Aether Reader kısayol/arama pencereleri ve Oto-Kaydır düğmesi sıcak Espresso temasına geçirildi."
        ]),
        new("2.34.0", "2026-12-27", "Aether v2.34.0 — Chrome/Brave Tarzı Tek-Tık Sessiz Güncelleyici & Yerel Geliştirici Kanalı", "Önceki",
        [
            "Chrome / Brave Tarzı Tek-Tık Sessiz Güncelleme (/silent): Yeni sürüm algılandığında kurulum sihirbazı açmadan tek tıkla arka planda sessizce günceller, açık sekmeleri korur ve tarayıcıyı yeni sürümle anında yeniden başlatır.",
            "Yerel Geliştirici Kanalı & 30 Dk Periyodik Kontrol: Bilgisayardaki yerel güncelleme klasörü (C:\\AetherGuncelleme) 8 saniyede bir sıfır internet kullanımıyla izlenir; diğer kullanıcılar için GitHub Releases her 30 dakikada bir otomatik kontrol edilir.",
            "Ultra Hafif Tek Birleşik Setup (22 MB): Kurulum dosyası 109 MB'dan ~22.6 MB'a indirildi; Book Reader V3 ve Aether Media Player kurulumda isteğe bağlı (on-demand) seçilebilir bileşenler olarak sunulur."
        ]),
        new("2.33.0", "2026-12-27", "Aether v2.33.0 — Aether Reader (Book Reader V3) Editoryal Yenileme & Canlı Sürüm Rozeti", "Önceki",
        [
            "Editoryal Minimalizm ile Yeniden Tasarlanan Aether Reader: Sıcak Espresso, Pamuk Kağıt, Sepya ve Sinema temaları, terakota (#C86D44) vurgular, kapak görselli seri kütüphanesi, sade üst çubuk ve 'Aa' Okuma Stüdyosu açılır paneli eklendi.",
            "Gelişmiş EPUB / Manga Motoru: Seçilebilir EPUB/TXT metni (Vurgulama, Sözlük, Sesli Okuma TTS), EPUB İçindekiler (TOC) gezgini ve Manga sayfalarındaki beyaz kenarlıkları akıllıca kırpan Kenar Kırpma eklendi.",
            "Canlı Sürüm Sayacı & Güncelleme Döngüsü Düzeltmesi: Üst sağ köşeye canlı sürüm ve güncelleme durumu rozeti (vX.Y.Z) eklendi; sürekli eski sürüm öneren güncelleme döngüsü gerçek derleme sürümü kontrolüyle kökten çözüldü."
        ]),
        new("2.32.2", "2026-12-27", "Aether v2.32.2 — Akıllı Karanlık Mod Motoru & Çift Karartma Düzeltmesi", "Önceki",
        [
            "Doğal Karanlık Site Algılama: Reddit, YouTube ve GitHub gibi zaten doğal karanlık temada çalışan sitelerde parlaklık ölçümü yapılarak çift karartma ve bozuk renk terslemesi önlendi.",
            "Anlık Aç/Kapa & Site Bazlı Hatırlama: Karanlık Sayfa Zorlama kapatıldığında Chromium CDP ayarı anında sıfırlanıp sayfa yeniden boyanır; site profilleri büyük/küçük harf duyarsız tam alan adı eşleşmesiyle çalışır."
        ]),
        new("2.32.1", "2026-12-27", "Aether v2.32.1 — Reddit & Modern Site CSS Kalkan Uyumluluğu", "Önceki",
        [
            "Reddit Bozuk Stil (Unstyled HTML) Kök Düzeltmesi: ShieldsService filtre motorundaki orta yol joker (*) kesme hatası giderilerek sıralı wildcard desen eşleşmesi ve kök stil/betik koruma kalkanı eklendi; redditstatic.com ve tüm modern web uygulamalarının CSS/JS dosyaları artık eksiksiz yüklenir."
        ]),
        new("2.32.0", "2026-12-27", "Aether v2.32.0 — Kenar Çubuğunda Aether Media Player & Seçilebilir Bileşenli Setup", "Önceki",
        [
            "Kenar Çubuğunda Aether Media Player: Book Reader V2'nin hemen altında tek tıkla Aether Media Player'ı açan kısayol eklendi.",
            "Seçilebilir Kurulum Bileşenleri (Setup.exe): Aether Browser kurulum sihirbazında artık 'Aether Book Reader V2' ve 'Aether Media Player' tikli bileşenler olarak seçilebilir; seçilmeyen bileşenler kenar çubuğunda gizli kalır ve Media Player tek paket içinde isteğe bağlı kurulur."
        ]),
        new("2.31.4", "2026-12-27", "Aether v2.31.4 — Yerel Aether Media Player Doğrudan Entegrasyonu", "Önceki",
        [
            "Aether Player Entegrasyonu: İndirme Merkezi'nden tamamlanan video ve ses dosyaları (MKV, MP4, WebM, FLAC, MP3, OPUS vb.) artık tek tıkla yeni yerel Aether Media Player'da (donanım hızlandırmalı LibVLC, 10-bant EQ, çift altyazı, canlı kare önizleme, kaldığı yerden devam) açılır; Ayarlar → Medya & İndirme bölümünden açılıp kapatılabilir."
        ]),
        new("2.31.3", "2026-12-27", "Aether v2.31.3 — Ayarlanabilir Canlı Arka Plan FPS (30/60/120/Sınırsız Hz) & Delta-Time Akıcılık", "Önceki",
        [
            "Stutter'sız Delta-Time Canlı Arka Plan Motoru: Tüm yerleşik canlı arka planlar (Yıldızlar, Dalgalar, Takımyıldız, Yağmur, Akışkan, 3D Izgara, Matrix) sabit 30 FPS sınırı yerine delta-time tabanlı akıcı motora geçirildi; varsayılan 60 FPS ile takılma hissi tamamen giderildi.",
            "Ayarlanabilir FPS Seçeneği: Ayarlar → Yeni Sekme & Widget bölümünden 30 FPS (Tasarruf), 60 FPS (Akıcı), 120 FPS (Ultra) veya Sınırsız (Monitör Hz) seçilebilir; sekme gizlendiğinde yine 0% GPU'ya düşer."
        ]),
        new("2.31.2", "2026-12-27", "Aether v2.31.2 — Yeni Sekme Alt Çubuğu Sadeleştirme", "Önceki",
        [
            "Daha Sade Yeni Sekme Alt Çubuğu: 'Özelleştir' yanındaki fazladan '⌘ Ayarlar' butonu kaldırıldı; 'Özelleştir' doğrudan Yeni Sekme özelleştirme bölümüne, üst araç çubuğundaki '⌘' butonu ise Ayarlar Ana Sayfasına gider."
        ]),
        new("2.31.1", "2026-12-27", "Aether v2.31.1 — Yeni Sekme Özelleştir & Ayarlar Akıllı Bölüm Yönlendirmesi", "Önceki",
        [
            "Doğru Bölüm Yönlendirmesi: Yeni Sekme'deki 'Özelleştir' butonu artık doğrudan Ayarlar → Yeni Sekme & Özelleştirme (#sec=newtab) bölümünü, hem Yeni Sekme'deki hem üst çubuktaki '⌘ Ayarlar' butonu ise doğrudan Ayarlar Ana Sayfasını (#sec=startup) açar; açık Ayarlar sekmesi varsa çift sekme açmadan anında o bölüme geçer."
        ]),
        new("2.31.0", "2026-12-27", "Aether v2.31.0 — Brave Nightly × 3D Uzamsal Obsidian Arayüz & Tek-Tık RAM Uyku Butonu", "Önceki",
        [
            "Brave Nightly × Obsidian Void Arayüz Yükseltmesi: Aktif sekmeye elektrik mor → kızıl/turuncu 2px parlayan alt çizgi, odaklanınca parlayan yüzen Omnibox, 1-tık arka plan sekmelerini uyutma (☾ RAM Hibernation) araç çubuğu butonu ve derin obsidyen renk paleti (#09090B - #111116) eklendi.",
            "3D Uzamsal Derinlikli Yeni Sekme & %100 16 Dil Uyumu: Hızlı erişim kartları ve tüm widget'lar fareyi takip eden GPU hızlandırmalı 3D parallax eğim + cam yansıma parıltısı kazandı; arka planda sekme gizlendiğinde 0% GPU'ya düşen süzülen mor/kızıl ışık küreleri eklendi ve Yeni Sekme saat/tarih formatı 16 dilin tamamına senkronize edildi."
        ]),
        new("2.30.7", "2026-12-25", "Aether v2.30.7 — Evrensel Video Oynatıcı & Iframe Popunder / Reklam Yönlendirme Kalkanı", "Önceki",
        [
            "Evrensel Oynatıcı Iframe Popunder Kalkanı: miraculous.to, anime ve dizi/film sitelerindeki tüm gömülü video oynatıcı iframe'lerinde (vidhide, streamwish, filelions, voe, megacloud vb.) oynatıcıya tıklayınca 5-6 farklı reklam sitesine yönlendiren window.open, sentetik <a target='_blank'>.click() tuzakları ve video üstü şeffaf tıklama katmanları otomatik engellenir.",
            "Gelişmiş Pop-up & Tek Kullanımlık Reklam TLD Kalkanı: ShouldBlockPopup artık bilinen reklam/popunder ağlarını (admaven, galaksion, monetag, adsterra, clickid/zoneid vb.) her zaman engeller; agresif modda tek kullanımlık spam alan adlarına (.xyz, .top, .click, .buzz, .icu vb.) yapılan çapraz kaynaklı pop-up yönlendirmelerini de durdurur."
        ]),
        new("2.30.6", "2026-12-25", "Aether v2.30.6 — Fare Hareketleri (Mouse Gestures) Çift Tetiklenme Kök Düzeltmesi", "Önceki",
        [
            "Çift İleri/Geri (2× Back/Forward) Kökünden Çözüldü: Eski InjectedInteractionsJs ile yeni PowerSuiteService fare hareketi dinleyicisinin aynı anda çalışarak her sürüklemede 2 kez ileri/geri veya çakışan eylem tetiklemesi giderildi; tüm fare hareketleri tek ve 220ms sekme korumalı birleşik motorda toplandı.",
            "Ayarlarla Tam Uyum & Canlı Aç/Kapa: Sol/Sağ/Yukarı/Aşağı/Aşağı-Sağ/Yukarı-Aşağı hareketlerinin tamamı Ayarlar'daki özel atamalara ve dile göre HUD etiketi gösterir, pencere odağı kaybolduğunda (blur) takılı kalmaz ve Fare Hareketleri kapatıldığında açık sekmelerde yenileme gerekmeden anında devre dışı kalır."
        ]),
        new("2.30.5", "2026-12-24", "Aether v2.30.5 — War Thunder Live (GSEA) Sonsuz Oturum/Yenileme Döngüsü Devre Kesicisi", "Önceki",
        [
            "İstemci Taraflı Sonsuz Yenileme & Oturum (SSO) Döngü Koruması: live.warthunder.com'un kendi GSEA_init oturum betiğinin /feed/all/ ↔ /auth/login/ ↔ /auth/logout/ arasında sonsuz yenileme döngüsüne girmesi otomatik devre kesiciyle tespit edilip anında durdurulur; kullanıcı tıklamaları ve manuel yenilemeler etkilenmez."
        ]),
        new("2.30.4", "2026-12-24", "Aether v2.30.4 — Sonsuz Yenileme Döngüsü & Takılı Kalan Çarpı (✕) Yenileme Butonu Kök Düzeltmesi", "Önceki",
        [
            "Sonsuz Yenileme Döngüsü Kökünden Çözüldü: War Thunder Live gibi ağır/iframe içeren sitelerde alt süreç/iframe/geçici yanıt vermeme olaylarının (FrameRenderProcessExited, RenderProcessUnresponsive, GpuProcessExited) tüm sekmeyi baştan yeniden yüklemesi engellendi; gerçek çökmeler için 25 sn'de en fazla 2 kurtarma devre kesicisi eklendi ve StripTrackingParams/HTTPS-Only yönlendirme döngüleri kapatıldı.",
            "Sekme Bazlı Yükleme Durumu & Takılı Kalan Çarpı (✕) Düzeltmesi: Yenile/Durdur (↻/✕) durumu artık pencere genelinde değil her sekme için bağımsız (tab.IsLoading) tutulur; sekme değiştirildiğinde, indirme başladığında (DownloadStarting), Durdur'a basıldığında veya 18 sn güvenlik kontrolünde ✕ simgesi anında ↻ olarak düzelir."
        ]),
        new("2.30.3", "2026-12-23", "Aether v2.30.3 — Google Maps Fotoğraf Çubuğu Trusted Types (CSP) Düzeltmesi", "Önceki",
        [
            "Google Maps Trusted Types Uyumluluğu: Google Maps'in sıkı Trusted Types CSP kuralı nedeniyle innerHTML kullanımını engelleyen hata tamamen saf DOM (createElement/textContent) ile yeniden yazılarak giderildi; yüzen fotoğraf çubuğu ve HD Galeri artık Google Maps'te anında görünür ve çalışır."
        ]),
        new("2.30.2", "2026-12-23", "Aether v2.30.2 — Görev Çubuğu Kırmızı/Turuncu Yanıp Sönme & Odak Çalma Düzeltmesi", "Önceki",
        [
            "Görev Çubuğu Yanıp Sönme (Flash) Düzeltmesi: Alt pencere veya Ctrl+Tab HUD arka plandayken kapandığında başka bir uygulamadayken MainWindow.Activate() çağrılması engellendi; Aether artık başka uygulamalar açıkken görev çubuğunda kırmızı/turuncu yanıp sönmez ve odak çalmaz."
        ]),
        new("2.30.1", "2026-12-23", "Aether v2.30.1 — Acil Başlangıç Çökmesi (MutedBrush) & Tek-Örnek IPC Düzeltmesi", "Önceki",
        [
            "Başlangıç Çökmesi Giderildi: Karanlık Sayfa Zorlama butonundaki eksik 'MutedBrush' kaynak çağrısı güvenli TryFindResource + varsayılan fırça ile düzeltildi; tarayıcı artık her açılışta sorunsuz başlar.",
            "Tek-Örnek (Single-Instance) Güvenliği: Arka planda penceresiz kalan bir oturuma açılış sinyali gelirse yeni pencere otomatik oluşturulur."
        ]),
        new("2.30.0", "2026-12-23", "Aether v2.30.0 — Google Maps 1-Tık Temiz Fotoğraf & Orijinal HD Görsel İndirici", "Önceki",
        [
            "Google Maps Temiz Fotoğraf Çekici (Street View & Uydu): Google Maps açıldığında alt ortada beliren şık yüzen çubukla (veya sağ tık menüsüyle) arama çubuğu ve harita arayüzünü geçici olarak gizleyip tek tıkla tertemiz PNG çeker, Görseller klasörüne kaydeder ve panoya kopyalar; isterseniz ✦ Düzenle ile doğrudan Çizim Stüdyosu'nda açabilirsiniz.",
            "Google Maps Orijinal HD (=s0) Galeri İndirici: Mekan ve yorum fotoğraflarını tarar, Google'ın küçük önizleme adreslerini otomatik olarak orijinal tam çözünürlüklü (=s0) HD bağlantılara çevirir; tek tek veya 'Tümünü İndir (HD)' ile topluca indirebilirsiniz."
        ]),
        new("2.29.3", "2026-12-23", "Aether v2.29.3 — Google Arama Sonuçlarının Açılmaması Düzeltmesi & 1-Tık Karanlık Sayfa Zorlama", "Önceki",
        [
            "Google Arama Sonuçları & Yeni Sekme Düzeltmesi: uBlock Origin gizlilik listesindeki $urlskip / $removeparam yönlendirme kurallarının google.*/url? bağlantılarını yanlışlıkla 403 ile engellemesi giderildi; arama motoru sonuçları ve yeni sekmeler artık anında açılır.",
            "Karanlık Sayfa Zorlama Anlık Aç/Kapa: Adres çubuğuna tek tıkla karanlık sayfa zorlama (☾) butonu eklendi (Sol tık: bu siteyi aç/kapa, Sağ tık: tüm siteleri aç/kapa), Ayarlar → Görünüm bölümüne de taşındı ve kapatıldığında açık sekmeler yenileme gerekmeden anında aydınlık hale döner."
        ]),
        new("2.29.2", "2026-12-23", "Aether v2.29.2 — Görsel İndirirken Çift Konum Seçme Penceresi Düzeltmesi", "Önceki",
        [
            "Çift 'Farklı Kaydet' Penceresi Giderildi: Arama motorlarında (Google Görseller, Bing vb.) sağ tık → 'Resmi farklı kaydet...' ile indirirken WebView2'nin kendi konum penceresinden sonra Aether'in ikinci kez konum sorması düzeltildi; seçtiğiniz konum tek seferde korunur ve indirilir."
        ]),
        new("2.29.1", "2026-12-23", "Aether v2.29.1 — Kısayol Çakışma Düzeltmesi, Çoklu Monitör Ctrl+Tab HUD & 16 Dil Tamamlama", "Önceki",
        [
            "Kısayol Çakışmaları & Ölü Kod Temizlendi: Ctrl+Shift+B (Yer İmleri Çubuğu) ile çakışan Site Özel CSS (Arc Boost) kısayolu Ctrl+Alt+B'ye alındı; çift Ctrl+Shift+C tanımı tekleştirildi ve Ayarlar kısayol listesine Görsel MRU Ctrl+Tab HUD ile Yer İmleri Çubuğu eklendi.",
            "Çoklu Monitör & 16 Dil Ctrl+Tab HUD: İkincil monitörlerde tam ekran konumlandırması DPI uyumlu hale getirildi, Arapça (RTL) akış desteği eklendi ve kalan 10 dünya dilinde (PT, IT, ZH, JA, KO, AR, HI, NL, PL, UK) tüm HUD metinleri tamamlandı."
        ]),
        new("2.29.0", "2026-12-23", "Aether v2.29.0 — Yenilikçi Görsel MRU Ctrl+Tab Sekme Değiştirici HUD", "Önceki",
        [
            "Görsel MRU (Son Kullanılanlar) Ctrl+Tab Sekme Değiştirici: Ctrl+Tab ve Ctrl+Shift+Tab artık tarayıcı üzerinde süzülen şık karanlık HUD kartlarıyla açılır; hızlı bir Ctrl+Tab dokunuşu son iki sekme arasında anında geçiş yapar, Ctrl basılı tutulurken tüm sekmeleri canlı önizleme kartlarıyla gezebilirsiniz.",
            "Canlı Video Karesi & Satır İçi Kontroller: Seçili sekme kartında canlı önizleme / arka plan video karesi yenilenir; değiştiriciden çıkmadan W/Del ile sekme kapatabilir, M ile sesi susturabilir, A ile Tüm Çalışma Alanları'na geçebilir, S ile MRU/Sekme Sırası değiştirebilir, 1-9 ile anında atlayabilir veya fare tekerleği/tıklama ile seçim yapabilirsiniz."
        ]),
        new("2.28.3", "2026-12-22", "Aether v2.28.3 — Sürekli Açılan SSL Uyarı Penceresi (Popup Spam) Düzeltmesi", "Önceki",
        [
            "SSL Uyarı Penceresi Kaldırıldı (Eski Sorunsuz Davranış): 3. parti görsel/CDN/script alt kaynaklarında bile sürekli açılan engelleyici Windows SSL uyarı penceresi kaldırıldı; tarayıcı artık Chrome/Brave gibi doğal Chromium SSL davranışını (alt kaynaklarda sessiz, yalnızca ana sayfada sekme içi uyarı) kullanır."
        ]),
        new("2.28.2", "2026-12-22", "Aether v2.28.2 — Tam 24 Klavye Kısayolu Listesi & Ayarlar Tam Hata Ayıklaması", "Önceki",
        [
            "Tüm 24 Tarayıcı Kısayolu Artık Ayarlar'da: Kısayollar ve Hareketler bölümünde sadece 9 kısayol yerine Aether'in 24 kısayolunun tamamı (AI Stüdyosu, Ekran Görüntüsü, Site CSS Boost, Video Hız/Döngü, Temiz Kopyala, Medya Merkezi, Pano Geçmişi, Tarayıcı Kilidi, Okuma Modu, DevTools vb.) görüntülenip özelleştirilebilir.",
            "Tek Kısayol Deposu & 10 Kategori Tam Doğrulama: Ayarlar'daki kısayol kaydedici ile Gelişmiş Kısayol penceresi aynı CustomShortcuts deposunda birleştirildi; 10 kategorinin tamamında 105 ayar anahtarı, 176 DOM ID, 60 geçiş anahtarı ve JS sözdizimi 0 hatayla doğrulandı."
        ]),
        new("2.28.1", "2026-12-22", "Aether v2.28.1 — Brave Tarzı Sade, Mat & Hatasız Ayarlar Arayüzü", "Önceki",
        [
            "Brave Tarzı Sade Sol Menü & Mat Karanlık Tasarım: Gürültülü grup başlıkları, parlama efektleri ve iç kaydırma çubuğu kaldırıldı; sol kenarda 3px aktif vurgu çizgili temiz satırlar, ince ayraç ve altta sürüm bilgisiyle gerçek tarayıcı ayarları görünümü getirildi.",
            "Görsel Hata Düzeltmeleri: Ortadaki hatalı kaydırma çubuğu pencere kenarına alındı, Windows açılır menülerdeki (select) beyaz-üstüne-beyaz okuma hatası color-scheme: dark ile giderildi ve satır taşmaları düzeltildi."
        ]),
        new("2.28.0", "2026-12-22", "Aether v2.28.0 — Sıfırdan Tasarlanan Fresh & İnsansı Ayarlar Stüdyosu", "Önceki",
        [
            "Tamamen Yenilenen Modern Ayarlar Tasarımı: Buzlu cam 272px sol navigasyon, ortalanmış ferah 900px içerik sütunu, yumuşak ortam ışığı, 16px yuvarlatılmış yükseltilmiş kartlar ve etkileşimli satır vurgusuyla modern masaüstü tarayıcı ayarları deneyimi.",
            "Dokunsal Yeni Kontroller: Yaylı 44×24px akıcı geçiş anahtarları, modern hap düğmeler, yapışkan buzlu cam arama çubuğu ve Arapça (RTL) tam ayna desteği."
        ]),
        new("2.27.0", "2026-12-22", "Aether v2.27.0 — Yeniden Düzenlenen İnsansı Ayarlar Stüdyosu & %100 16 Dil Eşitliği", "Önceki",
        [
            "Sistematik & İnsansı Ayarlar Kategorizasyonu: Ayarlar 4 net grup / 10 düzenli kategoriye ayrıldı; 'Kısayollar ve Hareketler' ayrı bölüm oldu, arama kısayolları (yt/gh/w/tr), çoklu profil yöneticisi ve site izinleri doğrudan Ayarlar'a eklendi.",
            "%100 16 Dil Tamamlama: Yeni Sekme (RTL + 16 dil), Online AI Stüdyosu butonları, adres çubuğu sağ tık menüsü ve eksik 'menu.new_tab' çevirileri tüm dillerde tamamlandı."
        ]),
        new("2.26.0", "2026-12-22", "Aether v2.26.0 — 16 Dünya Dili & Tam Çok Dilli 3D Yenilikler Slaytları", "Önceki",
        [
            "16 Dünya Dili Desteği: Türkçe, English, Deutsch, Español, Français, Русский, Português, Italiano, 中文 (简体), 日本語, 한국어, العربية (RTL), हिन्दी, Nederlands, Polski ve Українська dilleri tüm arayüz, menüler, seçim çubuğu, güncelleme bildirimi ve Ayarlar'a eklendi.",
            "3D Yenilikler Slaytları Tam Dil Uyumu: aether://whatsnew 3D slayt sunumu artık seçili tarayıcı dilini anında takip eder, tüm başlık/buton/etiketler seçili dilde açılır ve sürüm notu metinleri yerel önbellekli otomatik çeviriyle tüm 16 dilde görüntülenir; Ayarlar'da dil değiştirildiğinde açık slayt sekmeleri de anında güncellenir."
        ]),
        new("2.25.2", "2026-12-22", "Aether v2.25.2 — Canlı Medya Sekme Önizlemesi (Arka Plan Video Akışı)", "Önceki",
        [
            "Canlı Medya Sekme Önizlemesi: Video/medya oynatan bir sekmenin üzerine imleci getirdiğinizde artık eski sabit ekran görüntüsü yerine gerçek zamanlı canlı video karesi (~3 FPS) gösterilir — sekme arka planda olsa bile çalışır, imleci çektiğinizde 0 CPU/GPU ile anında durur."
        ]),
        new("2.25.1", "2026-12-22", "Aether v2.25.1 — Ayarlar Sekmesi Kaydırma & Konum Koruma Düzeltmesi", "Önceki",
        [
            "Ayarlar Sekmesinde Konum Kaybı Giderildi: Ayarlar sayfasında bir seçenek, liste, tema veya dil değiştirildiğinde artık sayfa başa dönmez; RefreshSettingsTabPreservingStateAsync ile hem bulunduğunuz kategori hem de tam piksel kaydırma konumunuz (scrollTop) anında korunur."
        ]),
        new("2.25.0", "2026-12-22", "Aether v2.25.0 — Power Suite (Tam Sayfa Ekran Görüntüsü, Anti-Fingerprinting, Fare Hareketleri, PWA, Boosts & Çoklu Profil)", "Önceki",
        [
            "Gelişmiş Ekran Görüntüsü Stüdyosu (Ctrl+Shift+S): Tam kaydırmalı sayfa yakalama, bölge kırpma, kalem/vurgulayıcı/kutu çizimi, geri alma, panoya kopyalama ve PNG kaydetme.",
            "Gizlilik Kalkanı Paketi: Oturum bazlı Anti-Fingerprinting (Canvas/Audio Farbling), otomatik takip linki temizleyici (utm_*, fbclid, gclid, si) + 'Temiz Bağlantı Kopyala' (Ctrl+Shift+C) ve Merkezi Site İzinleri Yöneticisi.",
            "Üretkenlik & Kişiselleştirme: Adres çubuğu arama kısayolları (yt, gh, w, tr, r, g, ddg, maps), Fare Hareketleri (sağ tık + sürükle HUD), Site Özel CSS (Arc Boosts • Ctrl+Shift+B), Sekme Sesi (%25–%200) + 'Diğer Sekmeleri Sustur', Masaüstü Uygulaması Kur (PWA), Çoklu Profil, Klavye Kısayolları Düzenleyici ve Evrensel Video Hız/A-B Döngü Çubuğu (Ctrl+Shift+G).",
            "Güncelleme Bildirimi 6 Dil Düzeltmesi: Üst güncelleme çubuğu, 'Güncelle' butonu ve tam ekran güncelleme bildirimi artık TR/EN/DE/ES/FR/RU dil değişimlerinde anında güncellenir."
        ]),
        new("2.24.0", "2026-12-22", "Aether v2.24.0 — Yenilenen Online AI Stüdyosu & Hafif Mimari (Gömülü AI Kaldırıldı)", "Önceki",
        [
            "Gömülü LLamaSharp Tamamen Kaldırıldı: Ağır yerel CPU motoru ve LLamaSharp bağımlılıkları projeden tamamen temizlendi — kurulum boyutu ve bellek kullanımı ciddi oranda küçüldü.",
            "7 Online AI Servisi Tek Estetik Stüdyoda (API'siz): ChatGPT, Google Gemini, Claude, DeepSeek, Perplexity, Grok ve Microsoft Copilot şık sol kenar çubuğundan tek tıkla açılır; Aether oturumunuzu paylaşır, OAuth giriş pencerelerini sorunsuz destekler ve 'Sayfayı Özetle / Ana Noktalar / Türkçeye Çevir / Analiz Et' butonlarıyla açık sekmeyi doğrudan sohbet kutusuna aktarır.",
            "İsteğe Bağlı API Sohbet Stüdyosu: Üstteki '◈ API Sohbet' sekmesinden Gemini, Groq, OpenAI/OpenRouter veya Ollama ile şifreli sohbet geçmişi, kod kartları ve persona desteğiyle sohbet edebilirsiniz."
        ]),
        new("2.23.4", "2026-12-22", "Aether v2.23.4 — Gömülü Qwen 2.5 Hız Optimizasyonu (5x–10x Daha Hızlı İlk Yanıt)", "Önceki",
        [
            "5x–10x Daha Hızlı İlk Yanıt: Normal sohbette her mesajla birlikte 5.500 karakterlik web sayfası gönderimi kapatıldı (hızlı özet/çeviri butonları otomatik dahil eder) ve yerel CPU modu için kompakt sistem istemi (~40 token) eklendi.",
            "Optimize CPU Çekirdek & Ön-Yükleme: LLamaSharp üretim iş parçacıkları fiziksel çekirdeklere (Threads = çekirdek/2, BatchThreads = tüm çekirdekler), bağlam 2048'e ve bellek haritalama (UseMemorymap) moduna ayarlandı; pencere açılırken hazır model arka planda önceden belleğe yüklenir."
        ]),
        new("2.23.3", "2026-12-22", "Aether v2.23.3 — Gömülü Qwen 2.5 7B İndirme Linki & Büyük Model Zaman Aşımı Düzeltmesi", "Önceki",
        [
            "Qwen 2.5 7B Tek Dosya GGUF Düzeltmesi: Resmi repoda 2 parçaya bölündüğü için 404 veren Qwen 2.5 7B linki tek parçalı bartowski/Qwen2.5-7B-Instruct-GGUF (4.46 GB, HTTP 200 doğrulandı) kaynağına geçirildi ve indirme zaman aşımı 90 dakikaya çıkarıldı."
        ]),
        new("2.23.2", "2026-12-22", "Aether v2.23.2 — %100 API'siz Yapay Zeka Stüdyosu (Gömülü 5 Model + Özel .gguf + Web AI)", "Önceki",
        [
            "Gömülü API'siz Yerel AI (Otomatik İndirmeli): Artık 5 hazır Qwen 2.5 GGUF modeli (0.5B Ultra Hızlı 490 MB, 1.5B, 3B, Coder 3B, 7B) ve bilgisayardaki herhangi bir yerel .gguf dosyasını seçme desteği var; ilk mesajda model otomatik inip yanıt üretir.",
            "Yerleşik Web AI Stüdyosu (API'siz & İndirmesiz): ChatGPT, Google Gemini, Claude, DeepSeek ve Perplexity doğrudan Aether oturumunuzla AI Stüdyosu içinde çalışır; '▫ Sayfayı Özete Gönder' ve '◎ Sayfayı Çevir' butonları aktif sayfa metnini tek tıkla sohbete aktarır.",
            "Tamamen API'siz Varsayılan Deneyim: Gömülü AI, Web AI, Ollama ve Çeviri motorlarının tamamı hiçbir API anahtarı gerektirmeden çalışır (API anahtarlı sağlayıcılar isteğe bağlı olarak korunur)."
        ]),
        new("2.23.1", "2026-12-21", "Aether v2.23.1 — Tam Windows Görev Çubuğu (Taskbar) Entegrasyonu & Jump List", "Önceki",
        [
            "Görev Çubuğuna Sabitleme & Sıfır Çift İkon: Pencereye System.AppUserModel.ID, RelaunchCommand, RelaunchDisplayName ve RelaunchIcon özellikleri ile Windows Uygulama kaydı (HKCU\\Software\\Classes\\Applications\\Aether.exe) eklendi — görev çubuğuna sabitlendiğinde çift ikon oluşmaz.",
            "Sağ Tık Jump List Menüsü: Görev çubuğundaki Aether simgesine sağ tıkladığınızda Yeni Sekme, Yeni Pencere, Yeni Gizli Pencere, Aether AI Stüdyosu ve Ayarlar tek tıkla açılır.",
            "Canlı İndirme İlerleme Çubuğu & Tek Örnek Odaklama: Aktif indirmeler görev çubuğu simgesi üzerinde canlı yeşil ilerleme çubuğu olarak görünür; sabitli simgeden tekrar başlatıldığında yeni süreç açmak yerine mevcut pencere öne getirilir."
        ]),
        new("2.23.0", "2026-12-21", "Aether v2.23.0 — Tam Gelişmiş Aether AI Stüdyosu (Şifreli Sohbet Geçmişi, 5 Sağlayıcı, Kod Kartları & Persona)", "Önceki",
        [
            "Şifreli Çoklu Sohbet Geçmişi & Markdown Dışa Aktarım: Sol kenar çubuğundan '+ Yeni Sohbet' oluşturun, eski sohbetlere anında geçiş yapın veya sohbeti .md olarak kaydedin — tüm geçmiş AES-256-GCM + Windows DPAPI ile şifreli (ai_chats.json) saklanır.",
            "5 Sağlayıcı + OpenAI Uyumlu API (OpenRouter / OpenAI / DeepSeek / LM Studio): Gömülü GGUF, Gemini, Groq ve Ollama'ya ek olarak özel Base URL + API anahtarıyla OpenAI uyumlu tüm bulut veya yerel sunuculara bağlanın; seçili model artık kalıcı olarak hatırlanır.",
            "Persona, Parametreler & 1 Tıkla Sayfa Eylemleri: Asistan kişiliği (Genel, Kod Uzmanı, Araştırmacı, Çevirmen, Kısa & Net), Sıcaklık (0.0–1.2) + Özel Sistem Komutu, aktif sayfayı tek tıkla Özetle/Ana Noktalar/Çevir/Analiz Et ve ↗ Dosya Ekle (.cs/.py/.json/.md/.txt/.log) eklendi.",
            "Zengin Kod Blokları & Akış Hata Düzeltmeleri: Markdown kod blokları (```lang) tek tıkla '▤ Kodu Kopyala' kartı olarak çizilir; mesaj altı '⎘ Kopyala / ✎ Nota Kaydet / ↻ Yeniden Üret', canlı tok/s hız göstergesi eklendi; akış sonu metin kesilmesi ve 'Durdur' butonunun yanıtı silmesi hataları giderildi.",
            "Kritik Donma & StackOverflow (0xc00000fd) Düzeltmesi: Oturum kurtarma veya uyuyan sekme uyandırma sonrası İleri/Geri butonuna basıldığında GoForward/GoBack ↔ JumpToHistoryIndex arasında oluşan sonsuz döngü (StackOverflowException) tamamen giderildi."
        ]),
        new("2.22.2", "2026-12-21", "Aether v2.22.2 — Akıllı Cam Seçim Mini Çubuğu (Vurgula, Sesli Oku, Akıllı Link & Hesaplama)", "Önceki",
        [
            "Modern Cam Tasarım & Akıllı Konumlandırma: Metin seçim mini çubuğu buzlu cam (backdrop-filter), yumuşak açılış animasyonu, ikonlar ve ekranın üst sınırına yakınsa otomatik alta açılma özelliğiyle yenilendi.",
            "Yeni Akıllı Araçlar: Sayfa üstünde ✦ Vurgula (highlight), ♫ Sesli Oku (SpeechSynthesis), Kopyala onay geri bildirimi, düz metin URL seçildiğinde ↗ Bağlantıyı Aç ve matematik ifadesi seçildiğinde anlık = Hesaplama sonucu (tıkla-kopyala) eklendi.",
            "6 Dil Canlı Destek & Şifre Koruması: Tüm yeni butonlar TR/EN/DE/ES/FR/RU dillerinde anında güncellenir ve şifre (password) alanlarında asla açılmaz."
        ]),
        new("2.22.1", "2026-12-21", "Aether v2.22.1 — Metin Seçim Mini Çubuğu (Çevir / Ara / Kopyala / Not) 6 Dil Desteği", "Önceki",
        [
            "Canlı Çok Dilli Seçim Çubuğu: Web sayfalarında metin seçildiğinde açılan 'Çevir | Ara | Kopyala | Not' yüzen mini araç çubuğu artık 6 dilin tamamına (TR/EN/DE/ES/FR/RU) çevrilir ve dil değiştirildiğinde açık tüm sekmelerde yenileme gerekmeden anında güncellenir."
        ]),
        new("2.22.0", "2026-12-21", "Aether v2.22.0 — Tam Disk Şifreleme (AES-256-GCM + Windows DPAPI Encryption-at-Rest)", "Önceki",
        [
            "Tüm Kullanıcı Verileri AES-256-GCM + Windows DPAPI ile Şifrelendi: settings.json (yer imleri, widget'lar, uyarılar), session.json (açık sekmeler), clipboard_history.json (pano geçmişi), history.db (tarama geçmişi), notes.db (sayfa notları) ve okuma ilerlemesi artık kullanıcıya özel 256-bit DPAPI ana anahtarıyla şifreli saklanır.",
            "Sıfır Veri Kaybıyla Otomatik Geçiş: Mevcut eski düz metin dosyalar ve veritabanı satırları ilk açılışta şifre istemeden otomatik olarak şifreli formata dönüştürülür; başka bir kullanıcı veya bilgisayardan dosyalar okunamaz.",
            "Düz Metin URL Günlüğü Kaldırıldı: activity.log artık ziyaret edilen URL'leri diske düz metin olarak yazmaz (yalnızca canlı bellek içi debug panelinde tutulur)."
        ]),
        new("2.21.3", "2026-12-21", "Aether v2.21.3 — Tam Tarayıcı Debug: 13 Deadlock Noktası & 180+ Eksik Ayarlar Çevirisi Giderildi", "Önceki",
        [
            "Kilitlenme / Kapanış Çökmesi Koruması: DownloadService (9 nokta), MainWindow (4 nokta) ve LanShareWindow'daki arka plan senkron Dispatcher.Invoke çağrıları non-blocking, kapanışa dayanıklı UiPost / Dispatcher.BeginInvoke yapısına geçirildi.",
            "%100 6 Dilli Ayarlar Çevirisi: Ayarlar sekmesinde eksik kalan 180+ Türkçe metin (EN/DE/ES/FR/RU) SettingsTranslations.Extra.cs ile tamamlandı.",
            "Tam Kod & JS Doğrulaması: Tüm gömülü JS (YouTube/Filmmakinesi kalkanları ve Yeni Sekme widget motoru) Node.js ile sözdizimi testinden geçirildi; 67 HTML aksiyonu, 15 WebMessage tipi ve 72 Ayar anahtarı 0 ölü bağlantı ile doğrulandı."
        ]),
        new("2.21.2", "2026-12-21", "Aether v2.21.2 — Widget Galerisi Web Kartı & Geri Sayım Hızlı Giriş Formu", "Önceki",
        [
            "Web / Gömülü Kart URL Girişi: Widget Galerisinde '◎ Web / Gömülü Kart' tıklandığında artık sabit Wikipedia yerine doğrudan galeri içinde Başlık + URL giriş formu açılır; ayrıca gömülü kartın üstündeki '↗ URL' butonuyla adres sonradan tek tıkla değiştirilebilir.",
            "Geri Sayım Tarih Seçici: '⏳ Geri Sayım' kartı eklerken doğrudan galeri içinden etkinlik adı ve hedef tarih seçebilirsiniz."
        ]),
        new("2.21.1", "2026-12-21", "Aether v2.21.1 — Arama Çubuğu (Omnibox) Boşluk, Açılır Liste & URL Çözümleme Düzeltmeleri", "Önceki",
        [
            "Boşluk Yeme Hatası Giderildi: 'go lang' veya 'youtube music' gibi çok kelimeli aramalar yazarken otomatik tamamlama artık boşluk karakterini silip zorla alan adına çevirmez; ayrıca satır içi tamamlama yalnızca kök alan adını tamamlar.",
            "Takılı Kalan Açılır Liste (Popup) Düzeltildi: Yeni Sekme açıldığında öneri listesi sayfayı kapatmaz (yalnızca tıklayınca/yazınca açılır) ve pencere taşındığında, boyutlandırıldığında veya Alt+Tab yapıldığında otomatik kapanır.",
            "Tutarlı URL / Arama Ayrımı & Ok Tuşu Koruması: '1.5' veya 'v2.21.1' gibi ifadeler artık hem mevcut hem yeni sekmede doğru şekilde arama motoruna gider; ok tuşlarıyla öneri seçerken geç gelen canlı öneriler seçimi bozmaz."
        ]),
        new("2.21.0", "2026-12-21", "Aether v2.21.0 — Birleşik Widget Galerisi, Düzenleme Modu, Kart İçi Canlı Düzenleme & Sürükle-Bırak", "Önceki",
        [
            "Birleşik Widget Galerisi (Tek Tıkla Ekle / Aç-Kapat): Ayrı pencereye geçmeden doğrudan Yeni Sekme içinde açılan modern galeriden 6 hazır özel widget şablonunu (Hızlı Not, Kontrol Listesi, Link Kartı, İlerleme Çubuğu, Geri Sayım, Web Kartı) tek tıkla ekleyip tüm yerleşik widget'ları açıp kapatabilirsiniz.",
            "Düzenleme Modu & Sürükle-Bırak Sıralama: Sağ alttaki '✎ Düzenle' butonuyla kartların üzerinde boyut değiştirme (S/M/L), kaldırma, sürükle-bırak sıralama ve '+ Yeni Widget Ekle' kartı anında açılır.",
            "Kart İçi Canlı Düzenleme (Inline Edit): Hızlı Not kartına doğrudan tıklayıp yazın (otomatik kaydedilir), Kontrol Listesine kartın içinden yeni madde ekleyin, İlerleme Çubuğunu doğrudan -10 / +10 butonlarıyla güncelleyin."
        ]),
        new("2.20.1", "2026-12-21", "Aether v2.20.1 — Tam Dil Değişimi Hata Giderme & Yenilenen Ayarlar Kategorizasyonu", "Önceki",
        [
            "Dil Değişimi Kalıcı Düzeltmesi: ApplyUiLanguage() içindeki önbellek sırası hatası giderildi (artık EN/DE/ES/FR/RU ↔ TR geçişlerinde araç çubuğu ve düğmeler takılı kalmaz), dil değişimi tüm açık pencerelere anında uygulanır ve Ayarlar sekmesinde bulunduğunuz kategori korunur.",
            "Genişletilmiş 6 Dilli Çeviri Kapsamı: Ayarlar sayfası, kenar çubuğu alt bilgisi, gizlilik/bulut sync/uBlock/medya/performans başlık ve açıklamaları tüm dillerde (TR/EN/DE/ES/FR/RU) eksiksiz çevrilir.",
            "Yenilenen Ayarlar Kategorizasyonu: Kalabalık 'Gizlilik & Kalkanlar' sekmesi iki net kategoriye ayrıldı — 'Kalkanlar & uBlock' (yalnızca reklam/pop-up/filtre listeleri) ve 'Gizlilik, Şifre & Bulut' (HTTPS, çerezler, şifre kasası, eklentiler, E2EE Bulut Sync, tarayıcı kilidi ve veri temizleme)."
        ]),
        new("2.20.0", "2026-12-21", "Aether v2.20.0 — E2EE Bulut Senkronizasyonu (GitHub Gist), Alt+Tık Peek & Yumuşak Dikey Sekmeler", "Önceki",
        [
            "Şifreli Bulut Senkronizasyonu (E2EE GitHub Gist): Yer imleri, okuma listesi, özel temalar, widget'lar, çalışma alanları, konteynırlar ve web panelleri AES-256-GCM + PBKDF2 ile şifrelenip kendi gizli GitHub Gist'inizde güvenle eşitlenir (Ayarlar → Bulut Sync veya Ctrl+K).",
            "Zen / Arc Link Peek (Alt+Tık & Shift+Tık): Bağlantılara Alt+Tık veya Shift+Tık yaparak ana sekmeleri kirletmeden yüzen mini önizleme penceresinde açabilirsiniz.",
            "Yumuşak Otomatik Daralan Dikey Sekmeler: Auto-Collapse dikey sekme çubuğu artık 160ms akıcı animasyon ve 220ms ayrılma toleransı ile titremeden genişleyip daralır."
        ]),
        new("2.19.1", "2026-12-21", "Aether v2.19.1 — Tek Tık Otomatik Güncelleme & Güncel Chrome Web Store Eklenti Motoru", "Önceki",
        [
            "Sorunsuz Tek Tık GitHub Güncelleyici: Yeni sürüm Setup.exe indirildikten sonra mevcut oturum otomatik kaydedilir ve Aether kendini temizce kapatarak kurulumun dosya kilidine takılmadan tamamlanmasını sağlar.",
            "Dinamik Chrome Web Store / Edge CRX Sürümü: Mağazadan tek tık eklenti indirirken sabit eski sürüm yerine sistemdeki gerçek WebView2 Chromium sürümü gönderilerek 204 ret hataları önlendi."
        ]),
        new("2.19.0", "2026-12-21", "Aether v2.19.0 — Standart Tarayıcı Eksikleri, SSL/BasicAuth, Gizli Mod & Site Çerez Kontrolü", "Önceki",
        [
            "Sayfa Kaydetme (Ctrl+S), SSL Sertifika & HTTP Basic Auth Diyalogları: Ctrl+S ile sayfaları tek dosya (.mhtml) veya HTML olarak kaydedebilir, yerel sunucu/modem SSL sertifika hatalarında oturum bazlı 'Devam Et' seçebilir ve HTTP Basic Auth sitelerinde özel giriş penceresiyle oturum açabilirsiniz.",
            "Gelişmiş Tarama Verisi Temizleyici (Ctrl+Shift+Delete) & Site Çerez Kontrolü: Zaman aralığı (Son 1 saat / 24 saat / 7 gün / 30 gün / Tümü) ve kategori seçimiyle (Geçmiş, Çerezler, Önbellek, Site Depolama) temizlik yapabilir; adres çubuğu kilit simgesinden (Site Profili) yalnızca aktif sitenin çerez sayısını görüp tek tıkla sıfırlayabilirsiniz.",
            "Gerçek Bellek İçi Gizli Mod, Autofill Düzeltmesi & Optimizasyonlar: Normal gizli pencerede gerçek Chromium InPrivate profili aktif edildi, Şifre Kasasıyla çakışan WebView2 autofill/şifre kaydı kapatıldı, Ctrl+F aramasına 120ms debounce + kapatınca vurgu temizliği, tema uyumlu PreferredColorScheme ve eski filtre dosyalarının otomatik temizliği eklendi."
        ]),
        new("2.18.9", "2026-12-20", "Aether v2.18.9 — Twitch Açılmama Sorunu & Alan Adı Kapsamlı Filtre Düzeltmesi", "Önceki",
        [
            "Twitch (assets.twitch.tv) Engelleme Hatası Giderildi: uBlock listesindeki sadece belirli sitelere özel kurallar (ör. ||twitch.tv^$xhr,3p,domain=controlc.com) artık global engel olarak yorumlanmaz; böylece assets.twitch.tv ve benzeri site kaynakları yanlışlıkla engellenmez.",
            "Doğru 1. Parti (Same-Site) Algılama: www.twitch.tv ile assets.twitch.tv gibi aynı kök alan adına sahip alt alan adları artık 3. parti sayılmaz (GetRegistrableDomain)."
        ]),
        new("2.18.8", "2026-12-19", "Aether v2.18.8 — Saf uBlock Origin Modu & YouTube Oynatma Kurtarma Motoru", "Önceki",
        [
            "Sadece Resmi uBlock Origin (uAssets): Çakışmaya ve anti-adblock tespitine yol açan ekstra listeler (EasyList, EasyPrivacy, Peter Lowe, AdGuard TR) kaldırıldı; tarayıcı artık yalnızca 5 resmi uBlock Origin (uAssets) listesiyle çalışır ve YouTube üzerinde toplu domain engellemesi yapmadan uBlock quick-fixes motorunu kullanır.",
            "YouTube UNPLAYABLE / Sonsuz Yükleme Kurtarma (channel → oaeb → eafg): YouTube reklam engelleyici nedeniyle videoyu 'UNPLAYABLE' (answer/3037019) olarak kilitlediğinde veya 0.00 s / 0x0 tamponda dondurduğunda, giden /youtubei/v1/player istekleri uBlock Origin quick-fixes tekniğiyle otomatik clientScreen='CHANNEL' → oaeb → eafg modlarına geçirilerek video oynatılabilir akışla yeniden yüklenir.",
            "Parçalı Akış (get_watch) & Gizli Iframe Koruması: Chunked get_watch/player yanıtlarında ham metin reklam anahtarı değişimi ('adPlacements' → 'no_ads') ve YouTube'un gizli iframe üzerinden fetch() atlatma girişimini kapatan Node.prototype.appendChild kalkanı eklendi."
        ]),
        new("2.18.7", "2026-12-19", "Aether v2.18.7 — YouTube & Filmmakinesi Anti-Adblock / Reklam Kalkanı Yükseltmesi", "Önceki",
        [
            "YouTube Anti-Adblock & JSON Reklam Temizleyici: ytInitialPlayerResponse, JSON.parse, fetch ve XHR (/youtubei/v1/player, /next, /reel) yanıtlarındaki adPlacements/playerAds/adSlots verileri oynatıcı okumadan temizlenir; onAbnormalityDetected anti-adblock kancası etkisizleştirilir ve 'Reklam engelleyici tespit edildi' engeli otomatik kaldırılıp video devam ettirilir.",
            "Gizli 200 OK Ağ Kalkanı (Stealth Stub): YouTube ve film sitelerindeki adsbygoogle/pagead/ucurbeni/adbetnetwork isteklerine 403 yerine zararsız 200 OK boş yanıt döndürülerek anti-adblock ağ tuzakları aşılır.",
            "Filmmakinesi & Türk Film Siteleri Derin Koruma: DocumentCreated seviyesinde (ana sayfa + gömülü video iframe'leri dahil) checkTarget/popunder tıklama kancaları ve bahis/reklam window.open yönlendirmeleri durdurulur; şeffaf tıklama katmanları, anti-adblock uyarıları ve pre-roll reklam videoları otomatik temizlenir."
        ]),
        new("2.18.6", "2026-12-19", "Aether v2.18.6 — 0xc00000fd Çökme (StackOverflow) & Donma/Kilitlenme Kalıcı Düzeltmesi", "Önceki",
        [
            "WebView2 Ertelenmiş Kapatma & Event Temizliği: Sekme kapatma (CloseTab), konteyner taşıma, uyku ve çökme kurtarma sırasında WebView2.Dispose() artık görsel ağaçtan ve senkron WPF/COM yığınından ayrılıp arka planda güvenle çağrılır; kapatılan sekmelerin tüm olayları (UnwireTabEvents) anında çözülerek 0xc00000fd StackOverflow çökmesi giderildi.",
            "Yeniden Giriş (Re-entrancy) Korumaları & Çökme Döngüsü Devre Kesicisi: Tam ekran geçişi (OnWindowStateChanged), Win11 WM_NCHITTEST ve klavye kısayol kancasına (OnThreadPreprocessMessage) re-entrancy koruması, art arda çöken sekmelere ise 15 sn'de 3 deneme sonrası güvenli uyku devre kesicisi eklendi.",
            "UI Donması / Deadlock Giderildi: Arka plan iş parçacıklarındaki senkron Dispatcher.Invoke çağrıları non-blocking Dispatcher.BeginInvoke'a çevrildi ve settings.json kaydı atomik dosya kilidiyle korundu."
        ]),
        new("2.18.5", "2026-12-19", "Aether v2.18.5 — Brave / Chrome Standartlarında Yenilenen Arama Çubuğu (Omnibox)", "Önceki",
        [
            "Satır İçi URL Otomatik Tamamlama (Inline Autocomplete): Yer imleri ve geçmişten 'you' yazdığında 'youtube.com' satır içinde seçili tamamlanır; Enter ile doğrudan siteye gider, Backspace ile takılmadan silinir.",
            "Standart Kısayollar & 2 Aşamalı Escape: Alt+Enter yeni sekmede açar, Ctrl+Enter 'github' gibi kelimeleri 'https://www.github.com' yapar; 1. Escape açılır listeyi kapatıp mevcut sekme adresini geri yükler, 2. Escape odağı sayfaya döndürür.",
            "Akıllı URL/Arama Ayrımı & Odak Koruması: '1.5' veya 'v2.18.5' gibi ifadeler artık URL sanılmaz, 'localhost:3000' ve IP adresleri doğrudan açılır; sen yazarken sayfa yönlendirmeleri yazdığın metni ezmez ve yeni Brave tarzı 2 sütunlu öneri kartları gösterilir."
        ]),
        new("2.18.4", "2026-12-19", "Aether v2.18.4 — War Thunder Widget Çerçeveleri, Etkinlik, Hesap & İndirim Takvimi Düzeltmesi", "Önceki",
        [
            "Çerçeve & Grid Düzeltmesi: .widgets kapsayıcısı 1160px'e genişletildi, .wt-widget çakışan width/max-width hatası giderildi; tüm kartlar eşit yükseklikte, taşmayan başlık ve tabana hizalı alt bilgi çubuğuyla hizalanır.",
            "War Thunder Etkinlik Widget'ı Geliştirildi: Canlı dakika/saat/gün sayacı, 2 günlük Aşama (Stage) takibi, etkinlik türü etiketi (Araç Etkinliği / Tarih Sayfaları / Test) ve 'between ... and ...' tarih formatı desteği eklendi.",
            "War Thunder Hesap Takip & İndirim Takvimi Düzeltildi: Hesap kartına 2×2 düzenli alt istatistik kutusu + renkli Verimlilik çubuğu + odak dışı localhost:8111 polling koruması eklendi. İndirim Takvimindeki Aralık→Ocak yıl geçiş hatası düzeltildi, Kış İndirimi Oyun İçi (18–26 Ara) ve Mağaza (26 Ara–2 Oca) olarak iki faza ayrıldı, aktif indirim için kalan gün + ilerleme çubuğu eklendi."
        ]),
        new("2.18.3", "2026-12-19", "Aether v2.18.3 — Gelişmiş uBlock/AdGuard TR Motoru (Wildcard TLD, #$# & URL Yol Kuralları)", "Önceki",
        [
            "Wildcard TLD Desteği (filmmakinesi.*, hdfilmcehennemi.* vb.): AdGuard Türkçe ve uBlock Origin listelerindeki tüm 'site.*##...' kuralları artık .to/.de/.tv/.net uzantılarında eksiksiz eşleşir.",
            "AdGuard #$# CSS Enjeksiyonu & URL Yol Engelleme: Sayfa arka plan reklam giydirmelerini kaldıran '#$#' kuralları ile '||site.*/yol/reklam.js' ve '/wp-content/tanitim/*$domain=site.*' ağ engelleme kuralları eklendi.",
            "Anında DOMContentLoaded Enjeksiyonu + Native :has() Desteği: Kozmetik filtreler artık sayfa yüklenmesi bitmeden DOMContentLoaded anında uygulanır ve Chromium'un yerel :has() seçicileri desteklenir."
        ]),
        new("2.18.2", "2026-12-18", "Aether v2.18.2 — Video Çerçevesine Sabitlenen & Açılır/Kapanır İndirme Rozeti", "Önceki",
        [
            "Gerçek IDM Tarzı Video Çerçevesi Hizalaması: '◈ Bu Videoyu İndir' rozeti artık sayfanın sağ üstünü (YouTube profil/bildirim ikonlarını) kapatmaz; aktif <video> veya oynatıcı <iframe> çerçevesinin tam sağ üst köşesine hizalanır, kaydırınca takip eder ve video ekrandan çıkınca ya da tam ekranda otomatik gizlenir.",
            "Sıfır Polling (Optimize): Sürekli zamanlayıcı yerine yalnızca scroll/resize/DOM değişiminde çalışan 4px eşikli hafif izleyici + ≥2px fark olmadan Win32 konum güncellemesi yapmayan koruma eklendi.",
            "Açılır / Kapanır Ayar: Rozetin kendi menüsünden ('✕ Bu Rozeti Tamamen Kapat') veya Ayarlar → Video & Altyazı → 'Yüzen Bu Videoyu İndir Rozeti' anahtarından istediğin zaman açıp kapatabilirsin."
        ]),
        new("2.18.1", "2026-12-17", "Aether v2.18.1 — Widget Stüdyosu, Alt+Tab Odak Düzeltmesi & WT İndirim Takvimi", "Önceki",
        [
            "Gelişmiş Widget Stüdyosu (7 Tür + Hazır Şablonlar): Tek tıkla hazır şablondan Mini Not, İnteraktif Kontrol Listesi, Çoklu Hızlı Bağlantılar, Canlı Geri Sayım Sayacı, İlerleme/Hedef Çubuğu, Gömülü Web (iframe) ve Özel HTML/CSS widget'ları ekle; genişlik, yükseklik, vurgu rengi, sıraya alma (↑/↓) ve kopyalama destekli.",
            "Alt+Tab Medya & Sayfa Odak Düzeltmesi: Alt+Tab ile Aether'e döndüğünde veya küçültmeden açıldığında klavye odağı otomatik olarak aktif sekmeye (WebView2) geri verilir; YouTube/medya tuşları (Boşluk, F, oklar) tıklamadan çalışmaya devam eder.",
            "War Thunder Yıllık İndirim Takvimi Widget'ı: Ay Yeni Yılı, Mayıs, Yaz, Yıldönümü, Black Friday ve Kış indirimlerini canlı geri sayım ve durum rozetiyle (AKTİF / X gün) Yeni Sekmede gösterir."
        ]),
        new("2.18.0", "2026-12-17", "Aether v2.18.0 — GPU Optimizasyonu & Odak Dışı Video Duraklatma", "Önceki",
        [
            "Canlı Duvar Kağıdı Üstünde Blur Kapatma: Canlı video/animasyon arka planı veya Eko Mod aktifken Yeni Sekmedeki tüm kart/widget'ların 60fps backdrop-filter: blur yükü otomatik kaldırılıp koyu yarı saydam cama geçer (~%60–80 GPU düşüşü).",
            "Odak Dışı Otomatik Duraklatma: Aether penceresi arka plana alındığında veya başka uygulamaya geçildiğinde (window.blur) canlı video duvar kağıdı anında duraklatılır, geri dönünce devam eder.",
            "WebView2 & WPF GPU İnce Ayarı: Dahili GPU / Eko Mod için --disable-gpu-rasterization, --num-raster-threads=2 ve Vulkan kapatma eklendi; 'Sıfır GPU' modunda WPF arayüzü de tamamen SoftwareOnly çalışır."
        ]),
        new("2.17.9", "2026-12-17", "Aether v2.17.9 — Özel Widget'lar, GitHub Repoları & Notlardan Sekmeye Atlama", "Önceki",
        [
            "GitHub Repoları Widget'ı: Yeni Sekmedeki 'Widget'lar' menüsünden aktif edilebilir; herhangi bir GitHub kullanıcı adını yazarak son güncellenen 6 public repoyu yıldız ve dil bilgisiyle (5 dk önbellekli) canlı görüntüler.",
            "Özel Widget Ekleme & Yönetici: Yeni Sekmeye kendi Mini Not, Hızlı Bağlantı Kartı, Gömülü Web (iframe) veya Özel HTML/CSS widget'larını ekleyip düzenleyebilir, gizleyip silebilirsin.",
            "Notlar & Okuma Listesi Akıllı Yönlendirme: Bir nota veya okuma listesi öğesine tıkladığında kaynak site zaten açıksa (farklı çalışma alanında veya pencerede olsa bile) doğrudan o sekmeye geçer, açık değilse yeni sekmede açar."
        ]),
        new("2.17.8", "2026-12-17", "Aether v2.17.8 — Medya Merkezi Sadece Ses (MP3) İndirme", "Önceki",
        [
            "Video Sekmesine '♪ Sadece Ses (MP3)' Eklendi: Hem kalite açılır listesinde hem de doğrudan '↓ Video İndir' butonunun yanında tek tıkla '♪ Sadece Ses (MP3)' seçeneği yer alır (seçildiğinde altyazı kutusu otomatik devre dışı kalır).",
            "Yakalanan Akış Kartlarına '♪ MP3' Butonu: HLS ve MP4 video akış kartlarına da tek tıkla '♪ MP3' butonu eklendi; şifreli/Cloudflare korumalı HLS akışlarından bile ffmpeg ile kayıpsız MP3 ayıklanıp Müzik klasörüne kaydedilir."
        ]),
        new("2.17.7", "2026-12-17", "Aether v2.17.7 — Mod Stüdyosu Canlı Tema & Fluent Giriş Alanları", "Önceki",
        [
            "Canlı Tema Senkronizasyonu: Mod Stüdyosu penceresi, kartlar ve mod listesi artık DynamicResource kullanır; içeriden tema veya mod değiştirdiğinde pencerenin kendisi de anında yeni renklere bürünür.",
            "Yuvarlatılmış Fluent Metin Kutuları & Çift Çizim Düzeltmesi: Tüm metin girişleri odakta vurgu rengi alan yuvarlatılmış çerçevelere kavuştu, ad/simge yazarken üst banner anlık güncellenir ve seçim sırasında çift yenileme (flicker) giderildi."
        ]),
        new("2.17.6", "2026-12-17", "Aether v2.17.6 — Normal Mod Kaldırıldı, Kalıcı Tema/Konteyner & Yeni Mod Stüdyosu", "Önceki",
        [
            "Normal Mod Kaldırıldı & Varsayılan Ayarlar Butonu: Artık tarayıcı seni zorla 'Normal' moda/temaya döndürmez. Tüm modlar kullanıcıya aittir; istediğin zaman tek tıkla '↺ Varsayılan Ayarlara Dön' butonuyla sıfırlayabilirsin.",
            "Kalıcı Tema & Konteyner Tutarlılığı: Çalışma alanı değiştirirken genel temanın veya aktif mod temasının ezilmesi giderildi; özel temalar (CustomThemes) artık konteynerlerde ve modlarda tam desteklenir ve yeniden başlatmada eksiksiz hatırlanır.",
            "Yenilenen Tarayıcı Modları Stüdyosu: Canlı tema önizleme başlığı, hızlı simge seçici, Aktif Et/Kapat anahtarı, Mod Kopyalama ve tüm modları silme/düzenleme özgürlüğüyle modern Fluent arayüze kavuştu."
        ]),
        new("2.17.5", "2026-12-16", "Aether v2.17.5 — HLS Master Önceliği & Boş/Eksik MKV Koruması", "Önceki",
        [
            "Boş/Sadece Altyazılı MKV Engellendi: ffmpeg birleştirmesinde zorunlu video+ses eşlemesi (-map 0:v:0 -map 1:a:0) ve en az %45 boyut doğrulaması eklendi; 45 KB sadece altyazılı bozuk MKV oluşması imkânsız hale getirildi.",
            "Master Playlist Önceliği & Ses-Üzerine-Yazma Koruması: Çözümlenen HLS listelerinde ses (/a) akışının video (/v) önbelleğini ezmesi ve master (/m) yerine tekil ses listesinin seçilmesi tamamen giderildi."
        ]),
        new("2.17.4", "2026-12-16", "Aether v2.17.4 — Sahte HTML Altyazı Filtresi & Garantili Tek .MKV Birleştirme", "Önceki",
        [
            "Boş <track src=\"\"> Koruması: ArtPlayer gibi oynatıcıların boş <track src=\"\"> etiketinin sayfa HTML'ini (location.href) sahte altyazı gibi yakalayıp ffmpeg birleştirmesini bozması kesin olarak engellendi.",
            "Sıkı Altyazı Doğrulama & Dayanıklı Tek-Parça MKV Gömme: HTML/JSON yanıtları ve zaman damgasız dosyalar reddedilir; birden fazla altyazıdan biri bozuk olsa bile geçerli altyazı(lar) tek bir .mkv dosyasının içine kayıpsız gömülür."
        ]),
        new("2.17.3", "2026-12-16", "Aether v2.17.3 — Kesin Tek Dosya (MKV/MP4) Altyazı Gömme Düzeltmesi", "Önceki",
        [
            "fMP4 HLS, Direct MP4 & yt-dlp Tek Dosya Altyazı Birleştirme: .ass fansub altyazıları bulunan fMP4 ve direkt MP4 akışlarında otomatik .mkv konteynerine kayıpsız yükseltme ve eski ham .mp4 dosyasının silinmesi eklendi.",
            "Opsiyonel Altyazı Map (-map X:s:0?) & Temiz Klasör: Birden fazla altyazı kanalından biri bozuk olsa bile diğeri kayıpsız gömülür; gömme başarılı olduğunda klasörde ayrı .ass / .srt dosyası bırakılmaz (yalnızca tek 1 bütün video dosyası)."
        ]),
        new("2.17.2", "2026-12-16", "Aether v2.17.2 — Tam Tarayıcı Debug & Yüzen IDM 3'ü 1 Arada Senkronizasyonu", "Önceki",
        [
            "Yüzen Video İndir Rozeti (IDM Badge) Tam Senkronizasyon: Video üstündeki yüzen '◈ Video İndir' rozeti de artık Cloudflare WebView2 fetch köprüsü, JS çözümlü şifreli .m3u8 ve otomatik .ass/.srt altyazı gömme (tek .mkv/.mp4) ile çalışır.",
            "Tam Kod Tabanı Denetimi (0 Hata, 0 Uyarı, 0 Eksik DOM/XAML Kaynağı): Tüm 22 sekme event aboneliği simetrik doğrulandı, tüm timer ve WebView2 kapanışları kontrol edildi ve async UI olaylarına crash koruması eklendi."
        ]),
        new("2.17.1", "2026-12-16", "Aether v2.17.1 — Web Panel Medya Devamı (Resume) Düzeltmesi", "Önceki",
        [
            "Web Panel Kaldığı Yerden Devam Etme Düzeltildi: Açılış yönlendirmelerinde (m.youtube / &list=) kaydedilen saniyenin sıfırlanması, panel kapanırken SuspendTabAsync yarış durumu ve tarayıcı doğrudan kapatılınca saniye kaybı giderildi.",
            "10 Saniyelik Canlı Konum Kaydı + NavigationCompleted Kancalı Seek: Aktif/çalmakta olan Web Panelleri her 10 saniyede bir tam medya saniyesini kaydeder; yeniden açıldığında DOM hazır olunca (artı YouTube &t=XXs çift garantisiyle) kaldığı saniyeye otomatik sarar."
        ]),
        new("2.17.0", "2026-12-16", "Aether v2.17.0 — 3'ü 1 Arada Video+Ses+Altyazı MKV/MP4, Yeni Şifre Kasası, GX Control & Esnek Kenar Çubuğu", "Önceki",
        [
            "Tek Bütün Dosyada 3'ü 1 Arada İndirme (Video + Ses + Altyazı): Şifreli .m3u8 ve cross-origin iframe <track>/WebVTT/ASS altyazıları otomatik yakalanır; .ass fansub varsa doğrudan tek .mkv, .srt varsa tek .mp4 içine gömülür (ekstra ayrı altyazı dosyası bırakmaz). Medya Merkezi'nde ★ ANA (Video+Ses+Altyazı) rozetiyle tek bakışta seçilir.",
            "Ayarlanabilir 5 İndirme Lokasyonu & Konum Sor: Genel, Video, Müzik, Manhwa ve E-Kitap klasörleri Ayarlar'dan veya Medya Merkezi'nden tek tıkla değiştirilebilir; 'Her İndirmeden Önce Konum Sor' hem tarayıcı hem IDM/Medya Merkezi indirmelerinde çalışır.",
            "Yeni Şifreli Şifre Kasası & İsteğe Bağlı Giriş Kaydetme (Autofill Yok): Modern kart arayüzü, 18 karakterli kriptografik şifre üretici, canlı şifre gücü ölçer, CSV içe/dışa aktarma ve sitelere girişte isteğe bağlı 'Şifre Kasasına Kaydet?' penceresi (otomatik doldurma kapalı).",
            "Aether GX Control, Geliştirilmiş Çevirmen & 4 Yönlü Kenar Çubuğu: Canlı RAM/JS/Uyku KPI kartlı yeni GX Control, hızlı dil çipli ve takaslı (⇄) Aether Çevirmen, Sol/Sağ/Üst/Alt konumlanabilir Kenar Çubuğu ve yeni Web Panelleri ikonu.",
            "Tam Karanlık Fluent Arayüz, Tek Örnek Alt Pencereler & Yönlendirme Düzeltmeleri: Tüm araç pencerelerine Windows 11 koyu başlık çubuğu, ince 7px karanlık scrollbar, tek örnek (single-instance) koruması, alt pencere kapanış odak/Z-order düzeltmesi, 6 dil anında yenileme, HTTPS-Only, OAuth popup koruması, localhost:PORT ve tam aether:// iç yönlendirmeleri."
        ]),
        new("2.16.5", "2026-12-16", "Aether v2.16.5 — Tam 6 Dil Çevirisi, Web Panel Medya Devamı, Alan Uyutma & IDM WebView2 Köprüsü", "Önceki",
        [
            "Tam 6 Dil Çevirisi (Türkçe, English, Deutsch, Español, Français, Русский): Ayarlar alt-kategori şeritleri, tüm başlıklar, sağ tık menüleri ve Çalışma Alanı / Mod arayüzü seçilen dile anında eksiksiz çevrilir.",
            "Karanlık Fluent Mod & Akordeon Düzeltmesi + YouTube SponsorBlock Fix: Tarayıcı Modları geçişindeki tema/sidebar tutarsızlıkları, beyaz açılır liste/akordeon renk sorunları ve YouTube Trusted Types kaynaklı boş mavi rozet hatası giderildi.",
            "Kalıcı Sekme Geri/İleri Geçmişi & Kapatılan Sekmeler: Tarayıcı kapatılıp açıldığında her sekmenin kendi geri/ileri geçmişi (son 20 adres) ve Ctrl+Shift+T kapatılan sekmeler listesi (son 25 sekme) eksiksiz korunur.",
            "Çalışma Alanı & Konteyner Uyutma: Üstteki Çalışma Alanı menüsünden diğer tüm alanları veya konteynerleri tek tıkla uykuya alabilir ya da 'Alan Değiştirince Diğerlerini Otomatik Uyut' seçeneğiyle RAM/GPU kullanımını minimumda tutabilirsin.",
            "Web Panel Kaldığı Yerden Medya Devamı & Ana Sayfa (⌂): Spotify, YouTube ve YouTube Music web panellerinde son açık sayfa ve medya saniyesi hatırlanır; paneli açtığında kaldığın saniyeden devam eder, ⌂ tuşuyla site ana sayfasına dönersin.",
            "IDM HLS WebView2 Fetch Köprüsü & Kalkanlar Güncelleme Göstergesi: Cloudflare/403 korumalı m3u8 akışları tarayıcı oturumu üzerinden doğrudan indirilebilir; Kalkanlar penceresi artık aktif liste sayısını ve son senkronizasyon saatini anlık gösterir."
        ]),
        new("2.16.4", "2026-12-15", "Aether v2.16.4 — Büyük GPU & RAM Optimizasyonu (EcoQoS, 30 FPS Yeni Sekme, Akıllı Dondurma)", "Önceki",
        [
            "Yeni Sekme GPU Yükü %70–80 Azaltıldı: Tüm canlı duvar kağıdı animasyonları sekme gizliyken tamamen durur (%0 GPU), görünürken 30 FPS sınırıyla akıcı çalışır; Parallax efekti fare durunca kendini kapatır ve ağır cam bulanıklığı hafifletildi.",
            "Windows 11 EcoQoS & Dengeli Bellek Sınırı: Arka plan Chromium süreçleri için UseEcoQoSForBackgroundProcess (Verimlilik Modu) ve dengeli renderer/V8 bellek sınırı etkinleştirildi.",
            "Anında Arka Plan Bellek Düşürme: Başka sekmeye geçince veya Web Panel çekmecesi kapanınca ses çalmayan arka plan sekmeleri ve Web Panelleri anında Low bellek moduna geçip dondurulur, geri dönünce 0 ms'de tam hıza çıkar.",
            "Hafifletilmiş WPF Arayüzü: Boşta arka plan zamanlayıcıları seyreltildi ve açılır menü gölge yarıçapları düşürülerek GPU yükü azaltıldı."
        ]),
        new("2.16.3", "2026-12-15", "Aether v2.16.3 — 6 Dil Desteği, Sekmeyi Çalışma Alanına & Konteynere Yerinde Taşıma", "Önceki",
        [
            "6 Dil Desteği + Otomatik Windows Algılama: Türkçe, English, Deutsch, Español, Français ve Русский dilleri eklendi. Ayarlar'dan tek tıkla yeniden başlatmadan tüm arayüz, menüler, yeni sekme ve WebView2 dili anında değişir.",
            "Sekmeyi Çalışma Alanına Taşı: Herhangi bir sekmeye sağ tıklayıp 'Çalışma Alanına Taşı' menüsünden sayfa yenilenmeden ve müzik/video kesilmeden başka bir çalışma alanına (Genel, İş, Medya, Oyun vb.) gönderebilirsin.",
            "Sekmeyi Konteynere Yerinde Taşıma Düzeltmesi: Sağ tıkla konteyner değiştirirken artık kopya sekme açılmaz; mevcut sekme tam bulunduğu sırada yeni konteynere taşınır.",
            "Sistematik Sekme & Config İyileştirmeleri (9 Düzeltme): Ctrl+Tab / Ctrl+1..9 ve 'Diğer/Sağdaki Sekmeleri Kapat' artık sadece aktif çalışma alanını etkiler; Ctrl+Shift+T kapatılan sekmeyi eski konteyner, grup, çalışma alanı ve sırasıyla geri açar; sabitli sekme bölgesi koruması, TabAccentLine, Dikey Sekme genişliği ve Ctrl+Shift+D çoğaltma kısayolu eklendi."
        ]),
        new("2.16.2", "2026-12-15", "Aether v2.16.2 — Otomatik GitHub Güncelleyici, Chrome/Edge/Brave Aktarıcı & Okuyucu Modu Kısayolu", "Önceki",
        [
            "Varsayılan GitHub Otomatik Güncelleyici (MrGazMask26/AetherBrowser): Tarayıcı açılışında yeni sürümleri arka planda otomatik kontrol eder, canlı ilerleme yüzdesiyle Setup.exe indirir ve tek tıkla günceller (Ayarlar → Sürüm Geçmişi'nden de anında kontrol edilebilir).",
            "Chrome / Edge / Brave Yer İmi İçe Aktarıcı: Bilgisayarındaki mevcut tarayıcılardan tüm yer imlerini tek tıkla ve yinelenmeden Aether'e aktar.",
            "Tek Tık Okuyucu Modu (F9) & Profil Yedekleme UI: Adres çubuğuna doğrudan Okuyucu Modu ikonu, Ayarlar'a ise .aetherbackup Profil Yedekleme / Geri Yükleme butonları eklendi.",
            "Kilit Korumalı Setup.exe Yükseltmesi: Tarayıcı açıkken yeni sürüme geçildiğinde dosya kilidi hatası vermeden eski süreci güvenle kapatıp günceller."
        ]),
        new("2.16.1", "2026-12-15", "Aether v2.16.1 — IDM 403 Düzeltmesi, Okuyucu Modu, Sekme Arama, Yedekleme & GitHub Güncelleyici", "Önceki",
        [
            "IDM 403 Forbidden Düzeltmesi & Akıllı yt-dlp Yedeği: Korumalı video akışlarında gerçek tarayıcı User-Agent'ı, akışa özel host çerezleri ve Referer/Origin başlıkları korunur; 403 dönen akışlarda Referer'sız yeniden deneme ve otomatik yt-dlp devralması eklendi.",
            "IDM Hız Limiti & Yarım Kalan İndirmeleri Kurtarma: İndirme çekmecesine canlı hız sınırı (Sınırsız / 2 / 5 / 10 MB/s) ve tarayıcı yeniden açıldığında yarım kalmış .aetherdl indirmelerini otomatik geri yükleme desteği eklendi.",
            "Okuyucu Modu (F9) & Sekme Arama (Ctrl+Shift+A): Herhangi bir haber veya makaleyi dikkat dağıtan öğelerden arındırarak tek tıkla okuma görünümüne geçebilir; Ctrl+Shift+A ile açık ve son kapatılan tüm sekmelerde anında arama yapabilirsin.",
            "Tek Tıkla Profil Yedekleme (.aetherbackup) & Chrome/Edge/Brave Yer İmi İçe Aktarma: Tüm ayar, yer imi, konteynır ve modlarını tek dosyada yedekleyip geri yükleyebilir; Chrome, Edge ve Brave yer imlerini tek tıkla Aether'e aktarabilirsin.",
            "GitHub Releases Otomatik Güncelleyici: Ayarlar → Sürüm Geçmişi bölümünden GitHub deponu bağlayarak yeni sürümleri açılışta otomatik kontrol edip tek tıkla indirip kurabilirsin."
        ]),
        new("2.16.0", "2026-12-15", "Aether v2.16 — Oyuncu & Üretkenlik Sürümü (Modlar, SponsorBlock, Oyun Algılama, Konteynırlar)", "Önceki",
        [
            "Otomatik Oyun Algılama (Auto Game Mode): Bilgisayarda War Thunder, CS2, Valorant, Elden Ring, GTA V, Cyberpunk 2077 ve 40+ popüler oyundan biri açıldığında Aether bunu arka planda sıfır yükle algılar; otomatik olarak ❖ Eğlence / Oyun + Eko Modu'na geçer, ses çalmayan arka plan sekmelerini dondurur ve oyun kapanınca önceki moduna geri döner.",
            "Yerleşik Gizlilik Odaklı YouTube SponsorBlock: SHA-256 hash ön-ek sorgusuyla YouTube videolarındaki sponsor, kendi tanıtımı, giriş/çıkış ve abone hatırlatma bölümlerini otomatik atlar; sol altta tek tık 'Geri Al' düğmeli zarif bildirim gösterir (Kalkanlar menüsünden tek tıkla aç/kapat).",
            "Geliştirilmiş Çerez (GDPR) Banner Kapatıcı & Ücretsiz Oyun Radarı: OneTrust, Cookiebot, Quantcast, Didomi, Funding Choices gibi çerez duvarlarını gizlilik odaklı 'Reddet' önceliğiyle otomatik kapatır; Yeni Sekme'ye canlı Epic Games Haftalık Ücretsiz Oyun Radarı widget'ı eklendi.",
            "Tek Tık Tarayıcı Modları (Normal • İş / Ofis • Eğlence / Oyun • Özelleştirilmiş): Üst çubuktaki mod seçiciyle tek tıkla ofis/odak ortamına (sade tema, sessiz arayüz, canlı duvar kağıdı/widget gizleme, dikkat dağıtıcı site Odak Koruması) veya oyun ortamına geçebilir, Mod Stüdyosu'nda sınırsız özel mod oluşturabilirsin.",
            "Chrome/Brave Tarzı Sekme Grupları & Özel Temalı Konteynırlar: Sekme grupları artık otomatik yan yana toplanır, sürükle-bırakla gruba girip çıkar ve Dikey Sekmelerde katlanır. Konteynırlarda yeni sekme/link açarken hesap izolasyonu ve kurulu Chrome eklentileri korunur; her konteynıra 18 tema arasından ayrı tema atanabilir. Ayrıca Web Panellerine YouTube & YouTube Music, %0–%200 ses mikseri ve masaüstü/mobil geçiş düzeltmesi eklendi."
        ]),
        new("2.15.0", "2026-12-12", "Aether AI Stüdyo: Gömülü Qwen 2.5 (Ollama'sız) + Gemini 2.5 Flash + Groq 70B", "Önceki",
        [
            "Gömülü Yerel AI (LLamaSharp + Qwen 2.5 — Ollama Gerekmez): Harici Ollama kurmadan doğrudan Aether.exe içinde çalışan yerel yapay zeka motoru eklendi. Sohbet penceresinden tek tıkla Qwen 2.5 3B (1.96 GB, güçlü Türkçe) veya Qwen 2.5 1.5B (1.04 GB, ultra hızlı) GGUF modelini indirip %100 internetsiz kullanabilirsin; pencereyi kapatınca bellekten tamamen boşaltılır (0 MB RAM).",
            "Amiral Gemisi Bulut Seçenekleri (Gemini 2.5 Flash & Groq Llama 3.3 70B): Sıfır RAM tüketimiyle en üst düzey yapay zeka hızı ve kalitesi için tek tıkla Gemini 2.5 Flash/Pro veya Groq 70B motoruna geçebilirsin; API anahtarların Windows DPAPI/AES ile şifreli saklanır.",
            "Tam Tarayıcı Ajanı & Çok Turlu Akışlı Sohbet (Ctrl+Shift+O): Hangi motoru seçersen seç tümü kelime kelime canlı akış (streaming), aktif sayfa içeriğini anlama, entegre mikrofon ve Aether'ın Google Asistan eylem motoruyla (site açma, uzun YouTube video/skeç seçme, War Thunder indirim/etkinlik, zamanlayıcı, canlı kur, sekme/medya kontrolü) tam uyumlu çalışır."
        ]),
        new("2.14.0", "2026-12-12", "Google Asistan Seviyesi Eylem Motoru & Yeni Nesil Ses Tanıma (Large-v3-Turbo)", "Önceki",
        [
            "Whisper Large-v3-Turbo & Ses İyileştirme: Türkçe + İngilizce karışık konuşma ve aksanlarda çok yüksek doğruluk için 'large-v3-turbo (574 MB)' ve 'medium (539 MB)' modelleri eklendi. Kayıt öncesi otomatik ses seviyeleme (AGC), DC filtre, sessizlik kırpma, tarayıcı sözlük yönlendirmesi ve fonetik aksan düzeltici ('gaycin' → 'gaijin', 'vor tandır' → 'war thunder', 'tiviç' → 'twitch') eklendi.",
            "Zincir Komutlar ('ve' ile Çoklu Eylem): Tek cümlede birden fazla iş yaptırabilirsin — örneğin 'Gaijin marketi aç ve karanlık modu aç' veya 'YouTube'da lofi aç ve sesi %60 yap' komutları sırayla otomatik uygulanır.",
            "Açık Sekme & Medya Kontrolü: 'Twitch sekmesine geç', 'YouTube sekmesini kapat', 'Spotify'ı sustur', 'sesi %140 yap', 'videoyu durdur', '2 dakika ileri sar', 'hızı 1.5 yap' ve 'yer imlerine ekle' gibi doğrudan müdahale komutları eklendi.",
            "Zamanlayıcılar, Anlık Matematik / Birim & Canlı Döviz: '10 dakika sonra mola hatırlat' ile arka planda gerçek sesli hatırlatıcı kurabilir; '45 çarpı 18 kaç eder', '250 mil kaç km', '150 dolar kaç TL' gibi soruları Google'a atmadan anında cevap kartında görebilirsin.",
            "Windows Uygulama & Klasör Başlatıcı: 'İndirilenler klasörünü aç', 'Kareler klasörünü aç', 'Masaüstünü aç', 'Not Defteri aç', 'Hesap Makinesi aç', 'Steam uygulaması aç' ve 'Discord uygulaması aç' komutlarıyla sistemine doğrudan erişebilirsin."
        ]),
        new("2.13.0", "2026-12-12", "Aether Yerel AI Sohbet & Tarayıcı Ajanı (Streaming Chat + Tool-Calling)", "Önceki",
        [
            "Gerçek Çok Turlu Sohbet & Akışlı Yanıtlar (Ctrl+Shift+O): Eski tek seferlik özet kutusu tamamen yenilendi. Artık Ollama /api/chat üzerinden sohbet geçmişini hatırlayan, yanıtları kelime kelime canlı akıtan (streaming) ve istenildiğinde 'Durdur' ile kesilebilen gerçek bir yapay zeka sohbet penceresi var.",
            "Otomatik Yerel Model Keşfi & Canlı Durum: Bilgisayarındaki Ollama sunucusu (localhost:11434) otomatik taranır, yüklü tüm modellerin (llama3.2, qwen2.5, gemma3 vb.) açılır listede görünür; yeşil/sarı göstergeyle bağlantı durumunu anlık takip edebilirsin.",
            "Tarayıcı Ajanı (Tool-Calling) Yeteneği: Aether AI sadece metin yazmaz — sohbet içinde 'Gaijin marketi aç', 'Rastgele bir ÇGH 2 videosu aç', 'War Thunder indirimleri neler?' veya 'Bu sayfayı çevir' dediğinde tarayıcı aksiyonlarını doğrudan çalıştırır (üstelik tarayıcı komutları Ollama kapalıyken de çalışır).",
            "Aktif Sayfa Bağlamı & Entegre Mikrofon: 'Aktif sayfa içeriğini dahil et' kutusuyla açık makale/site hakkında derinlemesine sohbet edebilir, sohbet kutusundaki mikrofon simgesiyle doğrudan sesli soru sorabilir ve her yanıtı tek tıkla kopyalayabilirsin."
        ]),
        new("2.12.0", "2026-12-11", "Yerel Sesli Yapay Zeka Asistanı (Offline Whisper + Anlık Ses + Ollama)", "Önceki",
        [
            "Sesli Asistanı Açma (Alt+Space & Mikrofon): Adres çubuğundaki mikrofon simgesine tıklayarak veya herhangi bir sayfadayken Alt+Space tuşlarına basarak minimal yüzen Sesli Asistan çubuğunu açabilirsin. Açıldığı anda dinlemeye başlar; istersen metin kutusuna yazıp Enter ile de komut verebilirsin.",
            "Hibrit Ses Tanıma (Offline Whisper + Anlık Windows): Anlık Windows Ses Motoru 0 MB ile kurulum beklemeden hemen çalışır. %100 internetsiz ve yüksek Türkçe doğruluk için sağ alttaki 'Offline Whisper İndir' butonuyla GGML base (142 MB) veya small (466 MB) modelini tek tıkla indirebilirsin; sessizlik algılayıcı (VAD) konuşman bitince kaydı otomatik işler.",
            "Sesle Site, Yer İmi ve Uzantı (Eklenti) Açma: 'YouTube aç', 'Twitch aç', 'War Thunder aç', 'Spotify aç' veya doğrudan alan adı söylemen yeterli. Ayrıca kayıtlı yer imlerini ve yüklü eklentilerini adlarıyla söyleyerek doğrudan açabilir, 'eklentileri aç' diyerek Eklenti Yöneticisi'ne ulaşabilirsin.",
            "Sesle Genel ve Site İçi Akıllı Arama: 'War Thunder indirimleri ara' diyerek varsayılan arama motorunda arayabilir ya da 'YouTube'da [konu] ara', 'Twitch'te [kanal] aç', 'Spotify'da [şarkı] ara' komutlarıyla doğrudan site içinde arama başlatabilirsin.",
            "24+ Sesli Tarayıcı Kontrol Komutu (<5 ms): 'Yeni sekme', 'gizli pencere', 'sekmeyi kapat', 'kapattığım sekmeyi aç', 'sayfayı çevir', 'PiP aç', 'kare yakala', 'ekran görüntüsü', 'bölünmüş ekran', 'karanlık mod', 'sesi kapat', 'görev yöneticisi', 'pano geçmişi', 'sekmeleri uyut', 'kitap okuyucu' ve 'tarayıcıyı kilitle' komutları anında yerel motorda çalışır.",
            "Yerel Ollama LLM Yönlendirici (Serbest Doğal Dil): Kural dışı serbest cümleler kurduğunda veya 'bu sayfayı özetle' dediğinde bilgisayarındaki yerel Ollama (localhost:11434) devreye girerek isteğini tarayıcı aksiyonuna çevirir; Ollama kapalıysa akıllıca web aramasına yönlendirir."
        ]),
        new("2.11.0", "2026-12-10", "El İşçiliği Tasarım Yenilemesi (Win11 Fluent & Linear Minimalizm)", "Önceki",
        [
            "Sakin ve rafine tarayıcı çerçevesi: araç çubuğundaki ağır kutu kenarlıkları kaldırılıp yalnızca üzerine gelince beliren hayalet (ghost) pill butonlara geçildi; güncelleme çubuğu, tam ekran bildirimi ve kilit ekranı parıltısız, tek renkli Fluent tasarımına kavuştu.",
            "Emoji kalabalığından arındırılmış sağ tık menüleri: hem web sayfası hem sekme sağ tık menüleri temiz alt menüler ve ayırıcı çizgilerle gerçek bir masaüstü tarayıcı düzenine geçirildi.",
            "Editoryal Yeni Sekme sayfası: abartılı gradyan başlık ve neon parlama halkaları kaldırıldı; ince 1 px cam yüzeyler, tabular-nums saat tipografisi ve sade alt dock eklendi.",
            "Linear / macOS kalitesinde Ayarlar Stüdyosu: neon radyal arka planlar kaldırıldı, 8 kategori sekmesinin tamamı tek renkli ince SVG ikonlarla yenilendi ve katmanlı 1 px yüzey hiyerarşisi kuruldu."
        ]),
        new("2.10.0", "2026-12-09", "Güç Kullanıcısı Paketi: Görev Yöneticisi, Site Profilleri, Oto-Yenileme, Kare Yakalama, Pano Kasası & Yeni Sekme Medya", "Önceki",
        [
            "Tarayıcı Görev Yöneticisi (Shift+Esc): Aether çekirdeği, WebView2 süreçleri ve her açık sekmenin canlı RAM/CPU tüketimini izle; tek tıkla sekme uyut, odaklan veya kapat.",
            "Site Bazlı Kalıcı Profiller (Adres Çubuğu Kilit Simgesi): Her site için ayrı Zoom oranı (%50–%200), ayrı Ses seviyesi (%0–%300), yerel Blink Karanlık Mod ve Kamera/Mikrofon/Bildirim izinlerini otomatik hatırla.",
            "Sekme Otomatik Yenileyici (Auto-Reload): Sekmeye sağ tıkla 15 sn / 30 sn / 1 dk / 5 dk / 10 dk otomatik yenileme kur; sekme üzerinde canlı geri sayım rozeti (↻) gör.",
            "Video & Yayın Anlık Kare Yakalayıcı (Ctrl+Shift+F veya ▸‖ Medya Menüsü): YouTube/Twitch videolarından oynatıcı arayüzü olmadan tam çözünürlüklü PNG kare çekip hem klasöre kaydet hem panoya kopyala.",
            "Tarayıcı İçi Pano Geçmişi (Ctrl+Shift+V): Kopyaladığın son 30 metin/bağlantıyı arayabilir, sabitleyebilir ve tek tıkla aktif sekmeye yapıştırabilirsin (kilitliyken ve şifre hash'lerinde otomatik korumalı).",
            "Yeni Sekme Mini Medya Kontrol Widget'ı: Arka planda çalan YouTube/Twitch/Spotify sekmesini doğrudan ana sayfadan oynat/duraklat, ileri-geri sar, sustur veya sekmeye geç; ⬡ Widget'lar menüsünden tek tıkla aç/kapat."
        ]),
        new("2.9.0", "2026-12-09", "Aether Wallpaper Studio (Wallpaper Engine Mantığı), Chrome/Brave Omnibox & Brave Content Filtering", "Önceki",
        [
            "Aether Wallpaper Studio: Video (.mp4/.webm), interaktif HTML5/WebGL sahneleri ve Steam Wallpaper Engine (AppID 431960) tek tık tarayıcısı, oynatma listesi (Playlist), 3D Fare Parallax, canlı doygunluk/ton/ses kontrolleri ve arka planda %0 GPU otomatik duraklatma.",
            "Düzenli Renk Şemaları Katalogları: Kategori sekmeleri, anlık arama kutusu, 3 renk noktalı eşit hizalı kompakt kartlar ve kaydırılabilir vitrin.",
            "Brave Nightly İçerik Filtreleme (Content Filtering & ##+js(...) Scriptlets): vaft-ublock-origin, no-fetch-if, set-constant ve özel kozmetik/ağ kuralları.",
            "Chrome/Brave tarzı Canlı Arama Önerileri (Google/DuckDuckGo/Bing OpenSearch API) ve günlük War Thunder / Gaijin Store indirim takip widget'ı."
        ]),
        new("2.8.0", "2026-12-07", "PDF Not Alma & Vurgulama Stüdyosu, Bulutsuz QR/LAN Paylaşım & Gelişmiş Sekme Grupları", "Önceki",
        [
            "Tarayıcı İçi PDF Not Alma & Vurgulama Stüdyosu: 4 renk fosforlu vurgulayıcı, kalem, silgi, sayfa bazlı yapışkan notlar, otomatik kalıcı kayıt ve PNG / Markdown (.md) dışa aktarma.",
            "Bulutsuz Yerel Ağ (QR / LAN) Sekme Paylaşımı: Aynı Wi-Fi ağındaki telefonundan QR kodu okutarak PC sekmelerini aç veya telefondan PC'ye tek dokunuşla link/sekme gönder.",
            "Sekme Grupları Yeniden Sıralama & Özel Renk Seçici: Grup başlıklarını sürükleyerek tüm grubu blok halinde yeniden sırala, sağ tıkla özel HEX renk & grup adı belirle.",
            "Tarayıcı İçi Tam Ekran Kilit + 3+ Hatalı Denemede 30 sn Bekleme ve E-posta (SMTP) / SMS / Webhook Güvenlik Uyarısı."
        ]),
        new("2.7.0", "2026-12-07", "Güç Araçları Paketi, Auto-PiP & Sinema Filtreleri, Book Reader V2 Yükseltmeleri", "Önceki",
        [
            "PiP Motoru Düzeltildi & Auto-PiP: Chromium CDP userGesture=true + Shadow DOM/iframe taraması ile PiP artık YouTube/Twitch/tüm sitelerde hatasız çalışır; sekme değiştirince otomatik PiP opsiyonu eklendi.",
            "Çoklu Sekme Seçimi (Ctrl/Shift+Tık → Toplu Uyut/Kapat) ve Sekme Erteleme / Snooze (1 saat, 2 saat, Yarın 09:00 otomatik geri açılış).",
            "Canlı Sinema Video Filtreleri (Parlaklık, Kontrast, Doygunluk + 21:9 UltraWide Kırpma) ve Hover Zoom (görsel üzerine gelince tam boy önizleme).",
            "Tarayıcı Kilidi (Ctrl+Shift+L PIN ekranı), Ekran Alıntısı & Çizim/Sansür (Snip & Annotate), Bu Siteyi Yak (yalnızca aktif sitenin çerez/depolamasını sil) ve Anında QR Kod Paylaşımı.",
            "Book Reader V2: Göz Koruma Filtreleri (Sepya / Gece / Kehribar), Webtoon altta otomatik sonraki bölüm geçişi ve Çift Sayfa Kapak Hizalama (1. sayfa tek, 2-3 / 4-5 eşleşme)."
        ]),
        new("2.6.0", "2026-12-07", "Görsel Kısayol Kaydedici, Book Reader V2 EPUB/RTL & Canlı Sekme Grupları", "Önceki",
        [
            "Görsel Klavye Kısayolu (Hotkey) Kaydedicisi: her tarayıcı komutuna ayarlardan tek tıkla özel tuş kombinasyonu ata.",
            "Book Reader V2'ye yerleşik EPUB okuyucu ve Çift Sayfa modunda Manga Sağdan-Sola (RTL) okuma yönü eklendi.",
            "Sekme gruplarını tek tıkla katlayıp açma (▸/▾) ve ses çalan sekmelerde tıklanabilir canlı 3 çubuklu ses dalgası göstergesi.",
            "5 kategorili Renk Teorisi & Gradyan Şemaları Katalogları (Doğrusal/Radyal, Mesh, Analog, Zıt/Tamamlayıcı, Üçlü & Monokrom)."
        ]),
        new("2.5.0", "2026-12-07", "3D Yenilikler Sunumu, Derin Özelleştirme & Canlı Arka Planlar", "Önceki",
        [
            "Her güncellemeden sonra yeni sekmede otomatik açılan 3D etkileşimli Yenilikler slayt sunumu (aether://whatsnew).",
            "4 yeni canlı Yeni Sekme arka planı (Parçacık Ağı, Lo-Fi Yağmur, Akışkan Gradyan, 3D Izgara) + Parlaklık, Bulanıklık ve Video Hızı sürgüleri.",
            "Yerel .mp4/.webm canlı video ve duvar kağıdı için tek tık dosya seçici ve cross-directory file:// koruması.",
            "Seçili Metin Yüzen Mini Araç Çubuğu (Çevir • Ara • Kopyala • Not), Auto-Hide Zen Üst Çubuk, @yt/@gh/@rd anahtar kelime arama, Varsayılan Zoom ve İnce Kaydırma Çubuğu.",
            "Ayarlar içinde tam Sürüm Geçmişi & Güncelleme Günlüğü kategorisi ve adres çubuğu Fluent ikon düzeltmeleri."
        ]),
        new("2.4.0", "2026-12-07", "Doğal Win11 Fluent Estetik, Gelişmiş Kalkanlar & Eklenti Merkezi", "Önceki",
        [
            "Windows 11 yerleşik Segoe Fluent Icons vektör ikon dili, 4 yeni sakin editöryel tema (Obsidian Graphite, Arc Ink, Warm Charcoal, Nordic Matte) ve .aetherstyle.json profil dışa/içe aktarma.",
            "Sekme çubuğuna, tekil sekmelere ve adres çubuğuna link, metin ve dosya sürükle-bırak desteği.",
            "Chrome Web Store / Edge Add-ons URL ile tek tık .CRX kurulumu, CRX3 çözümleyici ve Chrome/Brave/Edge/Opera'dan eklenti içe aktarma.",
            "Brave tarzı canlı Aether Kalkanlar paneli, 9 resmi filtre listesi için gerçek yedek aynalı güncelleyici ve Agresif Pop-up engelleyici.",
            "Chromium Native Blink Auto Dark Mode (negatif renk olmadan gerçek karanlık mod)."
        ]),
        new("2.3.0", "2026-12-07", "Yerleşik Çevirmen & Akıllı Özelleştirilebilir RAM Uykusu", "Önceki",
        [
            "17 dil destekli, Shadow DOM uyumlu, CORS/CSP engeline takılmayan Native C# Yerleşik Çevirmen ve kayıpsız Orijinale Dön.",
            "Hazır RAM Tasarruf profilleri (Dengeli / Agresif / Ultra), özel uyku dakikası, maksimum canlı sekme limiti, ses çalan sekme koruması ve Asla Uyutma beyaz listesi."
        ]),
        new("2.2.0", "2026-12-04", "Book Reader V2 (Native GPU CBZ + PDF + Novel Motoru)", "Önceki",
        [
            "Yeni nesil .NET 9 GPU sanallaştırmalı Book Reader V2: anında açılış (<10 ms), 0 ms sonraki bölüm ön-yükleme, 60/120Hz ivmeli kaydırma ve ayarlanabilir Oto-Kaydırma.",
            "Windows 11 yerleşik Windows.Data.Pdf GPU motoru ile tam native PDF kitap desteği ve bağımsız masaüstü kısayolu.",
            "Orta tıkla sekme kapatmada MRU (en son kullanılan) geçişi ve açılışta arka plan sekmelerinin uyku modunda başlaması."
        ]),
        new("2.1.0", "2026-12-03", "Akıcı Sekme Ayırma, Orta Tık Kontrolleri & Akış Yakalayıcı v2", "Önceki",
        [
            "Pencereden elastik çekip çıkarma (tear-off) ve pencereler arası canlı sekme birleştirme animasyonları.",
            "Content-Type + Content-Length destekli gelişmiş medya/HLS/DASH akış yakalayıcı ve tam tarayıcı aktivite günlüğü.",
            "Kapsamlı orta tık kontrolleri (sekmeler, yer imleri, gezinme düğmeleri, + butonu ve geçmiş)."
        ]),
        new("2.0.0", "2026-12-02", "Aether v2 Native C# / .NET 9 + Edge WebView2 İlk Sürüm", "Temel",
        [
            "Native C# (.NET 9 + WPF + WebView2 + SQLite) çekirdeği, Win11 Mica/Acrylic/Snap Layouts entegrasyonu.",
            "Çalışma Alanları (Workspaces), Bölünmüş Ekran (Split View), AES-256 Şifre Kasası, Notlar, RSS Okuyucu, Ses Yükseltici (%300 + EQ) ve 5 sekmeli Medya Merkezi."
        ])
    ];

    public static readonly List<PatchNoteEntry> PatchHistory =
    [
        new("2.38.30", "2027-01-02 12:28", "Kitap & Medya Motoru", "Çok sayfalı seri bölüm tarayıcısı (?page=2..N, SPA butonları, kaydırmalı listeler), aynı-kitap filtresi, WebView2 CDP Runtime.evaluate motoru ve 900.000px dinamik tam bölüm görsel indirici eklendi."),
        new("2.38.29", "2027-01-02 12:12", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."),
        new("2.38.28", "2027-01-02 04:11", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."),
        new("2.38.27", "2027-01-02 04:00", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."),
        new("2.38.26", "2027-01-02 03:49", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."),
        new("2.38.25", "2027-01-02 03:42", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Ayarlar, native sayfa tema/gradient stüdyosu ve güncelleme bileşen merkezi yenilendi."),
        new("2.38.24", "2027-01-02 03:28", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."),
        new("2.38.23", "2027-01-02 03:23", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."),
        new("2.38.22", "2027-01-02 03:19", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."),
        new("2.38.21", "2027-01-02 03:10", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."),
        new("2.38.20", "2027-01-02 03:01", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."),
        new("2.38.19", "2027-01-02 02:40", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."),
        new("2.38.18", "2027-01-01 20:31", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi). • Aether Pulse Des..."),
        new("2.38.17", "2026-12-31 20:26", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi). • Aether Pulse Des..."),
        new("2.38.16", "2026-12-31 00:50", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi). • Aether Pulse Des..."),
        new("2.38.15", "2026-12-31 00:21", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi. • Aether Pulse Desktop v1.4.17 iyileştirmeleri (1 dosya güncellendi)."),
        new("2.38.14", "2026-12-31 00:08", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."),
        new("2.38.13", "2026-12-30 23:53", "Güncelleme", "Medya Merkezi & İndirme Motoru güncellendi (Spotify/MP3, formatlar, yt-dlp & FFmpeg). • Tarayıcı motoru, sekme yönetimi, ekran görüntüsü ve sağ tık menüsü geliştirildi."),
        new("2.38.12", "2026-12-30 23:34", "Güncelleme", "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak ç..."),
        new("2.38.11", "2026-12-30 23:30", "Güncelleme", "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak ç..."),
        new("2.38.10", "2026-12-30 23:17", "Güncelleme", "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak ç..."),
        new("2.38.9", "2026-12-30 23:11", "Güncelleme", "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak ç..."),
        new("2.38.8", "2026-12-30 23:04", "Güncelleme", "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak ç..."),
        new("2.38.7", "2026-12-30 22:53", "Güncelleme", "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak ç..."),
        new("2.38.6", "2026-12-30 01:43", "Güncelleme", "Spotify Tekil MP3 İndirme Düzeltildi: Medya Merkezi → Müzik sekmesinde hem yapıştırılan open.spotify.com/track/... bağlantıları hem de açık Spotify sekmesindeki şarkılar Spotify oEmbed + sayfa metaverisi + güncel DOM okuyucu ile Sanatçı - Şarkı Adı olarak ç..."),
        new("2.38.4", "2026-12-29 23:49", "Güncelleme", "Aether Ekosistem Güncellemesi (Browser/Folio v2.38.4 • Pulse PC v1.4.8 • Pulse Mobile v1.0.0) • Aether Browser v2.38.3 + Pulse v1.4.7 + Mobile v1.0.0 • Aether Browser v2.38.1 + Pulse v1.4.5 • Aether Browser v2.38.0 + Pulse v1.4.2 • Aether Browser v2.38.0 + ..."),
        new("2.36.1", "2026-12-28 11:20", "Marka & Logo Ailesi", "Aether Browser'ın adı ve logosu korunarak kardeş uygulamalar için uyumlu katlanmış-şerit ikiz logolar tasarlandı ve entegre edildi: Aether Folio (Kitap/Manga Okuyucu) ve Aether Pulse (Sinema/Müzik Oynatıcı)."),
        new("2.36.0", "2026-12-27 23:45", "Ekosistem Yükseltmesi", "Faz 1 (Aether Reader V3: CBZ/PDF Thumbnail Scrubber, 2.2x Manga Lens Zoom, EPUB gömülü illüstrasyonlar, sade okuma istatistikleri), Faz 2 (Aether Player v1.3.0: A-B görsel zaman çizelgesi şeridi, çoklu monitör tam ekran seçici, canlı altyazı stil stüdyosu, ETag 304 Setup'sız GitHub güncelleyici) ve Faz 3 (Workspace Snapshots, AES-256-GCM Aether Sync klasör senkronu ve Akıllı İndirme Zamanlayıcı + PC Uyut/Kapat sayacı) eklendi."),
        new("2.35.1", "2026-12-27 21:45", "Görev Çubuğu & Kimlik", "Sabitlenmiş 'Aether Browser' kısayolu ile çalışan 'Aether' penceresinin görev çubuğunda iki ayrı simge oluşturması çözüldü: AssemblyTitle/Product/MainWindow Title 'Aether Browser' yapıldı, Windows MUI önbelleği güncellendi ve tüm .lnk kısayollarına (Görev Çubuğu, Başlat, Masaüstü) System.AppUserModel.ID ('Aether.Browser.2') işlendi."),
        new("2.35.0", "2026-12-27 21:25", "Doğrudan GitHub Güncelleyici", "Chrome/Brave mimarisinde Setup.exe çalıştırmayan doğrudan GitHub Releases arka plan güncelleyici eklendi: ETag (304 Not Modified) ile 3 dakikada bir sıfır kota kontrol, arka planda indirme + PEReader/MetadataReader ile gömülü AetherApp.zip açma & sürüm/bütünlük doğrulama, otomatik yedekli/rollback korumalı atomik yerinde değişim ve 1 tıkla sekmeleri koruyarak yeniden başlatma."),
        new("2.34.2", "2026-12-27 21:10", "Aether Reader Tam Onarım", "Aether Reader'daki 14 kritik hata kökten giderildi: 4 tam tema (Espresso/Kağıt/Sepya/Sinema) tüm pencereye ve kütüphaneye uygulandı; Aa Stüdyosu'na özel yuvarlatılmış butonlar, dışarı tık/Esc kapatma, Yazı Boyutu (A-/A+), Satır Aralığı, Sütun Genişliği, Sığdırma Modu, Sayfa Boşluğu, Vurgu listesi ve Varsayılanlara Sıfırla eklendi; Zoom/Font/Tema değişiminde kaydırma konumu ve kalıcı kayıt düzeltildi; RichTextBox fare tekerleği, PDF+CBZ yerinde Kenar Kırpma, kırık yer imi ikonu, yatay ScrollBar, karanlık TreeView, UTF-8 güvenli TTS ve tıklanabilir ilerleme çubuğu doğrulandı."),
        new("2.34.1", "2026-12-27 20:55", "Beta Denetimi & Cila", "Kapsamlı dosya bazlı beta-tester denetimi tamamlandı: 3D Yenilikler slaytları ve Yama Günlüğü v2.34.1'e güncellendi, ilk slayttaki çift başlık ve beyaz <select> menüsü düzeltildi; ?lang=/#sec= ve eski sürüm slaytlarında adres çubuğuna file:///... sızması ile sürüm değiştirirken çift sekme açılması giderildi; Ctrl+Tab HUD gerçek tema vurgu rengine bağlandı; video tam ekranında WebPanelPane/FindBar otomatik gizleme eklendi; Aether Reader dialog ve Oto-Kaydır renkleri sıcak Espresso temasına hizalandı."),
        new("2.34.0", "2026-12-27 20:15", "Otomatik Güncelleyici", "Chrome/Brave tarzı tek-tık sessiz güncelleyici (/silent), 8 saniyelik Yerel Geliştirici Kanalı izleyici (C:\\AetherGuncelleme), 30 dakikalık periyodik GitHub Releases kontrolü ve ultra hafif (~22.6 MB) tek birleşik Setup.exe yayımlandı."),
        new("2.33.3", "2026-12-27 19:45", "Sürüm Rozeti & Yayımlama", "Üst araç çubuğuna canlı sürüm ve durum rozeti (VersionBadgeBtn) eklendi; GitHub deposundaki gereksiz 86 MB arşiv temizlenip .gitignore eklendi ve tek kurulum paketine geçildi."),
        new("2.33.2", "2026-12-27 19:20", "Güncelleme & Kısayol", "Tarayıcının sürekli v2.32.2 güncellemesi önermesine yol açan sürüm karşılaştırma hatası gerçek Assembly sürümü + 3 parçalı normalizasyonla çözüldü; Book Reader masaüstü kısayolu doğru hedefe bağlandı."),
        new("2.33.0", "2026-12-27 18:55", "Aether Reader V3", "Book Reader V3 (Aether Reader) sıcak Espresso/Kağıt/Sepya/Sinema editoryal tasarımıyla baştan yenilendi: kapak görselli kütüphane, 'Aa' Okuma Stüdyosu, seçilebilir EPUB/TXT metni (Vurgu/Sözlük/TTS), EPUB TOC ve akıllı manga kenar kırpma eklendi."),
        new("2.32.2", "2026-12-27 17:10", "Karanlık Mod", "Karanlık Sayfa Zorlama motoruna doğal karanlık site parlaklık algılaması, kapatmada anlık CDP sıfırlama + yeniden boyama ve büyük/küçük harf duyarsız tam alan adı eşleşmesi eklendi."),
        new("2.32.1", "2026-12-27 16:40", "Kalkan & Reddit", "Reddit'in stil dosyalarını engelleyen ShieldsService wildcard kesme hatası (||redditstatic.com/shreddit/*/xpromo-...) sıralı wildcard eşleşmesi ve kök varlık korumasıyla çözüldü."),
        new("2.32.0", "2026-12-27 14:30", "Media Player & Setup", "Kenar çubuğuna Aether Media Player kısayolu ve kurulum sihirbazına seçilebilir Book Reader / Media Player bileşen onay kutuları eklendi."),
        new("2.31.3", "2026-12-27 13:50", "Canlı Arka Plan FPS", "Tüm canlı Yeni Sekme arka planları delta-time akıcı motora geçirildi ve Ayarlar'a 30 / 60 / 120 / Sınırsız Hz FPS seçimi eklendi."),
        new("2.31.0", "2026-12-27 13:15", "Obsidian 3D Arayüz", "Brave Nightly × Obsidian Void karanlık arayüz yükseltmesi, parlayan aktif sekme çizgisi, tek-tık RAM Uyku butonu (☾) ve 3D parallax Yeni Sekme eklendi."),
        new("2.30.7", "2026-12-25 14:20", "Popunder Kalkanı", "Gömülü video oynatıcı iframe'lerindeki popunder, sahte <a>.click() ve şeffaf tıklama tuzaklarını engelleyen evrensel oynatıcı kalkanı eklendi."),
        new("2.30.6", "2026-12-25 12:40", "Fare Hareketleri", "İleri/geri fare hareketlerinin 2 kez tetiklenmesine yol açan çift dinleyici çakışması giderilerek tek 220ms korumalı birleşik motora geçirildi."),
        new("2.30.5", "2026-12-24 00:35", "Yenileme Döngüsü", "War Thunder Live (GSEA) sonsuz oturum/yenileme döngüsü devre kesicisi ve sekme bazlı bağımsız Yükleme/Çarpı (↻/✕) durumu eklendi."),
        new("2.30.0", "2026-12-23 11:45", "Google Maps HD", "Google Maps 1-tık temiz fotoğraf çekici ve orijinal tam çözünürlüklü (=s0) HD galeri indirici eklendi (v2.30.3'te Trusted Types CSP uyumu tamamlandı)."),
        new("2.29.3", "2026-12-23 09:30", "Google & Görsel İndirme", "Google arama sonuçlarını engelleyen $urlskip/$removeparam kuralı ve görsel indirirken çift 'Farklı Kaydet' penceresi açılma hatası düzeltildi."),
        new("2.29.0", "2026-12-23 08:10", "Ctrl+Tab HUD", "Canlı önizlemeli, çoklu monitör ve 16 dil uyumlu yenilikçi MRU Ctrl+Tab Sekme Değiştirici HUD eklendi."),
        new("2.28.2", "2026-12-22 15:20", "Ayarlar & SSL", "Ayarlar sayfası Brave tarzı sade mat tasarımla sıfırdan yenilendi, 24 kısayolun tamamı eklendi ve 3. parti alt kaynaklardaki SSL uyarı spam'ı kaldırıldı."),
        new("2.16.0", "2026-12-15 12:48", "Büyük Sürüm — Oyuncu & Üretkenlik", "Aether v2.16.0 büyük sürüm güncellemesi yayınlandı: Otomatik Oyun Algılama (45+ PC oyunu algılandığında otomatik Oyun/Eko Modu + arka plan sekmesi dondurma + oyun kapanınca eski moda dönüş), yerleşik SHA-256 gizlilik odaklı YouTube SponsorBlock (geri al destekli otomatik sponsor atlama), geliştirilmiş GDPR Çerez Banner Otomatik Reddedici (OneTrust/Cookiebot/Didomi/Funding Choices) ve Yeni Sekme'ye canlı Epic Games Haftalık Ücretsiz Oyun Radarı eklendi. Tüm oyuncu koruma anahtarları Kalkanlar (Shields) menüsüne entegre edildi."),
        new("2.15.16", "2026-12-15 12:30", "Tarayıcı Modları, Konteyner Temaları & Web Paneli", "Üst çubuğa tek tık Tarayıcı Modları (◎ Normal, ⟐ İş / Ofis, ❖ Eğlence / Oyun, ✦ Özelleştirilmiş + sınırsız özel mod oluşturma stüdyosu) eklendi: İş/Ofis modunda sade tema, canlı duvar kağıdı/widget/yer imi gizleme, sessiz arayüz ve dikkat dağıtıcı siteler için Odak Koruması; Eğlence/Oyun modunda dinamik tema, widget'lar ve Eko RAM/GPU koruması devreye girer; Normal moda dönünce önceki ayarların eksiksiz geri yüklenir. Ayrıca her konteynıra ayrı tema atama, pencere boyutu/tam ekran hatırlama, web panellerinde masaüstü/mobil geçiş düzeltmesi (CDP Client Hints + m. subdomain yönlendirme) ve web paneli ses düzeyi (%0–%200) kontrolü eklendi."),
        new("2.15.15", "2026-12-15 12:05", "Sekme Grupları, Konteynırlar & Web Panelleri", "Sekme Grupları ve Çoklu Hesap Konteynırları baştan sona onarılıp geliştirildi: aynı gruptaki sekmeler artık otomatik yan yana toplanır, grup içinden açılan veya çoğaltılan sekmeler grubunu korur, sürükle-bırakla gruba girme/çıkma ve grubu herhangi bir sekmenin önüne bırakma çalışır, grup başlık rozeti koyu Fluent temaya alındı, gereksiz sekme başlığı tekrarı kaldırıldı, Dikey Sekmelere grup başlıkları/katlama eklendi, grup sağ tık menüsüne 'Gruba Yeni Sekme Ekle' ve 'Grubu Kapat' eklendi. Konteynırlarda yeni sekme/link açarken hesap izolasyonu artık korunuyor, kurulu Chrome eklentileri konteynır profillerine de otomatik yükleniyor, gizli pencere uyumu düzeltildi, adres çubuğuna renkli konteyner rozeti, sağ tık 'Bağlantıyı Konteynerde Aç' / 'Konteynerde Yeniden Aç' ve özel Konteyner Yöneticisi (ekle/sil/çerez temizle) eklendi. Yan Web Panellerine YouTube ve YouTube Music eklendi."),
        new("2.15.14", "2026-12-15 07:38", "Chrome Eklentileri", "Chrome eklenti uyumluluğu ve eklenti sistemi kapsamlı biçimde geliştirildi: Chrome Web Store CRX indirici güncel Chromium 136 başlıklarıyla güncellendi; manifest.json içindeki mağaza-özel update_url/differential_fingerprint alanları WebView2 için otomatik temizleniyor; tüm Chrome/Brave/Brave Nightly/Edge/Vivaldi profilleri (Default + Profile *) taranıyor. Chrome Web Store veya Edge Add-ons'ta herhangi bir eklenti sayfası açıldığında araç çubuğunda otomatik beliren tek tık '⬡ Aether'a Kur' butonu, araç çubuğunda gerçek simgeli sabit eklenti çubuğu, Chrome tarzı yüzen ExtensionPopupWindow penceresi ve simgeli/MV3 rozetli yenilenmiş Eklenti Merkezi eklendi."),
        new("2.15.13", "2026-12-14 01:26", "Medya Merkezi & Debug", "Medya Merkezi arayüzü modernleştirildi, özelleştirme paneli eklendi ve 5 kritik hata giderildi: Debug & İşlem Logu ToggleButton'ının seçiliyken bembeyaz görünmesine yol açan Aero2 şablonu özel koyu Fluent şablonla değiştirildi; 'Book Reader V2' butonunun eski CbzReaderWindow açması düzeltildi; görsel sağ tık indirmesindeki ters StartDirectFileDownload parametreleri onarıldı; tamamlanan/hatalı indirmelerde '✕' butonunun öğeyi kaldırması ve 'Video Bilgisi Hesapla' butonunun yapıştırılan URL'yi desteklemesi sağlandı. Panel başlığına '⌘' Hızlı Özelleştirme çekmecesi (paralel hız, otomatik açma, kompakt kartlar, başlangıçta log), aktif filtre vurgusu ve kalıcı genişlik eklendi."),
        new("2.15.12", "2026-12-14 00:52", "Medya Merkezi", "Medya Merkezi yenilendi ve akıllı kategorizasyon sistemi geliştirildi: sol kenardan sürüklenebilir genişlik (360–680px), Akış sekmesinde gruplanmış başlıklar + kategori filtreleri (Tümü / Video-MP4 / HLS-DASH / Altyazı / E-Kitap) + canlı arama; Video ve Müzik sekmelerinde sekme açmadan doğrudan 'URL Yapıştır & İndir' kutusu; İndirmeler sekmesinde uzantıdan otomatik kategori tespiti (Video, Müzik, Kitap, Görsel, Belge, Arşiv, Program, Altyazı), renkli kategori rozetleri, kategori filtreleri, canlı arama, doğrudan '▸ Dosyayı Aç' düğmesi, canlı sayaç rozeti ve yerel WebView2 indirmelerinde gerçek iptal (op.Cancel) düzeltmesi eklendi."),
        new("2.15.11", "2026-12-14 00:46", "Web Panelleri", "Yan Web Panelleri (Sidebar Web Panels) baştan sona yenilendi: her panel artık kendi kalıcı canlı oturumunu korur (paneller arası 0 ms sıfır yenilemeli geçiş + gizleyince arka plan TrySuspend tasarrufu), sol kenardan sürüklenerek genişletilebilir (280–780px, kalıcı), panel içi araç çubuğu (Geri, Yenile, Mobil/Masaüstü User-Agent, Sustur, Zoom %60–%150, Tam Sekmede Aç), doğrudan '+' ile Aktif Sekmeyi Ekle destekli panel ekleme/düzenleme, sağ tık sıralama/silme ve Ayarlar > Yeni Sekme altında tek tık hazır şablonlu (Telegram, Instagram, X, YT Music, Twitch, Notion, DeepL) Web Panelleri Yöneticisi eklendi."),
        new("2.15.10", "2026-12-14 00:42", "Hızlı Erişim", "Yeni Sekmedeki Hızlı Erişim (Speed Dial) kartları yer imlerinden tamamen ayrıldı: yeni yer imi eklemek artık Hızlı Erişimi doldurmuyor. Doğrudan Yeni Sekme üzerinden kartların üzerine gelince tek tıkla kaldırma (×), '+ Ekle' kartı (manuel URL veya Yer İmlerinden Seç) ve Ayarlar > Yeni Sekme altından sıralama (↑/↓), ekleme ve silme yöneticisi eklendi."),
        new("2.15.9", "2026-12-13 20:18", "Eko Mod, GPU & Temizlik", "Düşük RAM & GPU Eko Modu ve Ekran Kartı Tercihi (Dahili GPU — Intel Iris Xe / Otomatik / Sıfır GPU) eklendi: Aether.exe ve msedgewebview2.exe için Windows güç tasarrufu GPU kaydı + --force_low_power_gpu, WebView2 MemoryUsageTargetLevel.Low, arka plan sekmelerini sıfır yenilemeyle donduran TrySuspendAsync() ve pencere küçültülünce (oyun modunda) otomatik bellek/GPU boşaltma eklendi. Sesli Asistan sistemi, kaynak dosyaları (VoiceAssistantWindow, LocalVoiceAiService) ve Whisper.net paketleri tarayıcıdan tamamen kaldırıldı."),
        new("2.15.8", "2026-12-13 13:02", "Hız & Eksik Özellikler", "Kapsamlı performans ve günlük kullanım güncellemesi: 140.000+ uBlock kural yüklemesi başlangıçta arka plana (Task.Run) alınıp tema fırçaları dondurularak açılış hızlandırıldı; HistoryService SQLite veritabanına WAL modu + idx_visits_url indeksi eklenip geçmiş yazımları arka plana taşındı; sekme sağ tık menüleri yalnızca açıldığında (lazy ContextMenuOpening) üretilerek RebuildTabStrips bellek/CPU yükü ~%80 düşürüldü. Yeni temel özellikler: kaydırılabilir yatay sekme çubuğu (fare tekerleğiyle yatay kaydırma + Shift+Tekerlek ile sekme değiştirme + aktif sekmeye otomatik odak), Ctrl+F canlı eşleşme sayacı (3 / 17) ve site bazlı otomatik yakınlaştırma (Zoom) hatırlama eklendi."),
        new("2.15.7", "2026-12-13 12:56", "Book Reader V2", "Book Reader V2 kapsamlı şekilde debuglandı ve geliştirildi: bölüm geçişlerinde SemaphoreSlim ObjectDisposedException yarış durumu ve DecodeRangeAsync iptal istisnası giderildi; 10+ haneli dosya adlarında CompareNatural taşması, çift manifest ID/göreli ../ yollu EPUB çökmesi, Türkçe Windows-1254 ANSI .txt kodlama bozulması ve tek ekranlık bölümlerde %0 ilerleme hatası çözüldü. Yeni özellikler: Sayfaya/Yüzdeye Atla (G / Ctrl+G veya alt çubuk tıkı), kitap bazlı kalıcı Yer İmleri (★ / Ctrl+D), Novel/EPUB için 4 okuma teması (Gece, Sepya, AMOLED, Kağıt), tahmini okuma süresi (~dk), kitap içi metin arama (Ctrl+F), Göz Koruma kısayolu (E), Tek/Çift sayfada Home/End ve kütüphane sağ tık menüsü (Klasörde Göster, Okundu İşaretle, İlerlemeyi Sıfırla) eklendi."),
        new("2.15.6", "2026-12-13 12:50", "Debug & Geliştirme", "Kapsamlı kararlılık denetimi ve yeni özellikler: BrowserTab'daki kalan 38 doğrudan WebView.CoreWebView2 erişimi güvenli SafeCore koruyucusuna geçirildi; Medya Yakalayıcı'daki YouTube arayüz bip sesleri (/s/search/audio/), HLS init.mp4 segmentleri ve Twitch yenilenen token spam'i filtrelenip 60 öğe sınırı kondu. Adres çubuğuna (Omnibox) anlık çevrimdışı Hesap Makinesi & Birim Çevirici (= sonuç kopyala) ve Açık Sekmeye Geç (⇄) önerisi eklendi; Ctrl+Shift+C (Temiz Bağlantıyı Kopyala) ve Alt+M (Sekmeyi Hızlı Sustur) kısayolları ile yüzen bildirim çubuğu eklendi."),
        new("2.15.5", "2026-12-12 10:15", "Sekme Sürükleme & Animasyon", "Sekmeye normal tıklandığında yanlışlıkla yeni pencereye ayrılma (tear-off) hatası kökten çözüldü: gerçek Win32 donanım sol tık kontrolü (GetAsyncKeyState), LostMouseCapture temizliği ve DPI duyarlı Chrome/Brave eşiği (110ms basılı tutma + sekme çubuğu dışına 46 DIP çekme) eklendi. Sekme sıralama, ayırma ve geri takma animasyonları yenilendi: 1:1 akıcı sürükleme, komşu sekme kayma animasyonu, ayırma öncesi yumuşak çekiş gerilimi, imleç altına tam hizalı ayrılma ve hedef pencereye yaklaştırıldığında sekme çubuğunda canlı açılan yerleşme boşluğu (animated dock gap) eklendi."),
        new("2.15.4", "2026-12-12 08:42", "War Thunder Takip", "War Thunder hesap takip sistemi kökten onarıldı ve geliştirildi: Cloudflare 403 engeli yüzünden boş dönen warthunder.com kazıyıcısı yerine ThunderSkill resmi JSON dışa aktarım API'sine geçilerek RB/AB/SB mod sekmeli Savaş, Kazanma %, K/D, Verimlilik %, Hava/Kara K/D ve Ömür verileri eklendi; localhost:8111 canlı telemetrisi Hangar/Savaş ayrımı, temiz araç adı formatlama, doğru tank hızı/vites/RPM/mürettebat/STAB/LWS + uçak IAS/irtifa/gaz ve /hudmsg üzerinden anlık maç İmha/Ölüm/Ödül takibiyle yenilendi."),
        new("2.15.3", "2026-12-12 07:18", "Kararlılık & Kurtarma", "Split View kapatıldığında veya Chromium WebView2 süreci çöktüğünde (BrowserProcessExited / RenderProcessExited) tarayıcının tamamen kullanılmaz hale gelme hatası çözüldü: güvenli SafeCore erişimcisi, ölü WebView2 ortam önbelleğini temizleyip aktif sekmeyi otomatik yeniden kuran ProcessFailed kendini onarma motoru ve Split View kapatılırken PrimarySplitCol sıfırlama + arka planda güvenli HWND temizliği eklendi."),
        new("2.15.2", "2026-12-12 02:07", "Tipografi", "Ayarlar > Görünüm & Temalar yazı tipi kataloğu 4'ten 14 Windows yerel yazı tipine (Segoe UI Variable, Bahnschrift, Calibri, Candara, Corbel, Verdana, Trebuchet MS, Consolas, Cambria, Palatino vb. — her düğme kendi yazı tipinde önizlemeli) ve Arayüz Yazı Boyutu 5 kademeye (11px–15px) çıkarıldı."),
        new("2.15.1", "2026-12-12 01:49", "Aether AI", "Gemini ve Groq için canlı model keşfi (GET /v1beta/models ve /openai/v1/models) eklendi: artık API anahtarın için o an aktif olan gerçek modeller otomatik listelenir ve kullanımdan kalkmış bir model 404 verirse en güncel aktif modele otomatik geçilir."),
        new("2.14.1", "2026-12-12 00:42", "Debug & Doğrulama", "Canlı testle 6 kritik hata giderildi: YouTube video seçicideki çift kodlu sp parametresi ve CONSENT/SOCS çerezi düzeltilerek 20 gerçek uzun video (0 Shorts) doğrulandı; Sesli Asistan penceresi 620px'e genişletilerek İndir butonunun kırpılması önlendi; AI Sohbet penceresine tüm zincir ve Google Asistan eylemleri bağlandı; NativeMicRecorder.Stop thread-safety kilidi eklendi; 45x18 ve '5 dakika sayaç' kalıpları düzeltildi."),
        new("2.13.1", "2026-12-12 00:29", "Sesli Yapay Zeka", "YouTube video seçici artık yalnızca normal uzun videoları (videoRenderer) seçer ve Shorts (/shorts/) sonuçlarını otomatik filtreler; 'rasgele' yazımı ve 'skeç/bölüm' kelimeleri tanındı."),
        new("2.12.1", "2026-12-12 00:10", "Sesli Yapay Zeka", "Sesli Asistan doğal Türkçe anlama motoru güçlendirildi: Türkçe ek normalizasyonu ('gaijin marketi / war thunder marketini aç' → trade.gaijin.net, 'mağaza' → store.gaijin.net), tarama geçmişinden site bulma, doğrudan ve rastgele YouTube video oynatıcı ('rastgele bir çgh 2 videosu aç') ve Google'a atmadan canlı War Thunder indirim/etkinlik cevap kartı eklendi."),
        new("2.11.3", "2026-12-11 06:17", "Düzeltme & Tam Ekran", "Bir medya tam ekrandayken yeni sekme açıp (Ctrl+T) eski sekmeye dönüldüğünde oluşan bozuk görüntü giderildi: sekme değiştirirken Chromium içindeki HTML5 fullscreen durumu (document.exitFullscreen) ve oynatıcı resize olayı senkronize edilip WebView2 görünüm sınırları yeniden hizalanıyor."),
        new("2.11.2", "2026-12-11 06:02", "Performans & Güncelleme", "Güncelleme yeniden başlatma süresi 15-25 saniyeden ~1 saniyenin altına indirildi: derleme artık tarayıcı açıkken arka planda (bin/UpdateStage) hazırlanır, hazır olduğunda hızlı cmd.exe + robocopy takasıyla anında kapanıp açılır."),
        new("2.11.1", "2026-12-11 05:57", "Kısayollar & Düzeltme", "WebView2 odak içindeyken Ctrl+W, Ctrl+T, Ctrl+Tab, Ctrl+L ve diğer kısayolların çalışmama hatası kökten çözüldü: Win32 ComponentDispatcher.ThreadPreprocessMessage + WebView2 PreviewKeyDown + AreBrowserAcceleratorKeysEnabled=false birleşik kısayol motoru eklendi; Ctrl+F4, Ctrl+PageUp/PageDown, Alt+D, F6, F11 (Tam Ekran), Ctrl+Shift+R / Ctrl+F5 (Önbelleksiz Yenile) ve NumPad 1-9 sekme geçişleri eklendi."),
        new("2.10.3", "2026-12-09 17:32", "Düzeltme & Pencere", "Çerçevesiz / tam ekran ve ekranı kaplamış modda görev çubuğu kenarından arka plandaki pencere renginin 6 piksellik şerit halinde sızması giderildi: WindowChrome ResizeBorderThickness tam ekran/ekranı kaplamış modda 0 yapıldı, RootGrid opak arka planla kapatıldı ve video tam ekranında WM_GETMINMAXINFO tüm monitörü (rcMonitor) kaplayacak şekilde güncellendi."),
        new("2.10.2", "2026-12-09 14:52", "Düzeltme & Arayüz", "Mini Medya Kontrol widget'ı düzeltildi (arka plan sekmelerinde çalışan CDP userGesture=true + Shadow DOM oynatma/duraklatma, dinamik Oynat/Duraklat ve Sustur butonları, tüm pencerelerde canlı senkronizasyon). Sekme ayırma ve geri takma (tear-off/dock) yenilendi: WebView2 HWND ile çakışan bozuk scale animasyonu ve DPI kayma hatası giderildi, geri takarken hedef pencerede canlı manyetik yerleştirme çizgisi (TabDockOverlay) eklendi."),
        new("2.10.1", "2026-12-09 14:42", "Arayüz & Sağ Tık", "Web sayfası sağ tık menüsü (ContextMenuRequested) zenginleştirildi: seçili metin (Çevir, Notlara Kaydet, Panoya Sabitle), bağlantı (Bölünmüş Ekran, Peek Önizleme, Temiz Link, QR), görsel (Google Lens, İndir), video (PiP, Kare Yakala) ve 12 araçlık '✦ Aether Araçları' alt menüsü eklendi. Sekme sağ tık menüsüne Site Profili, Kare Yakala, Çevrimdışı Kaydet, Görev Yöneticisi, Yeni Pencereye Taşı ve Sağdaki/Diğer Sekmeleri Kapat eklendi."),
        new("2.9.9", "2026-12-09 14:10", "Kararlılık & Performans", "5 ince uç durum giderildi: tam ekrandayken Ctrl+Tab/Ctrl+T/Ctrl+W ile sekme değiştirme veya kapatmada tam ekrandan güvenli çıkış; güncelleme dosya taraması UI thread'den Task.Run arka planına alındı; activity.log çalışma anı 2 MB döndürme eklendi; Find/Önizleme/Tam Sayfa Ekran Görüntüsü async void işleyicilerine try/catch koruması ve pencere kapanışında kalan zamanlayıcı durdurmaları eklendi."),
        new("2.9.8", "2026-12-09 13:58", "Depolama & Temizlik", "Wallpaper Studio aktifken eski bg_video/bg_wallpaper dosyalarının gereksiz yere kopyalanması durduruldu ve uzantı değiştiğinde eski kopyaları otomatik temizleyen depolama koruması eklendi."),
        new("2.9.7", "2026-12-09 13:50", "Arayüz", "Tam ekran modunda (video/web tam ekran) güncelleme çubuğunun tam ekranı bölmesi giderildi: artık tam ekrandayken yalnızca sağ üstte odak çalmayan 5.5 saniyelik yüzen bir bildirim (FullscreenUpdateToastPopup) görünür ve tam ekrandan çıkıldığında güncelleme çubuğu otomatik açılır."),
        new("2.9.6", "2026-12-09 13:47", "Performans & Kararlılık", "DownloadService paylaşımlı static HttpClient havuzuna (SocketsHttpHandler) geçirildi ve yanıt/semafor kaynakları dispose edilerek toplu indirmelerde TCP soket birikmesi önlendi; crash.log için 512 KB otomatik boyut döndürme (crash.old.log) eklendi."),
        new("2.9.5", "2026-12-09 13:33", "Kalkan", "Brave Nightly'nin resmi açık kaynak `vaft-ublock-origin.js` (brave/adblock-resources) scriptlet motoru doğrudan Aether İçerik Filtreleme motoruna entegre edildi (otomatik indirme + 24 saatlik önbellek + çakışmasız document_start enjeksiyonu)."),
        new("2.9.4", "2026-12-09 13:14", "Düzeltme & Kalkan", "Twitch VAFT token hatası canlı testle çözüldü (eski persisted/include GQL sorgusu boş {} dönüyordu, çalışan inline GQL sorgusuna geçildi); açık sekmelerde anlık scriptlet yenileme, ~domain kural izolasyonu ve Steam Wallpaper Engine önizleme wp_thumbs staging eklendi."),
        new("2.9.3", "2026-12-09 12:57", "Düzeltme & Performans", "6 kapsamlı hata giderildi: Content Filtering scriptlet'leri gerçek document_start (DocumentCreated) aşamasına taşındı; Wallpaper Playlist artık yalnızca yeni sekme açarken ilerler; 7 Canvas canlı arka planı ‖ ve arka plan sekmede %0 GPU duraklatma kuralına bağlandı; açılıştaki 3'lü Yeni Sekme yanıp sönmesi tek Task.WhenAll ile birleştirildi; gereksiz tema yeniden uygulama ve #wpDock CSS istisnası düzeltildi."),
        new("2.9.2", "2026-12-09 11:05", "Yeni Sekme", "War Thunder Hesap & Canlı Oyun (localhost:8111 telemetri) widget'ı eklendi; Yeni Sekme sağ alt çubuğuna tüm widget'ları tek tıkla açıp kapatabilen '⬡ Widget'lar' On/Off paneli eklendi."),
        new("2.9.1", "2026-12-09 10:37", "Yeni Sekme", "Ana sayfaya '◈ War Thunder Etkinlik Araçları' widget'ı eklendi: aktif etkinlik araçlarını, kaçıncı günde olduklarını (X. Gün / Y Gün), başlangıç/bitiş tarihlerini, kalan süreyi ve canlı ilerleme çubuğunu gösterir."),
        new("2.8.16", "2026-12-09 07:11", "Kalkan", "Ayrı Twitch reklam engelleyici kaldırılıp yerine Brave Nightly tarzı İçerik Filtreleme (Content Filtering & ##+js(...) Scriptlet motoru) getirildi; varsayılan olarak twitch.tv##+js(vaft-ublock-origin) ve twitch.tv##+js(no-fetch-if, edge.ads.twitch.tv) kuralları eklendi."),
        new("2.8.15", "2026-12-09 07:03", "Kalkan", "Twitch Kalkanına uBlock tarzı `no-fetch-if (edge.ads.twitch.tv)` (hem ağ hem fetch katmanında boş 200 OK) ve genişletilmiş VAFT yedek akış profilleri (embed/popout/autoplay/android) eklendi."),
        new("2.8.14", "2026-12-09 06:56", "Kalkan", "Twitch Ad-Blocker v3: JS Worker kancası kullanmadan doğrudan native C# WebResourceRequested ağ katmanında HLS (.m3u8) reklamlı akışları temiz yedek akışla (embed/popout/autoplay) değiştiren oynatıcı-dostu motor eklendi."),
        new("2.8.13", "2026-12-09 06:47", "Düzeltme", "Twitch video oynatmasını bozan Worker kancası ve *.twitch.tv ağ engellemesi kaldırılarak oynatıcı-dostu güvenli moda geçildi; üst çubuktaki ◈ Kalkanlar menüsüne tek tıkla aç/kapat '● Özel Twitch Reklam Engelleyici' anahtarı eklendi."),
        new("2.8.12", "2026-12-09 06:44", "Düzeltme", "Fare yan ileri/geri tuşlarına (XButton1/XButton2) basınca 2 sayfa birden geri/ileri gitme hatası giderildi (JS içindeki çift tetikleme kaldırıldı, yalnızca Chromium yerel tek adım gezinmesi kullanılıyor)."),
        new("2.8.11", "2026-12-09 06:43", "Kalkan", "Twitch Ad-Blocker v2 yükseltmesi: blob: Worker kodunu URL iptal edilmeden satır içi (inline) yamalama, canlı GQL başlık (Client-ID/Device-ID/Integrity) yakalama, süresi dolmayan inline GraphQL sorgusu ve çözünürlük eşleştirmeli yedek yayın akışı değiştirici."),
        new("2.8.10", "2026-12-09 06:39", "Kalkan", "Sadece twitch.tv için özel Twitch Reklam Engelleyici (TwitchAdBlockerService) eklendi: HLS akış yedekleme/reklam atlayıcı (VAFT), Twitch reklam SDK ağ engellemesi, banner temizleyici ve otomatik sessize alma koruması."),
        new("2.8.9", "2026-12-09 06:31", "Omnibox", "Chrome/Brave tarzı canlı arama önerileri (Google / DuckDuckGo / Bing OpenSearch API) eklendi; öneri tıklamasını engelleyen LostFocus hatası giderildi; ↑/↓/Tab tuşlarıyla adres çubuğu önizlemesi ve hover vurgusu eklendi."),
        new("2.8.8", "2026-12-08 17:07", "Düzeltme", "Adres çubuğunda arama yapıp Enter'a basınca ilk geçmiş/yer imi önerisine otomatik yönlendirme hatası giderildi (artık ok tuşuyla seçim yapılmadıkça tam olarak yazdığın metin aranır)."),
        new("2.8.7", "2026-12-08 11:30", "Arayüz", "Bağlantı üzerine gelince sol altta çıkan URL önizleme çubuğu (HoverUrlPopup) artık sayfa çerçevesini daraltmadan Chrome/Brave tarzı yüzen baloncuk olarak açılır."),
        new("2.8.6", "2026-12-08 11:18", "Düzeltme", "Gaijin Store indirim tarayıcısında URL içindeki 'F%2F-18%D0%A1' karakterinin yanlışlıkla '-18%' indirimi sanılması giderildi (artık sadece görünür metin + gerçek eski/yeni fiyat çifti kontrol edilir)."),
        new("2.8.5", "2026-12-08 11:12", "Düzeltme", "War Thunder / Gaijin Store İndirim Takibi debuglandı: Yeni Sekme ↻ butonundaki eksik type:'settings_action' köprüsü, warthunder.com boş <a> + widget__title haber ayrıştırıcısı ve Gaijin Store ₺ (&#8378;) ürün kartı parser'ı düzeltildi."),
        new("2.8.4", "2026-12-08 00:11", "Yeni Sekme", "Ana sayfaya günlük War Thunder / Gaijin.Net Store İndirim Takip widget'ı eklendi: indirimli paketleri (-% rozeti, eski/yeni fiyat, direkt link), resmi indirim duyurularını ve özel takip kelimesi (★ TAKİPTE) vurgusunu gösterir."),
        new("2.8.3", "2026-12-07 21:18", "Düzeltme", "Medya & PiP açılır menüsünde Win11 Fluent ikon fontu mirasından kaynaklanan kare (□□□) yazı hatası ve görünmeyen Sinema Filtresi etiketleri (LineBrush/TextPrimaryBrush/TextMutedBrush) giderildi."),
        new("2.8.2", "2026-12-07 16:17", "Düzeltme & Güvenlik", "Sinema Video Filtresi ölçek bug'ı (/100) ve PDF Stüdyosu Zoom vurgulama kayması (ScaleTransform) giderildi; %100 çevrimdışı yerel C# QR kod motoru eklendi; Kilit PIN'i (SHA-256) ve SMTP şifresi (AES-256) şifrelendi; Auto-PiP sekme geçişi zamanlaması, To-Do HTML güvenliği ve açılışta anında Tab Snooze kontrolü düzeltildi."),
        new("2.8.1", "2026-12-07 15:43", "Yeni Sekme", "Günün Sözü widget'ı 45 sözlük koleksiyonla her takvim günü otomatik değişecek ve tıklanınca yeni söz getirecek şekilde güncellendi."),
        new("2.7.2", "2026-12-07 14:15", "Güvenlik", "Tarayıcı Kilidi tarayıcı içi tam ekran katmana taşındı (görev çubuğunu örter, kapatmayı ve odak kaybını engeller); 3+ hatalı PIN denemesinde 30 sn bekleme + E-posta (SMTP) ve SMS/WhatsApp/Webhook güvenlik uyarısı eklendi."),
        new("2.7.1", "2026-12-07 14:07", "Güvenlik", "Ayarlar > Gizlilik & Kalkanlar bölümüne Tarayıcı Kilidi PIN Belirle / Değiştir / Kaldır ve Şimdi Kilitle yönetim kartı eklendi."),
        new("2.6.2", "2026-12-07 13:23", "Başlangıç", "Yeni başlangıç modu eklendi: 'Sekmeleri Koru + Ana Sayfada Aç' (eski tüm sekmeleri uyku modunda koruyup tarayıcıyı Hızlı Başlangıç sekmesinde açar)."),
        new("2.6.1", "2026-12-07 13:12", "Tema", "Velvet Noir (#0B0914/#1E1136), Cyber Glow (#050505/#7C3AED/#A855F7) ve Cosmic Smoke (#0F0C1D/#3B1E54/#7E5CAD) renk şemaları eklendi."),
        new("2.6.0-p1", "2026-12-07 13:04", "Katalog", "Renk Şemaları Katalogları tüm renk çemberini kapsayacak şekilde 48+ şemaya çıkarıldı; her sürüm için ayrı 3D slayt üretici eklendi."),
        new("2.5.0-p2", "2026-12-07 12:55", "Düzeltme", "Win11 Fluent ikon modunda adres çubuğundaki Yıldız, Çevirmen ve Güvenlik simgelerinin kare (□) görünme hatası giderildi."),
        new("2.5.0-p1", "2026-12-07 12:30", "Düzeltme", "Ana sayfada Yenile tuşunun Fluent fontta bozulması, yerel canlı video file:// yolları ve Stars/Matrix/Waves canvas yeniden boyutlandırma hataları düzeltildi."),
        new("2.3.0-p1", "2026-12-07 11:38", "Düzeltme", "Yerleşik çevirmen POST gövdesine + Shadow DOM taramasına geçirildi; HandleWebMessage JsonDocument ObjectDisposedException hatası giderildi."),
        new("2.2.0-p1", "2026-12-04 00:37", "Okuyucu", "Book Reader V2'de Webtoon sayfaları arasındaki 1px ek yeri çizgisi ve sanal sayfa boşaltma kaynaklı koyu boşluklar giderildi; Oto-Kaydır hız sürgüsü eklendi.")
    ];

    public static readonly string[] PlannedRoadmap =
    [
        "Sekme oturumu anlık görüntüsü (Workspace Snapshot) dışa/içe aktarma.",
        "Uçtan uca şifreli profil ve yer imi senkronizasyonu (Aether Sync).",
        "Gelişmiş indirme zamanlayıcı ve hız sınırlayıcı."
    ];

    public static string WhatsNewPath(SettingsService svc, string? version = null) =>
        Path.Combine(svc.ProfileDir, string.IsNullOrWhiteSpace(version) ? "whatsnew.html" : $"whatsnew_{version.Replace('.', '_')}.html");

    public static string WriteWhatsNewHtml(SettingsService svc, string? version = null)
    {
        var d = svc.Data;
        var t = SettingsService.GetTheme(d.Theme);
        var acc1 = !string.IsNullOrWhiteSpace(d.CustomAccent) ? d.CustomAccent : t.Accent1;
        var accBright = !string.IsNullOrWhiteSpace(d.CustomAccent) ? d.CustomAccent : t.AccentBright;

        var rel = ReleaseHistory.FirstOrDefault(r => !string.IsNullOrWhiteSpace(version) && r.Version.Equals(version, StringComparison.OrdinalIgnoreCase))
                  ?? ReleaseHistory[0];

        var langCode = LocalizationService.CurrentCode;
        var htmlDir = LocalizationService.IsRtlLanguage(langCode) ? "rtl" : "ltr";
        var wnTitle = LocalizationService.T("wn.title");
        var wnBadge = LocalizationService.T("wn.badge");
        var wnIntroDesc = LocalizationService.T("wn.intro_desc");
        var wnVerPill = LocalizationService.T("wn.version_pill");
        var wnFeatPill = LocalizationService.T("wn.features_pill");
        var wnDeckPill = LocalizationService.T("wn.deck_pill");
        var wnHlTag = LocalizationService.T("wn.highlight_tag");
        var wnActPill = LocalizationService.T("wn.active_pill");
        var wnReadyTag = LocalizationService.T("wn.ready_tag");
        var wnReadyTitle = LocalizationService.T("wn.ready_title");
        var wnReadyDesc = LocalizationService.T("wn.ready_desc");
        var wnOpenSet = LocalizationService.T("wn.open_settings");
        var wnHappy = LocalizationService.T("wn.happy_browsing");
        var wnPrev = LocalizationService.T("wn.prev");
        var wnNext = LocalizationService.T("wn.next");
        var wnHint = LocalizationService.T("wn.hint");

        // Dynamically build 3D slides from the selected release's highlights!
        var introTitle = rel.Title.StartsWith("Aether", StringComparison.OrdinalIgnoreCase)
            ? rel.Title
            : $"Aether v{rel.Version} — {rel.Title}";
        var slideEntries = new List<(string Tag, string Title, string Desc, string[] Pills, bool IsFinal, bool TranslateBody)>
        {
            ($"{rel.Date} • v{rel.Version}", introTitle,
             wnIntroDesc,
             [$"{wnVerPill} v{rel.Version}", $"{rel.Highlights.Length} {wnFeatPill}", wnDeckPill], false, false)
        };

        for (int i = 0; i < rel.Highlights.Length; i++)
        {
            var h = rel.Highlights[i];
            int colon = h.IndexOf(':');
            string hTitle = colon > 3 && colon < 64 ? h[..colon].Trim() : $"{wnHlTag} #{i + 1}";
            string hDesc = colon > 3 && colon < 64 ? h[(colon + 1)..].Trim() : h;
            slideEntries.Add(($"v{rel.Version} {wnHlTag}", hTitle, hDesc, [$"v{rel.Version}", wnActPill], false, true));
        }

        slideEntries.Add((wnReadyTag, wnReadyTitle, wnReadyDesc,
            ["aether://settings", "aether://whatsnew", $"v{rel.Version}"], true, false));

        var slidesHtmlSb = new StringBuilder();
        int totalSlides = slideEntries.Count;
        for (int i = 0; i < totalSlides; i++)
        {
            var (tag, title, desc, pills, isFinal, trBody) = slideEntries[i];
            var numStr = $"{i + 1:D2} / {totalSlides:D2}";
            var pillsHtml = string.Join("", pills.Select(p => $"<span class='pill'>{System.Net.WebUtility.HtmlEncode(p)}</span>"));
            var footHtml = isFinal
                ? $"<button class='cta' onclick='openSettings()'>{System.Net.WebUtility.HtmlEncode(wnOpenSet)}</button><span style='font-size:12px;color:var(--muted);'>{System.Net.WebUtility.HtmlEncode(wnHappy)}</span>"
                : $"<span style='font-size:12px;color:var(--muted);'>Aether v{System.Net.WebUtility.HtmlEncode(rel.Version)}</span>";
            var trAttrTitle = (i == 0 || trBody) ? " data-tr='1'" : "";
            var trAttrDesc = trBody ? " data-tr='1'" : "";
            slidesHtmlSb.AppendLine($"""
      <article class="slide" data-idx="{i}">
        <div class="slide-top"><span class="slide-num">{numStr}</span><span class="slide-tag">{System.Net.WebUtility.HtmlEncode(tag)}</span></div>
        <div class="slide-body">
          <h1 class="slide-title"{trAttrTitle}>{System.Net.WebUtility.HtmlEncode(title)}</h1>
          <p class="slide-desc"{trAttrDesc}>{System.Net.WebUtility.HtmlEncode(desc)}</p>
          <div class="pills">{pillsHtml}</div>
        </div>
        <div class="slide-foot">{footHtml}</div>
      </article>
""");
        }
        var slidesHtml = slidesHtmlSb.ToString();
        var verOptionsHtml = string.Join("", ReleaseHistory.Select(r =>
            $"<option value='{r.Version}'{(r.Version == rel.Version ? " selected" : "")}>v{r.Version} — {System.Net.WebUtility.HtmlEncode(r.Date)}</option>"));

        var nativeBgCss = SettingsService.BuildNativePageCssBackground(d, t,
            fallback: $"radial-gradient(circle at 20% 20%, {acc1}26, transparent 48%), radial-gradient(circle at 80% 80%, {t.Accent2}22, transparent 50%), {t.Bg}");
        var html = $$"""
<!DOCTYPE html>
<html lang="{{langCode}}" dir="{{htmlDir}}">
<head>
<meta charset="utf-8"/>
<title>Aether v{{rel.Version}} — {{System.Net.WebUtility.HtmlEncode(wnTitle)}}</title>
<style>
  :root {
    --bg: {{t.Bg}};
    --surface: {{t.Surface}};
    --card: {{t.Card}};
    --border: {{t.Border}};
    --acc1: {{acc1}};
    --acc2: {{t.Accent2}};
    --accBright: {{accBright}};
    --text: #f1f5f9;
    --muted: #94a3b8;
  }
  * { box-sizing: border-box; user-select: none; }
  html, body {
    margin: 0; width: 100%; height: 100%; overflow: hidden;
    background: {{nativeBgCss}};
    background-attachment: fixed;
    color: var(--text);
    font-family: "{{d.FontFamily}}", "Segoe UI", system-ui, sans-serif;
    display: flex; flex-direction: column;
  }
  header {
    display: flex; align-items: center; justify-content: space-between;
    padding: 20px 34px; z-index: 20;
  }
  .badge {
    font-size: 11px; font-weight: 700; letter-spacing: 1.5px; text-transform: uppercase;
    color: var(--accBright); background: var(--surface); border: 1px solid var(--border);
    padding: 5px 12px; border-radius: 999px;
  }
  .counter { font-size: 13px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .stage-wrap {
    flex: 1; position: relative; display: flex; align-items: center; justify-content: center;
    perspective: 1450px; overflow: hidden;
  }
  .stage {
    position: relative; width: min(720px, 84vw); height: min(440px, 62vh);
    transform-style: preserve-3d;
  }
  .slide {
    position: absolute; inset: 0;
    background: linear-gradient(155deg, var(--surface) 0%, var(--card) 100%);
    border: 1px solid var(--border);
    border-radius: 22px;
    padding: 36px 40px;
    display: flex; flex-direction: column; justify-content: space-between;
    box-shadow: 0 30px 80px rgba(0,0,0,.55), inset 0 1px 0 rgba(255,255,255,.06);
    transition: transform .65s cubic-bezier(.22, 1, .36, 1), opacity .5s ease, filter .5s ease, border-color .35s;
    transform-style: preserve-3d;
    cursor: pointer;
    overflow: hidden;
  }
  .slide::before {
    content: ""; position: absolute; inset: -1px; pointer-events: none;
    background: radial-gradient(520px circle at var(--mx, 50%) var(--my, 20%), {{accBright}}22, transparent 55%);
    opacity: 0; transition: opacity .25s;
  }
  .slide.active { border-color: var(--accBright); cursor: default; }
  .slide.active::before { opacity: 1; }
  .slide.prev { transform: translateX(-62%) translateZ(-260px) rotateY(30deg) scale(.86); opacity: .48; filter: brightness(.72); }
  .slide.next { transform: translateX(62%) translateZ(-260px) rotateY(-30deg) scale(.86); opacity: .48; filter: brightness(.72); }
  .slide.far-prev { transform: translateX(-115%) translateZ(-460px) rotateY(42deg) scale(.72); opacity: 0; pointer-events: none; }
  .slide.far-next { transform: translateX(115%) translateZ(-460px) rotateY(-42deg) scale(.72); opacity: 0; pointer-events: none; }

  .slide-top { display: flex; align-items: center; justify-content: space-between; transform: translateZ(26px); }
  .slide-num { font-size: 12px; font-weight: 700; letter-spacing: 2px; color: var(--accBright); }
  .slide-tag { font-size: 11px; color: var(--muted); border: 1px solid var(--border); padding: 4px 10px; border-radius: 999px; }

  .slide-body { transform: translateZ(42px); margin: auto 0; }
  .slide-title { font-size: clamp(24px, 3vw, 34px); font-weight: 700; letter-spacing: -.4px; margin: 0 0 12px 0; line-height: 1.18; }
  .slide-desc { font-size: 14.5px; color: var(--muted); line-height: 1.65; margin: 0 0 22px 0; max-width: 560px; }

  .pills { display: flex; flex-wrap: wrap; gap: 8px; }
  .pill {
    font-size: 12px; color: var(--text); background: var(--bg); border: 1px solid var(--border);
    padding: 6px 12px; border-radius: 9px;
  }
  .slide-foot { display: flex; align-items: center; justify-content: space-between; transform: translateZ(24px); }
  .cta {
    background: var(--acc1); color: #fff; border: none; border-radius: 10px;
    padding: 10px 18px; font-size: 13px; font-weight: 600; cursor: pointer;
    transition: transform .15s, filter .15s;
  }
  .cta:hover { filter: brightness(1.12); transform: translateY(-1px); }

  footer {
    display: flex; align-items: center; justify-content: center; gap: 18px;
    padding: 18px 24px 28px; z-index: 20;
  }
  .nav-btn {
    width: 38px; height: 38px; border-radius: 10px; border: 1px solid var(--border);
    background: var(--surface); color: var(--text); font-size: 16px; cursor: pointer;
    display: flex; align-items: center; justify-content: center; transition: border-color .15s, background .15s;
  }
  .nav-btn:hover { border-color: var(--accBright); background: var(--card); }
  .dots { display: flex; gap: 8px; }
  .dot {
    width: 8px; height: 8px; border-radius: 999px; background: var(--border);
    cursor: pointer; transition: width .25s, background .25s;
  }
  .dot.active { width: 26px; background: var(--accBright); }
  .hint { position: fixed; bottom: 10px; right: 18px; font-size: 11px; color: var(--muted); opacity: .65; }
  .ver-select {
    background: var(--surface); color: var(--text); border: 1px solid var(--border);
    border-radius: 8px; padding: 4px 10px; font-size: 12px; outline: none; cursor: pointer;
    color-scheme: dark;
  }
  .ver-select option { background: #14141b; color: #f1f5f9; }
</style>
</head>
<body>
  <header>
    <div style="display:flex;align-items:center;gap:12px;">
      <div class="badge">AETHER v{{rel.Version}} • {{System.Net.WebUtility.HtmlEncode(wnBadge)}}</div>
      <select class="ver-select" onchange="openVersion(this.value)">
        {{verOptionsHtml}}
      </select>
    </div>
    <div class="counter" id="counter">01 / {{totalSlides:D2}}</div>
  </header>

  <div class="stage-wrap">
    <div class="stage" id="stage">
{{slidesHtml}}
    </div>
  </div>

  <footer>
    <button class="nav-btn" onclick="step(-1)" title="{{System.Net.WebUtility.HtmlEncode(wnPrev)}}">‹</button>
    <div class="dots" id="dots"></div>
    <button class="nav-btn" onclick="step(1)" title="{{System.Net.WebUtility.HtmlEncode(wnNext)}}">›</button>
  </footer>
  <div class="hint">{{System.Net.WebUtility.HtmlEncode(wnHint)}}</div>

  <script>
    const slides = Array.from(document.querySelectorAll('.slide'));
    const dotsEl = document.getElementById('dots');
    const counterEl = document.getElementById('counter');
    let cur = 0;

    slides.forEach((s, i) => {
      const d = document.createElement('div');
      d.className = 'dot';
      d.onclick = () => go(i);
      dotsEl.appendChild(d);
      s.onclick = () => { if (i !== cur) go(i); };
      s.addEventListener('mousemove', e => {
        if (i !== cur) return;
        const r = s.getBoundingClientRect();
        const x = (e.clientX - r.left) / r.width;
        const y = (e.clientY - r.top) / r.height;
        s.style.setProperty('--mx', (x * 100).toFixed(1) + '%');
        s.style.setProperty('--my', (y * 100).toFixed(1) + '%');
        const rx = (0.5 - y) * 7;
        const ry = (x - 0.5) * 9;
        s.style.transform = `translateZ(18px) rotateX(${rx.toFixed(2)}deg) rotateY(${ry.toFixed(2)}deg)`;
      });
      s.addEventListener('mouseleave', () => {
        if (i === cur) s.style.transform = 'translateZ(0) rotateX(0deg) rotateY(0deg)';
      });
    });

    function go(idx) {
      cur = Math.max(0, Math.min(slides.length - 1, idx));
      slides.forEach((s, i) => {
        s.className = 'slide';
        s.style.transform = '';
        const diff = i - cur;
        if (diff === 0) s.classList.add('active');
        else if (diff === -1) s.classList.add('prev');
        else if (diff === 1) s.classList.add('next');
        else if (diff < -1) s.classList.add('far-prev');
        else s.classList.add('far-next');
      });
      Array.from(dotsEl.children).forEach((d, i) => d.classList.toggle('active', i === cur));
      counterEl.textContent = String(cur + 1).padStart(2, '0') + ' / ' + String(slides.length).padStart(2, '0');
    }

    function step(delta) { go((cur + delta + slides.length) % slides.length); }

    window.addEventListener('keydown', e => {
      if (e.key === 'ArrowRight' || e.key === ' ') { e.preventDefault(); step(1); }
      else if (e.key === 'ArrowLeft') { e.preventDefault(); step(-1); }
    });
    let wheelLock = 0;
    window.addEventListener('wheel', e => {
      const now = Date.now();
      if (now - wheelLock < 360) return;
      wheelLock = now;
      if (e.deltaY > 10 || e.deltaX > 10) step(1);
      else if (e.deltaY < -10 || e.deltaX < -10) step(-1);
    }, { passive: true });

    function openSettings() {
      if (window.chrome && window.chrome.webview)
        window.chrome.webview.postMessage(JSON.stringify({ type: 'settings_action', action: 'open_settings_page' }));
    }
    function openVersion(ver) {
      if (window.chrome && window.chrome.webview)
        window.chrome.webview.postMessage(JSON.stringify({ type: 'settings_action', action: 'open_whatsnew_version', value: ver }));
    }

    go(0);

    // Auto-translate Turkish release notes into any of the 16 selected languages (cached in localStorage!)
    (async function translateSlidesIfNeeded() {
      const targetLang = '{{langCode}}';
      if (!targetLang || targetLang === 'tr') return;
      const cacheKey = 'aether_wn_tr_{{rel.Version}}_' + targetLang;
      const els = Array.from(document.querySelectorAll('[data-tr="1"]'));
      if (els.length === 0) return;
      try {
        const cached = JSON.parse(localStorage.getItem(cacheKey) || 'null');
        if (Array.isArray(cached) && cached.length === els.length) {
          els.forEach((el, i) => { if (cached[i]) el.textContent = cached[i]; });
          return;
        }
      } catch(_) {}
      try {
        const sep = '\n###AETHER###\n';
        const joined = els.map(e => e.textContent).join(sep);
        const url = 'https://translate.googleapis.com/translate_a/single?client=gtx&sl=tr&tl=' + encodeURIComponent(targetLang) + '&dt=t&q=' + encodeURIComponent(joined);
        const resp = await fetch(url);
        if (!resp.ok) return;
        const data = await resp.json();
        const full = (data && data[0]) ? data[0].map(p => p[0] || '').join('') : '';
        const parts = full.split(/\s*###\s*AETHER\s*###\s*/i);
        if (parts.length === els.length) {
          els.forEach((el, i) => { if (parts[i] && parts[i].trim()) el.textContent = parts[i].trim(); });
          try { localStorage.setItem(cacheKey, JSON.stringify(parts.map(x => x.trim()))); } catch(_) {}
        }
      } catch(_) {}
    })();
  </script>
</body>
</html>
""";
        var path = WhatsNewPath(svc, version);
        File.WriteAllText(path, html, new UTF8Encoding(false));
        return new Uri(path).AbsoluteUri;
    }
}
