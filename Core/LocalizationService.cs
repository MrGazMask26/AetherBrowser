using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AetherV2.Core;

public sealed record LanguageOption(string Code, string NativeName, string WebViewLocale);

/// <summary>
/// Complete multi-language (i18n) service for Aether Browser.
/// Supports instant live switching across Turkish, English, German, Spanish, French, and Russian
/// across WPF chrome, context menus, dialogs, Settings, and New Tab.
/// </summary>
public static class LocalizationService
{
    public static readonly IReadOnlyList<LanguageOption> SupportedLanguages =
    [
        new("auto", "Otomatik / Auto (Windows)", ""),
        new("tr", "Türkçe", "tr-TR"),
        new("en", "English", "en-US"),
        new("de", "Deutsch", "de-DE"),
        new("es", "Español", "es-ES"),
        new("fr", "Français", "fr-FR"),
        new("ru", "Русский", "ru-RU"),
    ];

    public static string ResolveLanguageCode(string? setting)
    {
        var s = (setting ?? "auto").Trim().ToLowerInvariant();
        if (s == "auto")
        {
            var sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            return Dictionaries.ContainsKey(sys) ? sys : "en";
        }
        return Dictionaries.ContainsKey(s) ? s : "tr";
    }

    public static string CurrentCode => ResolveLanguageCode(App.Settings?.Data?.UiLanguage);

    public static string GetWebViewLocale()
    {
        var code = CurrentCode;
        var opt = SupportedLanguages.FirstOrDefault(x => x.Code == code);
        return !string.IsNullOrEmpty(opt?.WebViewLocale) ? opt.WebViewLocale : "en-US";
    }

    public static string T(string key)
    {
        var code = CurrentCode;
        if (Dictionaries.TryGetValue(code, out var dict) && dict.TryGetValue(key, out var val))
            return val;
        if (Dictionaries["en"].TryGetValue(key, out var enVal))
            return enVal;
        if (Dictionaries["tr"].TryGetValue(key, out var trVal))
            return trVal;
        return key;
    }

