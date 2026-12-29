namespace AetherV2.Core;

public sealed record FolioPatchItem(string Tag, string Text);

public sealed record FolioReleaseEntry(
    string Version,
    string Date,
    string Title,
    FolioPatchItem[] Items);

/// <summary>
/// Structured Release &amp; Patch Log archive for Aether Folio (Book, Manga &amp; PDF Reader).
/// </summary>
public static class FolioChangelog
{
    public static readonly IReadOnlyList<FolioReleaseEntry> Entries =
    [
        new("2.37.0", "2026-12-29", "Folio Pro — 3 Sekmeli Stüdyo, Bionic Okuma, Okuma Cetveli, Özel Raflar & OPDS",
        [
            new("YENİ", "3 sekmeli yenilenmiş Aa Stüdyosu: 8 tema (4×2 mini kağıt kartları), 6 dairesel canlı vurgu rengi, 8 yazı tipi, paragraf/kenar boşluğu, ilk satır girintisi, yazı kalınlığı, 4 kademeli sayfa boşluğu ve sayfa çerçevesi."),
            new("YENİ", "Okuma Cetveli (imleci takip eden odak şeridi), Bionic Okuma (hızlı okuma için kalın kelime başları) ve kullanıcı tanımlı Özel Kitaplık Rafları (+ Raf)."),
            new("YENİ", "Dahili OPDS Katalog Tarayıcı (Standard Ebooks, Project Gutenberg, yerel Calibre/Kavita) ve .md (Markdown) + .fb2 (FictionBook) format desteği.")
        ]),
        new("2.36.6", "2026-12-29", "2. Tur Tasarım & Okuyucu Denetimi (16 Düzeltme)",
        [
            new("TASARIM", "Uzun EPUB İçindekiler (TOC) ve vurgu menülerine kaydırma çubuğu eklendi; Yama Günlüğü ve vitrin yıldız butonlarındaki beyaz Aero hover bozulması ile Pamuk/Sepya kontrastları düzeltildi."),
            new("DÜZELTME", "Ortak klasördeki (İndirilenler vb.) tekil EPUB/PDF/TXT kitaplar artık vitrinde birbirini gizlemiyor; Çift Sayfa modunda son sayfa %100 tamamlandı olarak işleniyor."),
            new("DÜZELTME", "Büyütülmüş pencereden Odak Modu geçişi, % ile sayfaya gitme, Panel Büyüteç Alt+Tab kapanması, Escape diyalogları ve kapak önbelleği eklendi.")
        ]),
        new("2.36.5", "2026-12-29", "Kapsamlı Okuyucu Hata Denetimi (17 Düzeltme)",
        [
            new("DÜZELTME", "Metin sağ tık menüsündeki 'Vurgula (4 Renk)' alt menüsü artık düzgün açılıyor; çok paragraflı vurgular kalıcı olarak kaydediliyor."),
            new("DÜZELTME", "Hızlı sayfa çevirmede CBZ/ZIP kaynak yarış durumu, tekil pencere odaklaması, TTS süreç çakışması ve Pamuk/Sepya tema ikon kontrastı giderildi."),
            new("DÜZELTME", "Bağımsız Folio güncellemeleri artık yeniden başlatmada doğrudan Aether Folio (--reader) olarak açılıyor; komut satırı dosya+bayrak sırası serbest bırakıldı.")
        ]),
        new("2.36.4", "2026-12-28", "Güncelleme Kararlılık Yaması",
        [
            new("DÜZELTME", "Folio kapatıldığında arka planda penceresiz kalan süreç artık tamamen kapanıyor; bu süreç dosyaları kilitleyip yerinde güncellemenin geri alınmasına yol açıyordu."),
            new("DÜZELTME", "Güncelleyici tüm Aether örnekleri kapanana kadar bekler; dosyalar kilitliyse kuruluma dokunmadan güncellemeyi bir sonraki açılışa bırakır.")
        ]),
        new("2.36.3", "2026-12-28", "Bağımsız GitHub Otomatik Güncelleyici & Yama Günlüğü",
        [
            new("YENİ", "Aether Folio bağımsız açıldığında da (Aether Browser kapalıyken) GitHub Releases üzerinden arka planda ETag 304 ile güncellemeleri denetler ve Setup açmadan tek tıkla günceller."),
            new("YENİ", "Sürüm & Yama Notları Penceresi: Üst çubuktaki sürüm rozetinden tüm Folio sürümlerini, yamalarını, canlı güncelleme durumunu ve folio.log tanı günlüğünü görüntüle."),
            new("TEMİZ", "Sıfır kişisel veri dağıtımı: Yeni kurulumlarda Folio tamamen boş kütüphaneyle başlar; tüm okuma ilerlemesi, favoriler ve notlar yalnızca kullanıcı profilinde saklanır.")
        ]),
        new("2.36.2", "2026-12-28", "Aether Folio Pro Okuyucu Yükseltmesi",
        [
            new("YENİ", "Vitrin Favorileri (★), Filtre Sekmeleri (Tümü / Favoriler / Okunuyor / Tamamlanan), canlı vitrin arama ve kapak kartı sağ tık menüsü."),
            new("YENİ", "4 renkli editoryal metin vurgulama (Kehribar, Nane, Gül, Gök), kişisel okuma notları ve tek tıkla Markdown (.md) not dışa aktarma."),
            new("YENİ", "Engelleyici olmayan yüzen metin içi arama çubuğu (Ctrl+F), gece okuma parlaklık karartıcısı (%45–%100), bölüm sonu 'Sonraki Bölüm' geçişi ve folio.log tanı günlüğü.")
        ]),
        new("2.36.1", "2026-12-28", "Aether Folio Marka Kimliği & Katlanmış A Logosu",
        [
            new("TASARIM", "Aether Folio özel amber-terakota katlanmış A kitap logosu, Başlat/Masaüstü kısayol ikonu ve tarayıcı kenar çubuğu simgesi eklendi.")
        ]),
        new("2.36.0", "2026-12-27", "Reader V3 — Önizleme Şeridi, 2.2x Panel Büyüteç & EPUB İllüstrasyonlar",
        [
            new("YENİ", "CBZ/PDF ilerleme çubuğunda canlı sayfa önizleme şeridi (Thumbnail Scrubber) ve manga sayfalarında 2.2x dairesel GPU panel büyüteç (Lens Zoom)."),
            new("YENİ", "EPUB light novel içindeki gömülü illüstrasyonların tam paragraf konumunda yüksek kaliteli gösterimi ve günlük/toplam okuma istatistikleri.")
        ])
    ];
}
