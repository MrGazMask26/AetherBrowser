using System.Text.Json;

namespace AetherV2.Core;

/// <summary>
/// Full phrase dictionary for WPF panels, aether://settings, and New Tab across EN, DE, ES, FR, and RU.
/// Allows 100% live translation of every section, heading, control, and button without duplicating HTML.
/// </summary>
public static class SettingsTranslations
{
    public static string TranslatePhrase(string trText, string langCode)
    {
        if (langCode == "tr" || string.IsNullOrWhiteSpace(trText)) return trText;
        var trimmed = trText.Trim();
        if (Map.TryGetValue(trimmed, out var langs))
        {
            if (langs.TryGetValue(langCode, out var hit)) return hit;
            if (langs.TryGetValue("en", out var enHit)) return enHit;
        }
        return trText;
    }

    public static string GetClientMapJson(string langCode)
    {
        if (langCode == "tr") return "{}";
        var flat = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in Map)
        {
            if (kv.Value.TryGetValue(langCode, out var v)) flat[kv.Key] = v;
            else if (kv.Value.TryGetValue("en", out var en)) flat[kv.Key] = en;
        }
        return JsonSerializer.Serialize(flat);
    }

    private static Dictionary<string, string> L(string en, string de, string es, string fr, string ru) => new()
    {
        ["en"] = en, ["de"] = de, ["es"] = es, ["fr"] = fr, ["ru"] = ru
    };

    private static readonly Dictionary<string, Dictionary<string, string>> Map = new(StringComparer.Ordinal)
    {
        // Sidebar group headers & search
        ["Tasarım & Kişiselleştirme"] = L("Design & Personalization", "Design & Personalisierung", "Diseño y Personalización", "Design et Personnalisation", "Дизайн и персонализация"),
        ["Gezinme & Oyuncu"] = L("Browsing & Gaming", "Surfen & Gaming", "Navegación y Juegos", "Navigation et Jeux", "Навигация и игры"),
        ["Güvenlik & Gizlilik"] = L("Security & Privacy", "Sicherheit & Datenschutz", "Seguridad y Privacidad", "Sécurité et Confidentialité", "Безопасность и приватность"),
        ["Sistem"] = L("System", "System", "Sistema", "Système", "Система"),
        ["✕ Temizle"] = L("✕ Clear", "✕ Löschen", "✕ Limpiar", "✕ Effacer", "✕ Очистить"),
        ["Eşleşen ayar bulunamadı"] = L("No matching settings found", "Keine passenden Einstellungen", "No se encontraron ajustes", "Aucun paramètre trouvé", "Настройки не найдены"),
        ["Farklı bir anahtar kelime deneyin veya aramayı temizleyin."] = L("Try a different keyword or clear the search.", "Versuche ein anderes Stichwort.", "Prueba otra palabra clave.", "Essayez un autre mot-clé.", "Попробуйте другой запрос."),

        // MainWindow WPF labels (Find Bar, Vertical Tabs, Shields, Translator, Media Center, Lock)
        ["◈ Gizli"] = L("◈ Private", "◈ Privat", "◈ Privado", "◈ Privé", "◈ Приват"),
        ["SEKMELER"] = L("TABS", "TABS", "PESTAÑAS", "ONGLETS", "ВКЛАДКИ"),
        ["Sayfada Ara:"] = L("Find in Page:", "Auf Seite suchen:", "Buscar en la página:", "Rechercher :", "Поиск на странице:"),
        ["Aether için yeni bir sürüm hazır."] = L("A new version of Aether is ready.", "Neue Aether-Version verfügbar.", "Nueva versión de Aether lista.", "Nouvelle version d'Aether prête.", "Доступна новая версия Aether."),
        ["◈ Aether Kalkanlar"] = L("◈ Aether Shields", "◈ Aether-Schutz", "◈ Escudos Aether", "◈ Boucliers Aether", "◈ Щиты Aether"),
        ["Tüm Siteler"] = L("All Sites", "Alle Seiten", "Todos los sitios", "Tous les sites", "Все сайты"),
        ["Kalkan AÇIK"] = L("Shields ON", "Schutz AN", "Escudo ACTIVO", "Bouclier ACTIF", "Щит ВКЛ"),
        ["Kalkan KAPALI"] = L("Shields OFF", "Schutz AUS", "Escudo INACTIVO", "Bouclier INACTIF", "Щит ВЫКЛ"),
        ["Genel Reklam & İzleyici Engelleyici"] = L("Global Ad & Tracker Blocker", "Werbe- & Tracker-Blocker", "Bloqueador de anuncios y rastreadores", "Bloqueur de pubs et traqueurs", "Блокировщик рекламы и трекеров"),
        ["Pop-up & İstenmeyen Sekme Engelleyici"] = L("Pop-up & Unwanted Tab Blocker", "Pop-up- & Tab-Blocker", "Bloqueador de ventanas emergentes", "Bloqueur de pop-ups", "Блокировщик всплывающих окон"),
        ["Agresif Reklam Yönlendirme Koruması"] = L("Aggressive Ad Redirect Protection", "Aggressiver Weiterleitungsschutz", "Protección contra redirecciones", "Protection contre les redirections", "Защита от рекламных редиректов"),
        ["Çerez (GDPR) Banner Otomatik Reddet"] = L("Auto-Reject Cookie (GDPR) Banners", "Cookie-Banner automatisch ablehnen", "Rechazar banners de cookies (GDPR)", "Refuser auto les bannières cookies", "Автоотклонение баннеров Cookie"),
        ["YouTube SponsorBlock (Sponsorları Atla)"] = L("YouTube SponsorBlock (Skip Sponsors)", "YouTube SponsorBlock (Sponsoren überspringen)", "YouTube SponsorBlock (Omitir patrocinios)", "YouTube SponsorBlock (Ignorer sponsors)", "YouTube SponsorBlock (Пропуск рекламы)"),
        ["Otomatik Oyun Algılama (Eko / Oyun Modu)"] = L("Auto Game Detection (Eco / Game Mode)", "Auto-Spielerkennung (Öko / Spielmodus)", "Detección automática de juegos", "Détection auto de jeux", "Автоопределение игр (Игровой режим)"),
        ["Sadece HTTPS Bağlantıları"] = L("HTTPS-Only Connections", "Nur HTTPS-Verbindungen", "Solo conexiones HTTPS", "Connexions HTTPS uniquement", "Только HTTPS-соединения"),
        ["Bu Sayfada Engellenenler"] = L("Blocked on This Page", "Auf dieser Seite blockiert", "Bloqueado en esta página", "Bloqué sur cette page", "Заблокировано на странице"),
        ["↻ Listeleri Şimdi Güncelle"] = L("↻ Update Filter Lists Now", "↻ Filterlisten aktualisieren", "↻ Actualizar listas ahora", "↻ Mettre à jour les listes", "↻ Обновить списки сейчас"),
        ["Hazır"] = L("Ready", "Bereit", "Listo", "Prêt", "Готово"),
        ["🌐 Sayfayı Çevir"] = L("Translate Page", "Seite übersetzen", "Traducir página", "Traduire la page", "Перевести страницу"),
        ["↩ Orijinale Dön"] = L("Restore Original", "Original wiederherstellen", "Restaurar original", "Restaurer l'original", "Вернуть оригинал"),
        ["Bu siteyi her zaman otomatik çevir"] = L("Always auto-translate this site", "Diese Seite immer übersetzen", "Traducir siempre este sitio", "Toujours traduire ce site", "Всегда переводить этот сайт"),
        ["Hızlı Metin / Seçim Çevirisi"] = L("Quick Text / Selection Translator", "Schnellübersetzer", "Traductor rápido de texto", "Traducteur de texte rapide", "Быстрый перевод текста"),
        ["Aether Tarayıcı Kilitli"] = L("Aether Browser Locked", "Aether Browser gesperrt", "Aether Browser bloqueado", "Aether Browser verrouillé", "Aether Browser заблокирован"),
        ["Devam etmek için PIN / şifrenizi girin."] = L("Enter your PIN / password to continue.", "PIN / Passwort eingeben.", "Introduce tu PIN / contraseña.", "Entrez votre PIN / mot de passe.", "Введите PIN / пароль."),
        ["Kilidi Aç"] = L("Unlock", "Entsperren", "Desbloquear", "Déverrouiller", "Разблокировать"),
        ["İndirme başlayınca Medya Merkezini otomatik aç"] = L("Auto-open Media Center on download", "Medien-Center bei Download öffnen", "Abrir Centro de Medios al descargar", "Ouvrir le Centre Médias au téléchargement", "Открывать Центр медиа при загрузке"),
        ["Kompakt akış kartları (daha fazla öğe sığdır)"] = L("Compact stream cards (fit more items)", "Kompakte Stream-Karten", "Tarjetas compactas", "Cartes compactes", "Компактные карточки"),
        ["Debug & İşlem Logunu başlangıçta açık tut"] = L("Keep Debug & Activity Log open on start", "Debug-Log beim Start offen halten", "Mantener log abierto al inicio", "Garder le journal ouvert", "Держать лог открытым"),
        ["▾ Debug & İşlem Logu"] = L("▾ Debug & Activity Log", "▾ Debug- & Aktivitätslog", "▾ Log de actividad", "▾ Journal d'activité", "▾ Журнал и отладка"),
        ["Medya Akış & Altyazı Yakalayıcı"] = L("Media Stream & Subtitle Sniffer", "Medien- & Untertitel-Sniffer", "Detector de flujos y subtítulos", "Détecteur de flux et sous-titres", "Перехватчик видео и субтитров"),
        ["YouTube & Video Platformları"] = L("YouTube & Video Platforms", "YouTube & Video-Plattformen", "YouTube y plataformas de video", "YouTube et plateformes vidéo", "YouTube и видеоплатформы"),
        ["Evrensel Tek Parça → MP3 İndirici"] = L("Universal Single Track → MP3 Downloader", "Einzeltrack → MP3 Downloader", "Descargador universal MP3", "Téléchargeur MP3 universel", "Загрузчик треков в MP3"),
        ["Çalma Listesi / Albüm Toplu MP3"] = L("Playlist / Album Batch MP3", "Playlist / Album Batch-MP3", "Lista / Álbum MP3 por lotes", "Playlist / Album MP3 groupé", "Плейлист / Альбом в MP3"),
        ["Yakalanan doğrudan ses akışı yok."] = L("No direct audio stream captured.", "Kein direkter Audiostream erfasst.", "Sin flujo de audio directo.", "Aucun flux audio direct capturé.", "Прямых аудиопотоков не найдено."),
        ["Hız: Sınırsız"] = L("Speed: Unlimited", "Tempo: Unbegrenzt", "Velocidad: Ilimitada", "Vitesse : Illimitée", "Скорость: Без лимита"),
        ["Limit: 2 MB/s"] = L("Limit: 2 MB/s", "Limit: 2 MB/s", "Límite: 2 MB/s", "Limite : 2 Mo/s", "Лимит: 2 МБ/с"),
        ["Limit: 5 MB/s"] = L("Limit: 5 MB/s", "Limit: 5 MB/s", "Límite: 5 MB/s", "Limite : 5 Mo/s", "Лимит: 5 МБ/с"),
        ["Limit: 10 MB/s"] = L("Limit: 10 MB/s", "Limit: 10 MB/s", "Límite: 10 MB/s", "Limite : 10 Mo/s", "Лимит: 10 МБ/с"),
        ["⟐ İş / Ofis Modu — Odak Koruması"] = L("⟐ Work / Focus Mode — Distraction Blocker", "⟐ Arbeitsmodus — Fokusschutz", "⟐ Modo Trabajo — Bloqueo de distracciones", "⟐ Mode Travail — Blocage des distractions", "⟐ Рабочий режим — Защита фокуса"),
        ["Bu site şu anki çalışma modunda dikkat dağıtıcı olarak işaretli."] = L("This site is marked as distracting in your current Focus Mode.", "Diese Seite ist im Arbeitsmodus blockiert.", "Este sitio está bloqueado en Modo Trabajo.", "Ce site est bloqué en mode Travail.", "Этот сайт заблокирован в рабочем режиме."),

        // Settings Section Titles & Subtitles
        ["Tarayıcının dilini, renklerini, ikon dilini, sekme düzenini ve araç çubuğunu anında canlı olarak şekillendir."] = L("Customize language, colors, icons, tab layout, and toolbar live.", "Passe Sprache, Farben, Symbole und Tabs live an.", "Personaliza idioma, colores, iconos y pestañas al instante.", "Personnalisez langue, couleurs, icônes et onglets en direct.", "Настройте язык, цвета, значки и вкладки в реальном времени."),
        ["Renk Temaları (15 Küratörlü Tema)"] = L("Color Themes (15 Curated Themes)", "Farbdesigns (15 kuratierte Designs)", "Temas de color (15 temas)", "Thèmes de couleur (15 thèmes)", "Цветовые темы (15 тем)"),
        ["Renk Şemaları Katalogları (Renk Teorisi & Gradyanlar)"] = L("Color Scheme Catalog (Gradients & Harmonies)", "Farbschema-Katalog", "Catálogo de esquemas de color", "Catalogue de schémas de couleurs", "Каталог цветовых схем"),
        ["Vurgu Rengi (Accent)"] = L("Accent Color", "Akzentfarbe", "Color de acento", "Couleur d'accentuation", "Акцентный цвет"),
        ["Krom, İkon Dili & Yerleşim Özelleştirme"] = L("Chrome, Icon Style & Layout Customization", "Oberfläche, Symbole & Layout", "Personalización de interfaz y diseño", "Personnalisation de l'interface", "Интерфейс, значки и макет"),
        ["İkon Stili"] = L("Icon Style", "Symbolstil", "Estilo de iconos", "Style d'icônes", "Стиль значков"),
        ["Adres Çubuğu Yerleşimi"] = L("Address Bar Alignment", "Adressleisten-Ausrichtung", "Alineación de barra de direcciones", "Alignement de la barre d'adresse", "Выравнивание адресной строки"),
        ["Sekme Genişliği"] = L("Tab Width", "Tab-Breite", "Ancho de pestaña", "Largeur des onglets", "Ширина вкладок"),
        ["Sekme Kapatma (×) Butonu"] = L("Tab Close (×) Button", "Tab-Schließen-Taste (×)", "Botón cerrar pestaña (×)", "Bouton fermer onglet (×)", "Кнопка закрытия вкладки (×)"),
        ["Sekme Kapatınca Geçiş Kuralı"] = L("On Tab Close Focus Behavior", "Verhalten beim Schließen von Tabs", "Al cerrar pestaña activar", "Comportement à la fermeture d'onglet", "Переход при закрытии вкладки"),
        ["Dikey Sekme Paneli Genişliği"] = L("Vertical Tabs Panel Width", "Breite der vertikalen Tabs", "Ancho de pestañas verticales", "Largeur des onglets verticaux", "Ширина вертикальных вкладок"),
        ["Sekme Önizleme Kartı (Hover Preview)"] = L("Tab Hover Preview Card", "Tab-Vorschaukarte", "Vista previa de pestaña", "Aperçu d'onglet au survol", "Предпросмотр вкладки"),
        ["Auto-Hide Üst Çubuk (Zen / Arc Modu)"] = L("Auto-Hide Top Bar (Zen / Arc Mode)", "Obere Leiste automatisch ausblenden", "Ocultar barra superior automáticamente", "Masquage auto de la barre supérieure", "Автоскрытие верхней панели"),
        ["Varsayılan Sayfa Yakınlaştırma"] = L("Default Page Zoom", "Standard-Seitenzoom", "Zoom predeterminado", "Zoom par défaut", "Масштаб страниц по умолчанию"),
        ["İnce Modern Kaydırma Çubuğu"] = L("Slim Modern Scrollbar", "Schlanke Scrollleiste", "Barra de desplazamiento delgada", "Barre de défilement fine", "Тонкая полоса прокрутки"),
        ["Seçili Metin Mini Araç Çubuğu"] = L("Selection Mini Toolbar", "Mini-Werkzeugleiste bei Auswahl", "Mini barra de selección", "Mini barre de sélection", "Мини-панель при выделении текста"),
        ["Otomatik Yüzen Video (Auto-PiP)"] = L("Auto Picture-in-Picture (Auto-PiP)", "Automatisches Bild-im-Bild (PiP)", "Picture-in-Picture automático", "Image dans l'image auto (PiP)", "Автоматический PiP для видео"),
        ["Hover Zoom (Görsel Büyüteç)"] = L("Hover Zoom (Image Magnifier)", "Hover-Zoom (Bildlupe)", "Zoom al pasar el cursor", "Zoom au survol des images", "Увеличение картинок при наведении"),
        ["Arayüz Yazı Boyutu"] = L("UI Font Size", "UI-Schriftgröße", "Tamaño de fuente de interfaz", "Taille de police de l'interface", "Размер шрифта интерфейса"),
        ["3D Yenilikler Slayt Sunumu"] = L("3D What's New Slide Deck", "3D-Neuigkeiten-Präsentation", "Presentación 3D de novedades", "Diaporama 3D des nouveautés", "3D-презентация новинок"),
        ["3D Yenilikleri Aç"] = L("Open 3D What's New", "3D-Neuigkeiten öffnen", "Abrir novedades 3D", "Ouvrir les nouveautés 3D", "Открыть новинки 3D"),
        ["3D Yenilikler Slaytını Aç"] = L("Open 3D What's New Slides", "3D-Neuigkeiten öffnen", "Abrir diapositivas 3D", "Ouvrir le diaporama 3D", "Открыть 3D-слайды"),
        ["Araç Çubuğu Düğme Görünürlüğü"] = L("Toolbar Button Visibility", "Symbolleisten-Schaltflächen", "Visibilidad de botones", "Visibilité des boutons", "Видимость кнопок панели"),
        ["Geri / İleri Düğmeleri"] = L("Back / Forward Buttons", "Zurück / Vorwärts", "Botones Atrás / Adelante", "Boutons Précédent / Suivant", "Кнопки Назад / Вперёд"),
        ["Yenile Düğmesi"] = L("Reload Button", "Neu laden", "Botón Recargar", "Bouton Actualiser", "Кнопка Обновить"),
        ["Yerleşik Çevirmen Düğmesi"] = L("Built-in Translator Button", "Übersetzer-Schaltfläche", "Botón de traductor", "Bouton de traduction", "Кнопка переводчика"),
        ["Yer İmi Yıldızı"] = L("Bookmark Star", "Lesezeichen-Stern", "Estrella de marcadores", "Étoile de favoris", "Звезда закладок"),
        ["Çalışma Alanı Seçici"] = L("Workspace Switcher", "Arbeitsbereich-Auswahl", "Selector de espacios", "Sélecteur d'espaces", "Переключатель рабочих областей"),
        ["Sekme Çubuğu Stili"] = L("Tab Strip Style", "Tab-Leisten-Stil", "Estilo de pestañas", "Style de barre d'onglets", "Стиль панели вкладок"),
        ["Arayüz Yoğunluğu"] = L("UI Density", "UI-Dichte", "Densidad de interfaz", "Densité de l'interface", "Плотность интерфейса"),
        ["Adres Çubuğu Yuvarlaklığı"] = L("Address Bar Corner Radius", "Adressleisten-Rundung", "Radio de barra de direcciones", "Arrondi de la barre d'adresse", "Скругление адресной строки"),
        ["Yazı Tipi Ailesi"] = L("Font Family", "Schriftart", "Familia tipográfica", "Police de caractères", "Шрифт"),
        ["Dikey Sekmeler (Brave Modu)"] = L("Vertical Tabs (Brave Mode)", "Vertikale Tabs", "Pestañas verticales", "Onglets verticaux", "Вертикальные вкладки"),
        ["Yer İmleri Çubuğunu Göster"] = L("Show Bookmarks Bar", "Lesezeichenleiste anzeigen", "Mostrar barra de marcadores", "Afficher la barre de favoris", "Показать панель закладок"),
        ["Sağ Kenar Çubuğu (Sidebar Rail)"] = L("Right Sidebar Rail", "Rechte Seitenleiste", "Barra lateral derecha", "Barre latérale droite", "Правая боковая панель"),
        ["Özel Yeni Sekme CSS'i"] = L("Custom New Tab CSS", "Benutzerdefiniertes CSS", "CSS personalizado", "CSS personnalisé", "Свой CSS новой вкладки"),
        ["Kendi Temanı Yarat & Zamanlanmış Gündüz/Gece Teması"] = L("Custom Theme & Scheduled Day/Night Theme", "Eigenes Design & Tag/Nacht-Zeitplan", "Tema propio y horario Día/Noche", "Thème perso et mode Jour/Nuit", "Своя тема и расписание День/Ночь"),
        ["Sekme Çubuğu, Yoğunluk, Köşe & Yazı Tipi"] = L("Tab Strip, Density, Corners & Font", "Tab-Leiste, Dichte, Ecken & Schrift", "Pestañas, densidad, bordes y fuente", "Onglets, densité, coins et police", "Вкладки, плотность, углы и шрифт"),
        ["Windows 11 Pencere Atmosferi & Marka"] = L("Windows 11 Window Atmosphere & Branding", "Windows 11 Atmosphäre & Marke", "Atmósfera Windows 11 y marca", "Atmosphère Windows 11 et marque", "Атмосфера Windows 11 и бренд"),
        ["Arayüz Ses Efektleri"] = L("UI Sound Effects", "UI-Soundeffekte", "Efectos de sonido", "Effets sonores", "Звуковые эффекты интерфейса"),
        ["Araç Çubuğu Buton Görünürlüğü"] = L("Toolbar Button Visibility", "Symbolleisten-Buttons", "Visibilidad de botones", "Visibilité des boutons", "Кнопки панели инструментов"),
        ["Sağ Tık Fare Hareketleri (Mouse Gestures)"] = L("Right-Click Mouse Gestures", "Mausgesten (Rechtsklick)", "Gestos de ratón", "Gestes de la souris", "Жесты мышью"),
        ["Görsel Klavye Kısayolu (Hotkey) Kaydedicisi"] = L("Visual Keyboard Shortcut Recorder", "Tastenkürzel-Rekorder", "Grabador de atajos de teclado", "Enregistreur de raccourcis", "Настройка горячих клавиш"),
        ["🌌 Aether Wallpaper Studio (Wallpaper Engine Mantığı)"] = L("Aether Wallpaper Studio", "Aether Wallpaper Studio", "Aether Wallpaper Studio", "Aether Wallpaper Studio", "Aether Wallpaper Studio"),
        ["Yerleşik Arka Plan Stilleri & İnce Ayarlar"] = L("Built-in Background Styles & Fine Tuning", "Hintergrundstile & Feineinstellung", "Estilos de fondo y ajustes", "Styles d'arrière-plan et réglages", "Стили фона и тонкая настройка"),
        ["Başlangıç Davranışı"] = L("Startup Behavior", "Startverhalten", "Comportamiento al iniciar", "Comportement au démarrage", "Поведение при запуске"),
        ["Varsayılan Arama Motoru"] = L("Default Search Engine", "Standard-Suchmaschine", "Buscador predeterminado", "Moteur de recherche par défaut", "Поисковая система по умолчанию"),
        ["Windows Varsayılan Tarayıcı"] = L("Windows Default Browser", "Windows-Standardbrowser", "Navegador predeterminado de Windows", "Navigateur par défaut Windows", "Браузер по умолчанию в Windows"),
        ["Koruma Kontrolleri"] = L("Protection Controls", "Schutzeinstellungen", "Controles de protección", "Contrôles de protection", "Настройки защиты"),
        ["Aktif Filtre Listeleri (Aç / Kapat & Güncelleme Durumu)"] = L("Active Filter Lists", "Aktive Filterlisten", "Listas de filtros activas", "Listes de filtres actives", "Активные списки фильтров"),
        ["İçerik Filtreleme (Brave Content Filtering & Özel Kurallar)"] = L("Content Filtering & Custom Rules", "Inhaltsfilterung & eigene Regeln", "Filtrado de contenido y reglas", "Filtrage de contenu et règles", "Фильтрация контента и правила"),
        ["Kalkanın Kapatıldığı Siteler (İstisna Listesi)"] = L("Shields Whitelist (Disabled Sites)", "Schutz-Ausnahmen", "Sitios excluidos del escudo", "Sites exclus des boucliers", "Исключения щитов"),
        ["Tarayıcı Kilidi (Tam Ekran • Ctrl+Shift+L)"] = L("Browser Lock (Full Screen • Ctrl+Shift+L)", "Browsersperre (Ctrl+Shift+L)", "Bloqueo del navegador (Ctrl+Shift+L)", "Verrouillage du navigateur (Ctrl+Shift+L)", "Блокировка браузера (Ctrl+Shift+L)"),
        ["Tarama Verileri"] = L("Browsing Data", "Browserdaten", "Datos de navegación", "Données de navigation", "Данные браузера"),
        ["Video & Altyazı Ayarları"] = L("Video & Subtitle Settings", "Video- & Untertiteleinstellungen", "Ajustes de video y subtítulos", "Paramètres vidéo et sous-titres", "Настройки видео и субтитров"),
        ["Manhwa / Manga CBZ & İndirme Klasörleri"] = L("Manhwa / Manga CBZ & Download Folders", "Manga CBZ & Download-Ordner", "Manga CBZ y carpetas de descarga", "Manga CBZ et dossiers", "Манга CBZ и папки загрузок"),
        ["Hızlı Profiller & Anlık Kontrol"] = L("Quick Presets & Live Control", "Schnellprofile & Steuerung", "Perfiles rápidos y control", "Profils rapides et contrôle", "Быстрые профили и контроль"),
        ["Zamanlayıcı & Canlı Sekme Limiti"] = L("Sleep Timer & Live Tab Limit", "Ruhezustand-Timer & Tab-Limit", "Temporizador y límite de pestañas", "Minuteur et limite d'onglets", "Таймер сна и лимит вкладок"),
        ["Akıllı Uyku Koruma Kuralları"] = L("Smart Tab Sleep Protection Rules", "Schutzregeln für Ruhezustand", "Reglas de protección contra suspensión", "Règles de protection de veille", "Правила защиты от спящего режима"),

        // Atmosphere, New Tab, Startup, Shields, Media, Performance, Changelog
        ["Atmosfer, Ses Efektleri & Esnek Düzen"] = L("Atmosphere, Sound Effects & Flexible Layout", "Atmosphäre, Soundeffekte & Layout", "Atmósfera, sonido y diseño", "Atmosphère, sons et disposition", "Атмосфера, звуки и макет"),
        ["Yeni Sekme & Web Panelleri"] = L("New Tab & Web Panels", "Neuer Tab & Web-Panels", "Nueva pestaña y paneles web", "Nouvel onglet et panneaux web", "Новая вкладка и веб-панели"),
        ["Başlangıç, Arama Motoru & Kısayollar"] = L("Startup, Search Engine & Shortcuts", "Start, Suchmaschine & Kürzel", "Inicio, buscador y atajos", "Démarrage, recherche et raccourcis", "Запуск, поиск и сочетания"),
        ["Gizlilik, Güvenlik & Aether Kalkanları"] = L("Privacy, Security & Aether Shields", "Datenschutz, Sicherheit & Schutz", "Privacidad, seguridad y escudos", "Confidentialité, sécurité et boucliers", "Приватность, безопасность и щиты"),
        ["Medya Merkezi & İndirme Ayarları"] = L("Media Center & Download Settings", "Medien-Center & Downloads", "Centro de medios y descargas", "Centre médias et téléchargements", "Центр медиа и загрузки"),
        ["Performans, Uyku Modu, GPU & Oyun"] = L("Performance, Tab Sleep, GPU & Gaming", "Leistung, Ruhezustand, GPU & Gaming", "Rendimiento, suspensión, GPU y juegos", "Performance, veille, GPU et jeux", "Производительность, сон, GPU и игры"),
        ["Sürüm Geçmişi & Güncelleme Günlüğü"] = L("Version History & Update Log", "Versionsverlauf & Updates", "Historial de versiones y actualizaciones", "Historique des versions et mises à jour", "История версий и обновления"),
        ["Eko Modu, Ekran Kartı & Oyun Algılama"] = L("Eco Mode, GPU & Auto Game Mode", "Öko-Modus, GPU & Spielerkennung", "Modo Eco, GPU y juegos", "Mode Éco, GPU et jeux", "Эко-режим, GPU и игры"),
        ["Ekran Kartı Tercihi (GPU)"] = L("GPU Preference", "GPU-Präferenz", "Preferencia de GPU", "Préférence GPU", "Выбор видеокарты (GPU)"),
        ["Eko Modu (Düşük RAM & GPU)"] = L("Eco Mode (Low RAM & GPU)", "Öko-Modus (Wenig RAM & GPU)", "Modo Eco (Bajo RAM y GPU)", "Mode Éco (Faible RAM et GPU)", "Эко-режим (Меньше RAM и GPU)"),
        ["Arka Plan Sekmelerini Dondur (TrySuspend)"] = L("Freeze Background Tabs (TrySuspend)", "Hintergrund-Tabs einfrieren", "Congelar pestañas en segundo plano", "Geler les onglets en arrière-plan", "Замораживать фоновые вкладки"),
        ["Pencere Küçültülünce Bellek & GPU Boşalt"] = L("Trim RAM & GPU on Minimize", "RAM & GPU beim Minimieren freigeben", "Liberar RAM y GPU al minimizar", "Libérer RAM et GPU en réduisant", "Освобождать RAM и GPU при сворачивании"),
        ["Otomatik Oyun Algılama (Auto Game Mode)"] = L("Auto Game Detection (Auto Game Mode)", "Automatische Spielerkennung", "Detección automática de juegos", "Détection auto des jeux", "Автоопределение игр"),
        ["Asla Uyutulmayacak Siteler (Beyaz Liste)"] = L("Never-Sleep Sites (Whitelist)", "Nie einschlafende Seiten", "Sitios que nunca se suspenden", "Sites jamais mis en veille", "Сайты без спящего режима"),
        ["GitHub Otomatik Güncelleme & Veri Yönetimi"] = L("GitHub Auto-Updater & Data Management", "GitHub Auto-Updater & Daten", "Actualizador de GitHub y datos", "Mise à jour GitHub et données", "Автообновление GitHub и данные"),
        ["GitHub Güncelleme Deposu (Auto-Updater)"] = L("GitHub Update Repository (Auto-Updater)", "GitHub Update-Repository", "Repositorio de actualizaciones GitHub", "Dépôt de mise à jour GitHub", "Репозиторий обновлений GitHub"),
        ["Kaydet & Kontrol Et"] = L("Save & Check Now", "Speichern & prüfen", "Guardar y comprobar", "Enregistrer et vérifier", "Сохранить и проверить"),
        ["Profil Yedekleme & Geri Yükleme (.aetherbackup)"] = L("Profile Backup & Restore (.aetherbackup)", "Profil sichern & wiederherstellen", "Copia y restauración de perfil", "Sauvegarde et restauration du profil", "Резервная копия профиля (.aetherbackup)"),
        ["Yedekle"] = L("Backup", "Sichern", "Respaldar", "Sauvegarder", "Создать копию"),
        ["Geri Yükle"] = L("Restore", "Wiederherstellen", "Restaurar", "Restaurer", "Восстановить"),
        ["Chrome / Edge / Brave Yer İmlerini İçe Aktar"] = L("Import Chrome / Edge / Brave Bookmarks", "Chrome / Edge / Brave Lesezeichen importieren", "Importar marcadores de Chrome / Edge / Brave", "Importer favoris Chrome / Edge / Brave", "Импорт закладок Chrome / Edge / Brave"),
        ["Yer İmlerini İçe Aktar"] = L("Import Bookmarks", "Lesezeichen importieren", "Importar marcadores", "Importer les favoris", "Импортировать закладки"),
        ["Küçük Yamalar & Hotfix Günlüğü (Patch Takibi)"] = L("Minor Patches & Hotfix Log", "Kleine Patches & Hotfixes", "Parches menores y correcciones", "Correctifs mineurs", "Журнал мелких патчей"),
        ["Sıradaki Planlanan Güncellemeler (Yol Haritası)"] = L("Upcoming Planned Updates (Roadmap)", "Geplante Updates (Roadmap)", "Próximas actualizaciones", "Mises à jour prévues", "Планируемые обновления"),
        ["Açılışta Arka Plan Sekmelerini Uyku Modunda Başlat"] = L("Start Background Tabs Sleeping on Launch", "Hintergrund-Tabs im Ruhezustand starten", "Iniciar pestañas en suspensión", "Démarrer les onglets en veille", "Запускать фоновые вкладки в спящем режиме"),
        ["Ses / Müzik Çalan Sekmeleri Asla Uyutma"] = L("Never Sleep Tabs Playing Audio", "Tabs mit Ton nie schlafen legen", "No suspender pestañas con audio", "Ne jamais endormir les onglets audio", "Не усыплять вкладки со звуком"),
        ["Sabitlenmiş (Pinned) Sekmeleri Koru"] = L("Protect Pinned Tabs", "Angeheftete Tabs schützen", "Proteger pestañas fijadas", "Protéger les onglets épinglés", "Защищать закреплённые вкладки"),
        ["Aktif Çalışma Alanını Koru"] = L("Protect Active Workspace", "Aktiven Arbeitsbereich schützen", "Proteger espacio de trabajo activo", "Protéger l'espace de travail actif", "Защищать активную рабочую область"),
        ["Uyuyan Sekmeleri Soluk + 💤 Göster"] = L("Fade Sleeping Tabs + 💤 Badge", "Schlafende Tabs verblassen", "Atenuar pestañas suspendidas", "Estomper les onglets en veille", "Затемнять спящие вкладки"),
        ["İndirme Lokasyonları"] = L("Download Locations", "Download-Speicherorte", "Ubicaciones de descarga", "Emplacements de téléchargement", "Папки загрузок"),
        ["Her İndirmeden Önce Konum Sor"] = L("Ask Where to Save Each File Before Downloading", "Vor jedem Download Speicherort fragen", "Preguntar dónde guardar cada archivo", "Demander où enregistrer chaque fichier", "Спрашивать место сохранения перед загрузкой"),
        ["Genel İndirme Klasörü"] = L("General Downloads Folder", "Allgemeiner Download-Ordner", "Carpeta general de descargas", "Dossier général de téléchargements", "Общая папка загрузок"),
        ["Video Klasörü"] = L("Videos Folder", "Video-Ordner", "Carpeta de vídeos", "Dossier Vidéos", "Папка видео"),
        ["Müzik Klasörü"] = L("Music Folder", "Musik-Ordner", "Carpeta de música", "Dossier Musique", "Папка музыки"),
        ["Manhwa / Manga Klasörü"] = L("Manhwa / Manga Folder", "Manhwa / Manga-Ordner", "Carpeta de Manhwa / Manga", "Dossier Manhwa / Manga", "Папка Манхва / Манга"),
        ["E-Kitap Klasörü"] = L("E-Books Folder", "E-Book-Ordner", "Carpeta de libros electrónicos", "Dossier E-Books", "Папка электронных книг"),
        ["Varsayılan Klasörlere Sıfırla"] = L("Reset to Default Folders", "Standardordner wiederherstellen", "Restablecer carpetas predeterminadas", "Réinitialiser les dossiers par défaut", "Сбросить папки по умолчанию"),
        ["Değiştir..."] = L("Change...", "Ändern...", "Cambiar...", "Modifier...", "Изменить..."),
        ["Aç"] = L("Open", "Öffnen", "Abrir", "Ouvrir", "Открыть"),
        ["Varsayılana Sıfırla"] = L("Reset to Default", "Zurücksetzen", "Restablecer", "Réinitialiser", "Сбросить"),
        ["Kenar Çubuğu (Sidebar Rail)"] = L("Sidebar Rail", "Seitenleiste", "Barra lateral", "Barre latérale", "Боковая панель"),
        ["Kenar Çubuğu Konumu"] = L("Sidebar Position", "Position der Seitenleiste", "Posición de la barra lateral", "Position de la barre latérale", "Положение боковой панели"),
        ["Giriş Yapıldığında Şifre Kaydetmeyi Sor"] = L("Offer to Save Passwords on Login", "Speichern von Passwörtern beim Anmelden anbieten", "Ofrecer guardar contraseñas al iniciar sesión", "Proposer d'enregistrer les mots de passe", "Предлагать сохранять пароли при входе"),
        ["Sağ"] = L("Right", "Rechts", "Derecha", "Droite", "Справа"),
        ["Sol"] = L("Left", "Links", "Izquierda", "Gauche", "Слева"),
        ["Üst"] = L("Top", "Oben", "Arriba", "Haut", "Сверху"),
        ["Alt"] = L("Bottom", "Unten", "Abajo", "Bas", "Снизу"),
        ["Medya Merkezi"] = L("Media Center", "Medien-Center", "Centro de Medios", "Centre Médias", "Медиацентр"),
        ["◈ Akış"] = L("◈ Streams", "◈ Streams", "◈ Flujos", "◈ Flux", "◈ Потоки"),
        ["▶ Video"] = L("▶ Video", "▶ Video", "▶ Vídeo", "▶ Vidéo", "▶ Видео"),
        ["♪ Müzik"] = L("♪ Music", "♪ Musik", "♪ Música", "♪ Musique", "♪ Музыка"),
        ["▤ Kitap"] = L("▤ Books", "▤ Bücher", "▤ Libros", "▤ Livres", "▤ Книги"),
        ["↓ İndir"] = L("↓ Downloads", "↓ Downloads", "↓ Descargas", "↓ Téléch.", "↓ Загрузки"),
        ["Aether Çevirmen"] = L("Aether Translator", "Aether Übersetzer", "Traductor Aether", "Traducteur Aether", "Переводчик Aether"),
        ["Sayfayı Çevir"] = L("Translate Page", "Seite übersetzen", "Traducir página", "Traduire la page", "Перевести страницу"),
        ["↩ Orijinal"] = L("↩ Original", "↩ Original", "↩ Original", "↩ Original", "↩ Оригинал"),
        ["Hızlı Metin & Seçim Çevirisi"] = L("Quick Text & Selection Translator", "Schnellübersetzung", "Traducción rápida de texto", "Traduction rapide", "Быстрый перевод текста"),
        ["Çevir"] = L("Translate", "Übersetzen", "Traducir", "Traduire", "Перевести"),
        ["⇄ Takas"] = L("⇄ Swap", "⇄ Tauschen", "⇄ Intercambiar", "⇄ Inverser", "⇄ Поменять"),
        ["Kopyala"] = L("Copy", "Kopieren", "Copiar", "Copier", "Копировать"),
        ["Temizle"] = L("Clear", "Leeren", "Limpiar", "Effacer", "Очистить"),
        ["Kaydet"] = L("Save", "Speichern", "Guardar", "Enregistrer", "Сохранить"),
        ["Şifre Kasasına Kaydet?"] = L("Save to Password Vault?", "Im Passwort-Tresor speichern?", "¿Guardar en el almacén?", "Enregistrer dans le coffre ?", "Сохранить в хранилище паролей?"),
        ["Kasaya Kaydet"] = L("Save to Vault", "Im Tresor speichern", "Guardar", "Enregistrer", "Сохранить"),
        ["Şimdi Değil"] = L("Not Now", "Nicht jetzt", "Ahora no", "Pas maintenant", "Не сейчас"),
        ["Sorma"] = L("Never", "Nie", "Nunca", "Jamais", "Никогда"),
        ["Video Klasörünü Aç"] = L("Open Videos Folder", "Video-Ordner öffnen", "Abrir carpeta de vídeos", "Ouvrir le dossier Vidéos", "Открыть папку видео"),
        ["Müzik Klasörünü Aç"] = L("Open Music Folder", "Musik-Ordner öffnen", "Abrir carpeta de música", "Ouvrir le dossier Musique", "Открыть папку музыки"),
        ["Tümü"] = L("All", "Alle", "Todo", "Tout", "Все"),
        ["Video"] = L("Video", "Video", "Vídeo", "Vidéo", "Видео"),
        ["Müzik"] = L("Music", "Musik", "Música", "Musique", "Музыка"),
        ["Kitap"] = L("Books", "Bücher", "Libros", "Livres", "Книги"),
        ["Altyazı"] = L("Subtitles", "Untertitel", "Subtítulos", "Sous-titres", "Субтитры"),
        ["E-Kitap"] = L("E-Book", "E-Book", "E-Book", "E-Book", "Книга"),
        ["Sınırsız"] = L("Unlimited", "Unbegrenzt", "Ilimitado", "Illimité", "Безлимит"),
        ["Kapalı"] = L("Off", "Aus", "Desactivado", "Désactivé", "Выкл"),
        ["Açık"] = L("On", "Ein", "Activado", "Activé", "Вкл"),
    };
}