    /// <summary>
    /// Translates built-in Workspace / Mode / Container names for display without altering stored IDs.
    /// </summary>
    public static string TranslateBuiltInName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var key = name.Trim() switch
        {
            "Genel" => "ws.general",
            "İş" => "ws.work",
            "Medya" => "ws.media",
            "Oyun" => "ws.gaming",
            "Normal" => "mode.normal",
            "İş / Ofis" => "mode.work",
            "Eğlence / Oyun" => "mode.gaming",
            "Özelleştirilmiş" => "mode.custom",
            "Kişisel" => "cnt.personal",
            "Okul" => "cnt.school",
            "Alışveriş" => "cnt.shopping",
            _ => ""
        };
        return string.IsNullOrEmpty(key) ? name : T(key);
    }

    /// <summary>
    /// Translates any raw Turkish UI phrase (used for WPF visual tree & dynamic labels) into the active language.
    /// Stores the original Turkish string in Tag/attached storage so repeated switches between languages always work!
    /// </summary>
    public static string TranslateText(string? trText)
    {
        if (string.IsNullOrWhiteSpace(trText)) return trText ?? "";
        var code = CurrentCode;
        if (code == "tr") return trText;
        return SettingsTranslations.TranslatePhrase(trText, code);
    }

    private static readonly DependencyProperty OrigTextProp =
        DependencyProperty.RegisterAttached("OrigText", typeof(string), typeof(LocalizationService), new PropertyMetadata(null));
    private static readonly DependencyProperty OrigHeaderProp =
        DependencyProperty.RegisterAttached("OrigHeader", typeof(string), typeof(LocalizationService), new PropertyMetadata(null));
    private static readonly DependencyProperty OrigTipProp =
        DependencyProperty.RegisterAttached("OrigTip", typeof(string), typeof(LocalizationService), new PropertyMetadata(null));

    /// <summary>
    /// Walks a WPF visual/logical tree and translates all static TextBlocks, CheckBoxes, Buttons, TabItems, Headers, ToolTips, and ComboBoxItems
    /// while preserving their original Turkish string so switching languages repeatedly (TR -> EN -> DE -> TR) is 100% lossless!
    /// </summary>
    public static void LocalizeWpfTree(DependencyObject? root)
    {
        if (root == null) return;
        try
        {
            if (root is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
            {
                var orig = (string?)tb.GetValue(OrigTextProp);
                if (orig == null) { orig = tb.Text; tb.SetValue(OrigTextProp, orig); }
                tb.Text = TranslateText(orig);
            }
            else if (root is HeaderedContentControl hcc && hcc.Header is string hs && !string.IsNullOrWhiteSpace(hs))
            {
                var orig = (string?)hcc.GetValue(OrigHeaderProp);
                if (orig == null) { orig = hs; hcc.SetValue(OrigHeaderProp, orig); }
                hcc.Header = TranslateText(orig);
            }
            else if (root is ContentControl cc && cc.Content is string s && !string.IsNullOrWhiteSpace(s))
            {
                var orig = (string?)cc.GetValue(OrigTextProp);
                if (orig == null) { orig = s; cc.SetValue(OrigTextProp, orig); }
                cc.Content = TranslateText(orig);
            }

            if (root is FrameworkElement fe && fe.ToolTip is string tip && !string.IsNullOrWhiteSpace(tip))
            {
                var origTip = (string?)fe.GetValue(OrigTipProp);
                if (origTip == null) { origTip = tip; fe.SetValue(OrigTipProp, origTip); }
                fe.ToolTip = TranslateText(origTip);
            }

            if (root is ItemsControl ic)
            {
                foreach (var item in ic.Items)
                    if (item is DependencyObject dob) LocalizeWpfTree(dob);
            }

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
                LocalizeWpfTree(VisualTreeHelper.GetChild(root, i));
        }
        catch { }
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Dictionaries = new()
    {
        ["tr"] = new()
        {
            ["ws.general"] = "Genel",
            ["ws.work"] = "İş",
            ["ws.media"] = "Medya",
            ["ws.gaming"] = "Oyun",
            ["mode.normal"] = "Normal",
            ["mode.work"] = "İş / Ofis",
            ["mode.gaming"] = "Eğlence / Oyun",
            ["mode.custom"] = "Özelleştirilmiş",
            ["cnt.personal"] = "Kişisel",
            ["cnt.school"] = "Okul",
            ["cnt.shopping"] = "Alışveriş",
            ["tip.min"] = "Simge Durumuna Küçült",
            ["tip.max"] = "Ekranı Kapla / Geri Yükle",
            ["tip.close"] = "Kapat",
            ["tip.back"] = "Geri (Sağ tık: Geçmiş • Orta tık: Yeni sekmede)",
            ["tip.forward"] = "İleri (Sağ tık: Geçmiş • Orta tık: Yeni sekmede)",
            ["tip.reload"] = "Yenile (F5 • Orta tık: Sekmeyi çoğalt)",
            ["tip.home"] = "Hızlı Başlangıç (Orta tık: Yeni sekmede)",
            ["tip.security"] = "Site Bilgisi & Kalıcı Site Profili (Zoom • Ses • İzinler)",
            ["tip.reader"] = "Okuyucu Modu (F9)",
            ["tip.translate"] = "Yerleşik Sayfa & Metin Çevirmeni (Ctrl+Shift+Y)",
            ["tip.star"] = "Yer İmlerine Ekle / Çıkar (Ctrl+D)",
            ["tip.zoom"] = "Yakınlaştırmayı Sıfırla (Ctrl+0)",
            ["tip.shields"] = "Aether Kalkanları (Reklam & Pop-up Engelleyici)",
            ["tip.mediactrl"] = "Evrensel Medya & Yüzen Video (PiP)",
            ["tip.volume"] = "Sekme Ses Kontrolü & %300 Maximizer",
            ["tip.mediapanel"] = "Medya & İndirme Merkezi (Ctrl+Shift+M)",
            ["tip.sidebar"] = "Kenar Çubuğunu Aç / Kapat (Ctrl+Shift+E)",
            ["tip.settings"] = "Ayarlar & Temalar (Ctrl+,)",
            ["tip.addtab"] = "Yeni Sekme (Ctrl+T)",
            ["tip.tabsearch"] = "Sekme & Kapalı Sekme Ara (Ctrl+Shift+A)",
            ["btn.update"] = "Güncelle",
            ["btn.media"] = "Medya",
            ["btn.idm_download"] = "◈ Bu Videoyu İndir ▾",
            ["btn.install_ext"] = "+ Aether'a Kur",
            ["lbl.splitview"] = "◫ Bölünmüş Görünüm",
            ["lbl.private"] = "Aether — Gizli Pencere",
            ["menu.new_tab"] = "Yeni Sekme",
            ["menu.duplicate_tab"] = "Sekmeyi Çoğalt",
            ["menu.pin_tab"] = "Sekmeyi Sabitle",
            ["menu.unpin_tab"] = "Sabitlemeyi Kaldır",
            ["menu.mute_tab"] = "Sekmeyi Sessize Al",
            ["menu.unmute_tab"] = "Sekmenin Sesini Aç",
            ["menu.split_view"] = "Bölünmüş Ekranda Aç",
            ["menu.new_window"] = "Yeni Pencereye Taşı",
            ["menu.tab_group"] = "Sekme Grubu",
            ["menu.move_workspace"] = "Çalışma Alanına Taşı",
            ["menu.move_container"] = "Konteynere Taşı (İzole Hesap)",
            ["menu.move_default_profile"] = "Varsayılan Profile Taşı (Konteynersiz)",
            ["menu.manage_containers"] = "Konteynerleri Yönet...",
            ["menu.auto_reload"] = "Otomatik Yenile",
            ["menu.snooze_tab"] = "Sekmeyi Ertele",
            ["menu.sleep_tab"] = "Sekmeyi Uyut",
            ["menu.wake_tab"] = "Sekmeyi Uyandır",
            ["menu.site_tools"] = "Site ve Araçlar",
            ["menu.close_tab"] = "Sekmeyi Kapat",
            ["menu.close_others"] = "Diğer Sekmeleri Kapat",
            ["menu.close_right"] = "Sağdaki Sekmeleri Kapat",
            ["nt.search_placeholder"] = "Web'de ara veya adres yaz...",
            ["nt.greeting_default"] = "Hoş geldin",
            ["set.title"] = "Aether Ayarlar",
            ["set.search_placeholder"] = "Ayarlarda ara (örn: tema, reklam, dil, uyku)...",
            ["set.nav.appearance"] = "Görünüm & Dil",
            ["set.nav.atmosphere"] = "Atmosfer & Düzen",
            ["set.nav.newtab"] = "Yeni Sekme & Widget",
            ["set.nav.startup"] = "Başlangıç & Arama",
            ["set.nav.shields"] = "Kalkanlar & uBlock",
            ["set.nav.privacy"] = "Gizlilik, Şifre & Bulut",
            ["set.nav.media"] = "Medya & İndirme",
            ["set.nav.perf"] = "Performans & GPU",
            ["set.nav.changelog"] = "Hakkında & Güncelleme",
            ["set.lang.title"] = "Tarayıcı Dili (Language)",
            ["set.lang.desc"] = "Arayüz, menüler, ayarlar ve yeni sekme dilini anında değiştirir",
            ["toast.lang_changed"] = "Tarayıcı dili güncellendi: Türkçe",
        },
        ["en"] = new()
        {
            ["ws.general"] = "General",
            ["ws.work"] = "Work",
            ["ws.media"] = "Media",
            ["ws.gaming"] = "Gaming",
            ["mode.normal"] = "Normal",
            ["mode.work"] = "Work / Focus",
            ["mode.gaming"] = "Gaming / Fun",
            ["mode.custom"] = "Custom",
            ["cnt.personal"] = "Personal",
            ["cnt.school"] = "School",
            ["cnt.shopping"] = "Shopping",
            ["tip.min"] = "Minimize",
            ["tip.max"] = "Maximize / Restore",
            ["tip.close"] = "Close",
            ["tip.back"] = "Back (Right-click: History • Middle-click: New tab)",
            ["tip.forward"] = "Forward (Right-click: History • Middle-click: New tab)",
            ["tip.reload"] = "Reload (F5 • Middle-click: Duplicate tab)",
            ["tip.home"] = "Speed Dial (Middle-click: New tab)",
            ["tip.security"] = "Site Info & Persistent Site Profile (Zoom • Volume • Permissions)",
            ["tip.reader"] = "Reader Mode (F9)",
            ["tip.translate"] = "Built-in Page & Text Translator (Ctrl+Shift+Y)",
            ["tip.star"] = "Add / Remove Bookmark (Ctrl+D)",
            ["tip.zoom"] = "Reset Zoom (Ctrl+0)",
            ["tip.shields"] = "Aether Shields (Ad & Pop-up Blocker)",
            ["tip.mediactrl"] = "Universal Media & Picture-in-Picture (PiP)",
            ["tip.volume"] = "Tab Volume Control & 300% Booster",
            ["tip.mediapanel"] = "Media & Download Center (Ctrl+Shift+M)",
            ["tip.sidebar"] = "Toggle Sidebar (Ctrl+Shift+E)",
            ["tip.settings"] = "Settings & Themes (Ctrl+,)",
            ["tip.addtab"] = "New Tab (Ctrl+T)",
            ["tip.tabsearch"] = "Search Open & Closed Tabs (Ctrl+Shift+A)",
            ["btn.update"] = "Update",
            ["btn.media"] = "Media",
            ["btn.idm_download"] = "◈ Download Video ▾",
            ["btn.install_ext"] = "+ Add to Aether",
            ["lbl.splitview"] = "◫ Split View",
            ["lbl.private"] = "Aether — Private Window",
            ["menu.new_tab"] = "New Tab",
            ["menu.duplicate_tab"] = "Duplicate Tab",
            ["menu.pin_tab"] = "Pin Tab",
            ["menu.unpin_tab"] = "Unpin Tab",
            ["menu.mute_tab"] = "Mute Tab",
            ["menu.unmute_tab"] = "Unmute Tab",
            ["menu.split_view"] = "Open in Split View",
            ["menu.new_window"] = "Move to New Window",
            ["menu.tab_group"] = "Tab Group",
            ["menu.move_workspace"] = "Move to Workspace",
            ["menu.move_container"] = "Move to Container (Isolated Account)",
            ["menu.move_default_profile"] = "Move to Default Profile (No Container)",
            ["menu.manage_containers"] = "Manage Containers...",
            ["menu.auto_reload"] = "Auto Reload",
            ["menu.snooze_tab"] = "Snooze Tab",
            ["menu.sleep_tab"] = "Sleep Tab",
            ["menu.wake_tab"] = "Wake Tab",
            ["menu.site_tools"] = "Site & Tools",
            ["menu.close_tab"] = "Close Tab",
            ["menu.close_others"] = "Close Other Tabs",
            ["menu.close_right"] = "Close Tabs to the Right",
            ["nt.search_placeholder"] = "Search the web or enter address...",
            ["nt.greeting_default"] = "Welcome",
            ["set.title"] = "Aether Settings",
            ["set.search_placeholder"] = "Search settings (e.g. theme, shields, language, sleep)...",
            ["set.nav.appearance"] = "Appearance & Language",
            ["set.nav.atmosphere"] = "Atmosphere & Layout",
            ["set.nav.newtab"] = "New Tab & Widgets",
            ["set.nav.startup"] = "Startup & Search",
            ["set.nav.shields"] = "Shields & uBlock",
            ["set.nav.privacy"] = "Privacy, Vault & Cloud",
            ["set.nav.media"] = "Media & Downloads",
            ["set.nav.perf"] = "Performance & GPU",
            ["set.nav.changelog"] = "About & Updates",
            ["set.lang.title"] = "Browser Language (Dil)",
            ["set.lang.desc"] = "Instantly switches UI, menus, settings, and new tab language",
            ["toast.lang_changed"] = "Browser language updated: English",
        },
        ["de"] = new()
        {
            ["ws.general"] = "Allgemein",
            ["ws.work"] = "Arbeit",
            ["ws.media"] = "Medien",
            ["ws.gaming"] = "Gaming",
            ["mode.normal"] = "Normal",
            ["mode.work"] = "Arbeit / Fokus",
            ["mode.gaming"] = "Gaming / Spaß",
            ["mode.custom"] = "Benutzerdefiniert",
            ["cnt.personal"] = "Persönlich",
            ["cnt.school"] = "Schule",
            ["cnt.shopping"] = "Einkaufen",
            ["tip.min"] = "Minimieren",
            ["tip.max"] = "Maximieren / Wiederherstellen",
            ["tip.close"] = "Schließen",
            ["tip.back"] = "Zurück",
            ["tip.forward"] = "Vorwärts",
            ["tip.reload"] = "Neu laden (F5)",
            ["tip.home"] = "Startseite",
            ["tip.security"] = "Seiteninfo & Berechtigungen (Zoom • Ton • Rechte)",
            ["tip.reader"] = "Lesemodus (F9)",
            ["tip.translate"] = "Seiten- & Textübersetzer (Ctrl+Shift+Y)",
            ["tip.star"] = "Lesezeichen hinzufügen / entfernen (Ctrl+D)",
            ["tip.zoom"] = "Zoom zurücksetzen (Ctrl+0)",
            ["tip.shields"] = "Aether-Schutz (Werbe- & Tracker-Blocker)",
            ["tip.mediactrl"] = "Mediensteuerung & Bild-im-Bild (PiP)",
            ["tip.volume"] = "Tab-Lautstärke & 300% Booster",
            ["tip.mediapanel"] = "Medien- & Download-Center (Ctrl+Shift+M)",
            ["tip.sidebar"] = "Seitenleiste umschalten (Ctrl+Shift+E)",
            ["tip.settings"] = "Einstellungen & Designs (Ctrl+,)",
            ["tip.addtab"] = "Neuer Tab (Ctrl+T)",
            ["tip.tabsearch"] = "Tabs durchsuchen (Ctrl+Shift+A)",
            ["btn.update"] = "Aktualisieren",
            ["btn.media"] = "Medien",
            ["btn.idm_download"] = "◈ Video herunterladen ▾",
            ["btn.install_ext"] = "+ Zu Aether hinzufügen",
            ["lbl.splitview"] = "◫ Geteilte Ansicht",
            ["lbl.private"] = "Aether — Privates Fenster",
            ["menu.duplicate_tab"] = "Tab duplizieren",
            ["menu.pin_tab"] = "Tab anheften",
            ["menu.unpin_tab"] = "Tab lösen",
            ["menu.mute_tab"] = "Tab stummschalten",
            ["menu.unmute_tab"] = "Stummschaltung aufheben",
            ["menu.split_view"] = "In geteilter Ansicht öffnen",
            ["menu.new_window"] = "In neues Fenster verschieben",
            ["menu.tab_group"] = "Tab-Gruppe",
            ["menu.move_workspace"] = "In Arbeitsbereich verschieben",
            ["menu.move_container"] = "In Container verschieben",
            ["menu.move_default_profile"] = "In Standardprofil verschieben",
            ["menu.manage_containers"] = "Container verwalten...",
            ["menu.auto_reload"] = "Automatisch neu laden",
            ["menu.snooze_tab"] = "Tab zurückstellen",
            ["menu.sleep_tab"] = "Tab in Ruhezustand",
            ["menu.wake_tab"] = "Tab aufwecken",
            ["menu.site_tools"] = "Seite & Werkzeuge",
            ["menu.close_tab"] = "Tab schließen",
            ["menu.close_others"] = "Andere Tabs schließen",
            ["menu.close_right"] = "Tabs rechts schließen",
            ["nt.search_placeholder"] = "Im Web suchen oder Adresse eingeben...",
            ["nt.greeting_default"] = "Willkommen",
            ["set.title"] = "Aether Einstellungen",
            ["set.search_placeholder"] = "Einstellungen durchsuchen...",
            ["set.nav.appearance"] = "Aussehen & Sprache",
            ["set.nav.atmosphere"] = "Atmosphäre & Layout",
            ["set.nav.newtab"] = "Neuer Tab & Widgets",
            ["set.nav.startup"] = "Start & Suche",
            ["set.nav.shields"] = "Schutz & uBlock",
            ["set.nav.privacy"] = "Datenschutz & Cloud",
            ["set.nav.media"] = "Medien & Downloads",
            ["set.nav.perf"] = "Leistung & GPU",
            ["set.nav.changelog"] = "Info & Updates",
            ["set.lang.title"] = "Browser-Sprache (Language)",
            ["set.lang.desc"] = "Ändert sofort die Sprache von Oberfläche, Menüs und Einstellungen",
            ["toast.lang_changed"] = "Sprache aktualisiert: Deutsch",
        },
        ["es"] = new()
        {
            ["ws.general"] = "General",
            ["ws.work"] = "Trabajo",
            ["ws.media"] = "Medios",
            ["ws.gaming"] = "Juegos",
            ["mode.normal"] = "Normal",
            ["mode.work"] = "Trabajo / Enfoque",
            ["mode.gaming"] = "Juegos / Ocio",
            ["mode.custom"] = "Personalizado",
            ["cnt.personal"] = "Personal",
            ["cnt.school"] = "Escuela",
            ["cnt.shopping"] = "Compras",
            ["tip.min"] = "Minimizar",
            ["tip.max"] = "Maximizar / Restaurar",
            ["tip.close"] = "Cerrar",
            ["tip.back"] = "Atrás",
            ["tip.forward"] = "Adelante",
            ["tip.reload"] = "Recargar (F5)",
            ["tip.home"] = "Inicio",
            ["tip.security"] = "Información del sitio y permisos",
            ["tip.reader"] = "Modo Lectura (F9)",
            ["tip.translate"] = "Traductor integrado (Ctrl+Shift+Y)",
            ["tip.star"] = "Añadir / quitar marcador (Ctrl+D)",
            ["tip.zoom"] = "Restablecer zoom (Ctrl+0)",
            ["tip.shields"] = "Escudos Aether (Bloqueador de anuncios)",
            ["tip.mediactrl"] = "Control multimedia y PiP",
            ["tip.volume"] = "Volumen de pestaña y 300%",
            ["tip.mediapanel"] = "Centro de medios y descargas (Ctrl+Shift+M)",
            ["tip.sidebar"] = "Alternar barra lateral (Ctrl+Shift+E)",
            ["tip.settings"] = "Configuración y temas (Ctrl+,)",
            ["tip.addtab"] = "Nueva pestaña (Ctrl+T)",
            ["tip.tabsearch"] = "Buscar pestañas (Ctrl+Shift+A)",
            ["btn.update"] = "Actualizar",
            ["btn.media"] = "Medios",
            ["btn.idm_download"] = "◈ Descargar video ▾",
            ["btn.install_ext"] = "+ Añadir a Aether",
            ["lbl.splitview"] = "◫ Vista dividida",
            ["lbl.private"] = "Aether — Ventana privada",
            ["menu.duplicate_tab"] = "Duplicar pestaña",
            ["menu.pin_tab"] = "Fijar pestaña",
            ["menu.unpin_tab"] = "Desfijar pestaña",
            ["menu.mute_tab"] = "Silenciar pestaña",
            ["menu.unmute_tab"] = "Activar sonido",
            ["menu.split_view"] = "Abrir en vista dividida",
            ["menu.new_window"] = "Mover a nueva ventana",
            ["menu.tab_group"] = "Grupo de pestañas",
            ["menu.move_workspace"] = "Mover al espacio de trabajo",
            ["menu.move_container"] = "Mover al contenedor",
            ["menu.move_default_profile"] = "Mover al perfil predeterminado",
            ["menu.manage_containers"] = "Administrar contenedores...",
            ["menu.auto_reload"] = "Recarga automática",
            ["menu.snooze_tab"] = "Posponer pestaña",
            ["menu.sleep_tab"] = "Suspender pestaña",
            ["menu.wake_tab"] = "Reactivar pestaña",
            ["menu.site_tools"] = "Sitio y herramientas",
            ["menu.close_tab"] = "Cerrar pestaña",
            ["menu.close_others"] = "Cerrar otras pestañas",
            ["menu.close_right"] = "Cerrar pestañas a la derecha",
            ["nt.search_placeholder"] = "Buscar en la web o escribir dirección...",
            ["nt.greeting_default"] = "Bienvenido",
            ["set.title"] = "Configuración de Aether",
            ["set.search_placeholder"] = "Buscar en configuración...",
            ["set.nav.appearance"] = "Apariencia e Idioma",
            ["set.nav.atmosphere"] = "Atmósfera y Diseño",
            ["set.nav.newtab"] = "Nueva Pestaña y Widgets",
            ["set.nav.startup"] = "Inicio y Búsqueda",
            ["set.nav.shields"] = "Escudos y uBlock",
            ["set.nav.privacy"] = "Privacidad y Nube",
            ["set.nav.media"] = "Medios y Descargas",
            ["set.nav.perf"] = "Rendimiento y GPU",
            ["set.nav.changelog"] = "Acerca y Actualizaciones",
            ["set.lang.title"] = "Idioma del navegador (Language)",
            ["set.lang.desc"] = "Cambia al instante el idioma de la interfaz, menús y ajustes",
            ["toast.lang_changed"] = "Idioma actualizado: Español",
        },
        ["fr"] = new()
        {
            ["ws.general"] = "Général",
            ["ws.work"] = "Travail",
            ["ws.media"] = "Médias",
            ["ws.gaming"] = "Jeux",
            ["mode.normal"] = "Normal",
            ["mode.work"] = "Travail / Focus",
            ["mode.gaming"] = "Jeux / Loisirs",
            ["mode.custom"] = "Personnalisé",
            ["cnt.personal"] = "Personnel",
            ["cnt.school"] = "École",
            ["cnt.shopping"] = "Achats",
            ["tip.min"] = "Réduire",
            ["tip.max"] = "Agrandir / Restaurer",
            ["tip.close"] = "Fermer",
            ["tip.back"] = "Précédent",
            ["tip.forward"] = "Suivant",
            ["tip.reload"] = "Actualiser (F5)",
            ["tip.home"] = "Accueil",
            ["tip.security"] = "Infos du site et autorisations",
            ["tip.reader"] = "Mode Lecture (F9)",
            ["tip.translate"] = "Traducteur intégré (Ctrl+Shift+Y)",
            ["tip.star"] = "Ajouter / retirer favori (Ctrl+D)",
            ["tip.zoom"] = "Réinitialiser le zoom (Ctrl+0)",
            ["tip.shields"] = "Boucliers Aether (Bloqueur de pubs)",
            ["tip.mediactrl"] = "Contrôle média et PiP",
            ["tip.volume"] = "Volume de l'onglet et 300%",
            ["tip.mediapanel"] = "Centre médias et téléchargements (Ctrl+Shift+M)",
            ["tip.sidebar"] = "Afficher / masquer le panneau latéral (Ctrl+Shift+E)",
            ["tip.settings"] = "Paramètres et thèmes (Ctrl+,)",
            ["tip.addtab"] = "Nouvel onglet (Ctrl+T)",
            ["tip.tabsearch"] = "Rechercher des onglets (Ctrl+Shift+A)",
            ["btn.update"] = "Mettre à jour",
            ["btn.media"] = "Médias",
            ["btn.idm_download"] = "◈ Télécharger la vidéo ▾",
            ["btn.install_ext"] = "+ Ajouter à Aether",
            ["lbl.splitview"] = "◫ Vue partagée",
            ["lbl.private"] = "Aether — Fenêtre privée",
            ["menu.duplicate_tab"] = "Dupliquer l'onglet",
            ["menu.pin_tab"] = "Épingler l'onglet",
            ["menu.unpin_tab"] = "Détacher l'onglet",
            ["menu.mute_tab"] = "Couper le son",
            ["menu.unmute_tab"] = "Réactiver le son",
            ["menu.split_view"] = "Ouvrir en vue partagée",
            ["menu.new_window"] = "Déplacer vers une nouvelle fenêtre",
            ["menu.tab_group"] = "Groupe d'onglets",
            ["menu.move_workspace"] = "Déplacer vers l'espace de travail",
            ["menu.move_container"] = "Déplacer vers le conteneur",
            ["menu.move_default_profile"] = "Déplacer vers le profil par défaut",
            ["menu.manage_containers"] = "Gérer les conteneurs...",
            ["menu.auto_reload"] = "Actualisation auto",
            ["menu.snooze_tab"] = "Mettre en veille l'onglet",
            ["menu.sleep_tab"] = "Endormir l'onglet",
            ["menu.wake_tab"] = "Réveiller l'onglet",
            ["menu.site_tools"] = "Site et outils",
            ["menu.close_tab"] = "Fermer l'onglet",
            ["menu.close_others"] = "Fermer les autres onglets",
            ["menu.close_right"] = "Fermer les onglets à droite",
            ["nt.search_placeholder"] = "Rechercher sur le web ou saisir une adresse...",
            ["nt.greeting_default"] = "Bienvenue",
            ["set.title"] = "Paramètres Aether",
            ["set.search_placeholder"] = "Rechercher dans les paramètres...",
            ["set.nav.appearance"] = "Apparence et Langue",
            ["set.nav.atmosphere"] = "Atmosphère et Mise en page",
            ["set.nav.newtab"] = "Nouvel Onglet et Widgets",
            ["set.nav.startup"] = "Démarrage et Recherche",
            ["set.nav.shields"] = "Boucliers et uBlock",
            ["set.nav.privacy"] = "Confidentialité et Cloud",
            ["set.nav.media"] = "Médias et Téléchargements",
            ["set.nav.perf"] = "Performance et GPU",
            ["set.nav.changelog"] = "À propos et Mises à jour",
            ["set.lang.title"] = "Langue du navigateur (Language)",
            ["set.lang.desc"] = "Change instantanément la langue de l'interface, des menus et paramètres",
            ["toast.lang_changed"] = "Langue mise à jour : Français",
        },
        ["ru"] = new()
        {
            ["ws.general"] = "Общее",
            ["ws.work"] = "Работа",
            ["ws.media"] = "Медиа",
            ["ws.gaming"] = "Игры",
            ["mode.normal"] = "Обычный",
            ["mode.work"] = "Работа / Фокус",
            ["mode.gaming"] = "Игры / Отдых",
            ["mode.custom"] = "Свой режим",
            ["cnt.personal"] = "Личное",
            ["cnt.school"] = "Учёба",
            ["cnt.shopping"] = "Покупки",
            ["tip.min"] = "Свернуть",
            ["tip.max"] = "Развернуть / Восстановить",
            ["tip.close"] = "Закрыть",
            ["tip.back"] = "Назад",
            ["tip.forward"] = "Вперёд",
            ["tip.reload"] = "Обновить (F5)",
            ["tip.home"] = "Главная",
            ["tip.security"] = "Сведения о сайте и разрешения",
            ["tip.reader"] = "Режим чтения (F9)",
            ["tip.translate"] = "Встроенный переводчик (Ctrl+Shift+Y)",
            ["tip.star"] = "Добавить / удалить закладку (Ctrl+D)",
            ["tip.zoom"] = "Сбросить масштаб (Ctrl+0)",
            ["tip.shields"] = "Щиты Aether (Блокировщик рекламы)",
            ["tip.mediactrl"] = "Управление медиа и PiP",
            ["tip.volume"] = "Громкость вкладки и 300%",
            ["tip.mediapanel"] = "Центр медиа и загрузок (Ctrl+Shift+M)",
            ["tip.sidebar"] = "Боковая панель (Ctrl+Shift+E)",
            ["tip.settings"] = "Настройки и темы (Ctrl+,)",
            ["tip.addtab"] = "Новая вкладка (Ctrl+T)",
            ["tip.tabsearch"] = "Поиск вкладок (Ctrl+Shift+A)",
            ["btn.update"] = "Обновить",
            ["btn.media"] = "Медиа",
            ["btn.idm_download"] = "◈ Скачать видео ▾",
            ["btn.install_ext"] = "+ Установить в Aether",
            ["lbl.splitview"] = "◫ Разделённый экран",
            ["lbl.private"] = "Aether — Приватное окно",
            ["menu.duplicate_tab"] = "Дублировать вкладку",
            ["menu.pin_tab"] = "Закрепить вкладку",
            ["menu.unpin_tab"] = "Открепить вкладку",
            ["menu.mute_tab"] = "Отключить звук",
            ["menu.unmute_tab"] = "Включить звук",
            ["menu.split_view"] = "Открыть в разделённом экране",
            ["menu.new_window"] = "Переместить в новое окно",
            ["menu.tab_group"] = "Группа вкладок",
            ["menu.move_workspace"] = "Переместить в рабочую область",
            ["menu.move_container"] = "Переместить в контейнер",
            ["menu.move_default_profile"] = "Переместить в обычный профиль",
            ["menu.manage_containers"] = "Управление контейнерами...",
            ["menu.auto_reload"] = "Автообновление",
            ["menu.snooze_tab"] = "Отложить вкладку",
            ["menu.sleep_tab"] = "Усыпить вкладку",
            ["menu.wake_tab"] = "Разбудить вкладку",
            ["menu.site_tools"] = "Сайт и инструменты",
            ["menu.close_tab"] = "Закрыть вкладку",
            ["menu.close_others"] = "Закрыть другие вкладки",
            ["menu.close_right"] = "Закрыть вкладки справа",
            ["nt.search_placeholder"] = "Поиск в интернете или введите адрес...",
            ["nt.greeting_default"] = "Добро пожаловать",
            ["set.title"] = "Настройки Aether",
            ["set.search_placeholder"] = "Поиск по настройкам...",
            ["set.nav.appearance"] = "Внешний вид и язык",
            ["set.nav.atmosphere"] = "Атмосфера и макет",
            ["set.nav.newtab"] = "Новая вкладка и виджеты",
            ["set.nav.startup"] = "Запуск и поиск",
            ["set.nav.shields"] = "Щиты и uBlock",
            ["set.nav.privacy"] = "Приватность и облако",
            ["set.nav.media"] = "Медиа и загрузки",
            ["set.nav.perf"] = "Производительность и GPU",
            ["set.nav.changelog"] = "О программе и обновления",
            ["set.lang.title"] = "Язык браузера (Language)",
            ["set.lang.desc"] = "Мгновенно меняет язык интерфейса, меню и настроек",
            ["toast.lang_changed"] = "Язык обновлён: Русский",
        }
    };
}
