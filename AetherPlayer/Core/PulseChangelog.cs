namespace AetherPlayer.Core;

public sealed record PulsePatchItem(string Tag, string Text);

public sealed record PulseReleaseEntry(
    string Version,
    string Date,
    string Title,
    PulsePatchItem[] Items);

/// <summary>
/// Structured Release &amp; Patch Log archive for Aether Pulse.
/// Displayed inside PulseChangelogWindow and highlighted automatically after updates.
/// </summary>
public static class PulseChangelog
{
    public static readonly IReadOnlyList<PulseReleaseEntry> Entries =
    [
        new("1.4.0", "2026-12-29", "Pulse v1.4.0 — AppBar WindowShade, Görünüm Stüdyosu, Storyboard & Akıllı Listeler",
        [
            new("YENİ", "Windows AppBar (SHAppBarMessage) destekli WindowShade: Üst/Alt/Sol/Sağ şeride geçince diğer pencerelerin çalışma alanı otomatik ayarlanır — başlık ve sürükleme çubukları asla şerit altında kalmaz!"),
            new("YENİ", "4 sekmeli Görünüm & Özelleştirme Stüdyosu: 8 Sinema Teması, 8 dairesel vurgu rengi, 3 zaman çizelgesi stili, 3 kontrol çubuğu düzeni, cam opaklığı, albüm kapağı şekli ve 7 HUD görünürlük anahtarı."),
            new("YENİ", "4×4 Sahne Önizleme Izgarası (Storyboard + PNG özet kartı), Akıllı Çalma Listeleri (En Çok Dinlenenler / Son Çalınanlar / Hi-Res FLAC / Kısa Parçalar), ReplayGain ses normalizasyonu, Yadif Deinterlace ve piksel-merkezli önizleme balonu.")
        ]),
        new("1.3.15", "2026-12-29", "2. Tur Tasarım & Oynatıcı Denetimi (17 Düzeltme)",
        [
            new("TASARIM", "Tüm uygulama genelinde koyu Obsidian ToolTip ve ContextMenu ayırıcıları eklendi; WindowShade yatay/dikey şerit ve Müzik Sahnesi küçük/yüksek DPI ekranlarda artık taşmıyor."),
            new("YENİ", "Ses & Görüntü Stüdyosu'na canlı ikincil altyazı önizleme kutusu eklendi; URL/yayın akışlarında kare yakalama (Shift+S) etkinleştirildi."),
            new("DÜZELTME", "Asenkron durdurma yarış koruması, WindowShade zaman etiketi tıklama, Kısayol Sıfırlama çakışması, Tekrar Modu sahte OSD ve hızlı taramada ffmpeg iptali giderildi.")
        ]),
        new("1.3.14", "2026-12-29", "Kapsamlı Kararlılık Denetimi (16 Düzeltme)",
        [
            new("DÜZELTME", "Durdurma işlemi arka plana alınarak UI donmaları giderildi; soğuk açılışta URL/akış bağlantıları doğrudan oynatılır ve eski akış çözümlemeleri iptal edilir."),
            new("DÜZELTME", "WindowShade ve Kenar Çubuğu kenar sabitleme, çift tık sızıntısı, 6px kenarlık kilidi, yüksek DPI sürükleme ve ekran dışına taşan araç pencereleri düzeltildi."),
            new("DÜZELTME", "90° döndürmede D3D11VA uyumu, SQLite erken erişim koruması, güncelleyici sürüm eşleştirme & %/! dosya yolu güvenliği, WatchTogether kopma algılama ve ANSI altyazı önbellek çakışması giderildi.")
        ]),
        new("1.3.13", "2026-12-28", "Stüdyo ve Kaydırıcı Kararlılık Yaması",
        [
            new("DÜZELTME", "Ses ve Görüntü Stüdyosu açılırken dikey EQ kaydırıcısının neden olduğu WPF şablon hatası giderildi."),
            new("DÜZELTME", "WindowShade ve Stüdyo dikey kaydırıcılarında Track yönü açıkça belirtildi; yatay ve dikey kaydırma çubukları tek yön-duyarlı şablon kullanıyor."),
            new("TASARIM", "Devre dışı kontrollerin yanıltıcı hover vurgusu ve el imleci kaldırıldı.")
        ]),
        new("1.3.12", "2026-12-28", "Açık Akış Çözücü: Radyo, Podcast, HLS/DASH",
        [
            new("YENİ", "Uzantısız Icecast/Shoutcast radyo, HLS ve DASH bağlantıları içerik türüne göre otomatik algılanır; istasyon adı gösterilir."),
            new("YENİ", "Açık podcast/RSS beslemeleri: tek bağlantıyla son bölümü oynat veya tüm bölümleri oynatma listesine çek; .pls/.m3u radyo listeleri desteklenir."),
            new("İYİ", "Daha anlaşılır Türkçe hata mesajları (erişim kısıtlı, bulunamadı, süresi dolmuş, ağ hatası).")
        ]),
        new("1.3.11", "2026-12-28", "Sürüm & Yama Günlüğü Merkezi + Canlı Güncelleme Takibi",
        [
            new("YENİ", "Sürüm & Yama Notları Penceresi: Üst çubuktaki sürüm rozetinden (veya Araçlar menüsünden) tüm geçmiş sürümleri, yamaları ve canlı GitHub güncelleme durumunu tek ekranda görüntüle."),
            new("YENİ", "Tek tıkla manuel güncelleme kontrolü ve Setup'sız atomik yerinde güncelleme (player-latest) ile ses, kısayol, EQ ve oynatma listelerin hiç kaybolmadan güncellenir."),
            new("TEMİZ", "Sıfır kişisel veri dağıtımı: Yeni kurulumlarda oynatıcı tamamen boş ve temiz başlar; tüm ayarlar %LOCALAPPDATA%\\AetherPulseData altında izole saklanır.")
        ]),
        new("1.3.10", "2026-12-28", "Seçilebilir Oynatma Listesi Kütüphanesi & Stüdyo Kararlılık Yaması",
        [
            new("YENİ", "İki katmanlı Oynatma Listesi Kütüphanesi: Üstte seçilebilir Oynatma Listelerim rafı, hemen altında seçili listenin şarkıları; klasör/M3U/YouTube çekimleri otomatik kayıtlı liste olur."),
            new("YENİ", "Şarkı üzerinde sağ tıkla 'Oynatma Listesine Ekle' ve WindowShade hızlı liste menüsünde kayıtlı tüm listelere tek tık erişim."),
            new("DÜZELTME", "Ses & Görüntü Stüdyosu (10-Bant EQ + Renk) açılışında dikey Slider şablonundan kaynaklanan WPF hatası kökten giderildi.")
        ]),
        new("1.3.9", "2026-12-28", "Evrensel 4 Kenar WindowShade Modu & 5× Hızlı Açılış",
        [
            new("YENİ", "Winamp tarzı Evrensel 4 Kenar WindowShade Şerit Modu (Alt+W / ▬): Üst & Alt (46px yatay) ve Sol & Sağ (58px dikey) kenarlara sürükle-sabitle + canlı mini spektrum göstergesi."),
            new("HIZ", "Paralel arka plan LibVLC ısınması (--no-lua --no-stats), asenkron SQLite/FFmpeg çözümü ve tek seferlik veri göçüyle açılış süresi ~0.5 sn'ye indirildi."),
            new("YENİ", "Milisaniye hassasiyetli tanı günlüğü (pulse.log) eklendi — Araçlar menüsünden tek tıkla açılabilir.")
        ]),
        new("1.3.8", "2026-12-28", "Yeni Mini Oynatıcı & Kenar Çubuğu Modu",
        [
            new("TASARIM", "Mini Oynatıcı (P / 📌) sıfır çakışmalı yatay cam müzik kartına kavuştu; albüm kapaklarındaki siyah şerit ImageBrush (UniformToFill) ile kökten kaldırıldı."),
            new("YENİ", "Kenar Çubuğu Modu (Alt+S / ◧): Ekranın sağ veya sol kenarına tam boy sabitlenen, yerleşik oynatma listeli ve ⋯ tam araçlar menülü çalışma modu.")
        ]),
        new("1.3.7", "2026-12-28", "İzole Kullanıcı Verisi & Kısayol/Fare Anahtarları",
        [
            new("DÜZELTME", "Tüm kullanıcı ayarları (ses düzeyi, kısayollar, EQ, geçmiş, oynatma listeleri) %LOCALAPPDATA%\\AetherPulseData klasörüne taşındı; güncellemeler ses ayarını asla sıfırlamaz."),
            new("YENİ", "Her klavye kısayolu ve fare kontrolü (çift tık / tekerlek) için modern Obsidian CheckBox ile tek tık aç/kapa desteği."),
            new("DÜZELTME", "Ayarlar penceresi kapanınca ana pencerenin küçülmesi ve arka planda parça değişince öne fırlaması düzeltildi.")
        ]),
        new("1.3.3", "2026-12-28", "8 Yönlü Pencere Boyutlandırma & Klasik Sağ Tık Menüsü",
        [
            new("YENİ", "4 kenar + 4 köşe pürüzsüz pencere boyutlandırma tutamakları eklendi; sol tık yanlışlıkla duraklatma kaldırıldı."),
            new("YENİ", "Klasik Oynatma / Ses / Görüntü / Altyazı / Araçlar (Tools) / Oynatma Listesi sağ tık menüsü.")
        ]),
        new("1.3.0", "2026-12-27", "Aether Pulse Temel Sinema & Hi-Res Müzik Motoru",
        [
            new("YENİ", "A-B görsel zaman çizelgesi şeridi, çoklu monitör tam ekran seçici, canlı altyazı stil stüdyosu, D3D11VA donanım hızlandırma ve sıfır beyaz çerçeve koruması.")
        ])
    ];
}
