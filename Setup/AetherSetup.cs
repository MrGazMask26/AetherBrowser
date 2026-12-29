using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AetherBrowserSetup;

static class Program
{
    const string AppName = "Aether Browser";
    const string AppVersion = "2.38.1";
    const string BrowserUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AetherBrowser";
    const string PulseUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AetherPlayer";

    // Official Microsoft .NET 9 Windows Desktop Runtime x64 & Media Center tool URLs
    const string DotNet9DesktopUrl = "https://aka.ms/dotnet/9.0/windowsdesktop-runtime-win-x64.exe";
    const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    static readonly string[] FfmpegZipUrls =
    [
        "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip",
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
    ];

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length > 0 && args[0].Equals("/uninstall", StringComparison.OrdinalIgnoreCase))
        {
            Application.Run(new UninstallForm());
            return;
        }
        Application.Run(new SetupForm());
    }

    static void KillProcess(string name)
    {
        foreach (var p in Process.GetProcessesByName(name))
        {
            try { p.Kill(); p.WaitForExit(2000); } catch { }
        }
    }

    static void DeleteShortcutIfExists(string folder, string fileName)
    {
        try
        {
            var p = Path.Combine(folder, fileName);
            if (File.Exists(p)) File.Delete(p);
        }
        catch { }
    }

    static void UnregisterPulseFileAssociations()
    {
        string[] exts = [".mkv", ".mp4", ".webm", ".avi", ".mov", ".ts", ".m2ts", ".flv", ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a"];
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\AetherPlayer.exe", false); } catch { }
        foreach (var ext in exts)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{ext}\OpenWithList\AetherPlayer.exe", false); } catch { }
        }
    }

    static void ScheduleFolderDelete(params string[] folders)
    {
        var existing = folders.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (existing.Count == 0) return;
        var cmds = string.Join(" & ", existing.Select(d => $"rd /s /q \"{d}\""));
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 > nul & {cmds}")
            { CreateNoWindow = true, UseShellExecute = false });
        }
        catch { }
    }

    sealed class UninstallForm : Form
    {
        readonly CheckBox _browserChk;
        readonly CheckBox _pulseChk;
        readonly CheckBox _toolsChk;
        readonly CheckBox _userDataChk;
        readonly ProgressBar _bar;
        readonly Label _status;
        readonly Button _uninstallBtn;

        public UninstallForm()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            bool hasBrowser = Directory.Exists(Path.Combine(local, "AetherBrowser"));
            bool hasPulse = Directory.Exists(Path.Combine(local, "AetherPlayer"));
            bool hasTools = Directory.Exists(Path.Combine(local, "AetherV2", "tools"));
            bool hasProfile = Directory.Exists(Path.Combine(local, "AetherV2", "profile_data")) ||
                              Directory.Exists(Path.Combine(local, "AetherPlayer", "data"));

            Text = $"Aether Ekosistem v{AppVersion} — Kaldırma Sihirbazı";
            ClientSize = new Size(520, 360);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = Color.FromArgb(14, 16, 22);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI", 9.5f);

            var title = new Label
            {
                Text = "🗑 Aether Kaldırma Sihirbazı",
                Font = new Font("Segoe UI", 14.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(248, 113, 113),
                Location = new Point(24, 18),
                AutoSize = true
            };
            var desc = new Label
            {
                Text = "Kaldırmak istediğin bileşenleri seç. Kişisel profilini silmediğin sürece yer imlerin ve ayarların korunur:",
                Location = new Point(24, 52),
                Size = new Size(472, 36),
                ForeColor = Color.FromArgb(148, 163, 184)
            };

            _browserChk = new CheckBox
            {
                Text = hasBrowser
                    ? "Aether Browser & Folio (%LocalAppData%\\AetherBrowser + kısayollar)"
                    : "Aether Browser & Folio (Kurulu değil)",
                Checked = hasBrowser,
                Enabled = hasBrowser,
                Location = new Point(26, 98),
                AutoSize = true,
                ForeColor = hasBrowser ? Color.FromArgb(226, 232, 240) : Color.FromArgb(100, 116, 139)
            };
            _pulseChk = new CheckBox
            {
                Text = hasPulse
                    ? "Aether Pulse — Medya Oynatıcı (%LocalAppData%\\AetherPlayer + dosya ilişkilendirmeleri)"
                    : "Aether Pulse (Kurulu değil)",
                Checked = hasPulse,
                Enabled = hasPulse,
                Location = new Point(26, 128),
                AutoSize = true,
                ForeColor = hasPulse ? Color.FromArgb(226, 232, 240) : Color.FromArgb(100, 116, 139)
            };
            _toolsChk = new CheckBox
            {
                Text = hasTools
                    ? "Medya Merkezi Araçları — yt-dlp & FFmpeg (%LocalAppData%\\AetherV2\\tools)"
                    : "Medya Merkezi Araçları (Kurulu değil)",
                Checked = hasTools,
                Enabled = hasTools,
                Location = new Point(26, 158),
                AutoSize = true,
                ForeColor = hasTools ? Color.FromArgb(226, 232, 240) : Color.FromArgb(100, 116, 139)
            };
            _userDataChk = new CheckBox
            {
                Text = "Kişisel verileri, ayarları, yer imlerini ve geçmişi de kalıcı olarak sil",
                Checked = false,
                Enabled = hasProfile,
                Location = new Point(26, 192),
                AutoSize = true,
                ForeColor = Color.FromArgb(251, 191, 36)
            };

            _status = new Label
            {
                Text = "Kaldırmaya hazır.",
                Location = new Point(24, 236),
                Size = new Size(472, 24),
                ForeColor = Color.FromArgb(148, 163, 184)
            };
            _bar = new ProgressBar
            {
                Location = new Point(24, 266),
                Size = new Size(472, 14),
                Style = ProgressBarStyle.Continuous
            };

            var cancelBtn = new Button
            {
                Text = "İptal",
                Location = new Point(246, 298),
                Size = new Size(100, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 35, 48),
                ForeColor = Color.FromArgb(226, 232, 240),
                Cursor = Cursors.Hand
            };
            cancelBtn.FlatAppearance.BorderSize = 0;
            cancelBtn.Click += (_, _) => Close();

            _uninstallBtn = new Button
            {
                Text = "Seçilenleri Kaldır",
                Location = new Point(356, 298),
                Size = new Size(140, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(220, 38, 38),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _uninstallBtn.FlatAppearance.BorderSize = 0;
            _uninstallBtn.Click += async (_, _) => await RunUninstallAsync();

            Controls.AddRange([title, desc, _browserChk, _pulseChk, _toolsChk, _userDataChk, _status, _bar, cancelBtn, _uninstallBtn]);
        }

        async Task RunUninstallAsync()
        {
            bool rmBrowser = _browserChk.Checked;
            bool rmPulse = _pulseChk.Checked;
            bool rmTools = _toolsChk.Checked;
            bool rmUserData = _userDataChk.Checked;

            if (!rmBrowser && !rmPulse && !rmTools && !rmUserData)
            {
                MessageBox.Show("Kaldırmak için en az bir bileşen seçin.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (rmUserData)
            {
                var confirm = MessageBox.Show(
                    "Yer imlerin, ayarların, geçmişin ve profillerin kalıcı olarak silinecek. Devam edilsin mi?",
                    "Kişisel Verileri Sil", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) return;
            }

            _uninstallBtn.Enabled = false;
            try
            {
                await Task.Run(() =>
                {
                    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    var prog = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                    var deferredFolders = new List<string>();

                    SetProgress(15, "Açık Aether uygulamaları kapatılıyor...");
                    if (rmBrowser || rmUserData) KillProcess("Aether");
                    if (rmPulse || rmUserData) KillProcess("AetherPlayer");

                    if (rmBrowser)
                    {
                        SetProgress(35, "Aether Browser & Folio kaldırılıyor...");
                        foreach (var sc in new[] { "Aether Browser.lnk", "Aether Folio.lnk", "Aether Kaldır.lnk" })
                        {
                            DeleteShortcutIfExists(desk, sc);
                            DeleteShortcutIfExists(prog, sc);
                        }
                        try { Registry.CurrentUser.DeleteSubKeyTree(BrowserUninstallKey, false); } catch { }
                        deferredFolders.Add(Path.Combine(local, "AetherBrowser"));
                    }

                    if (rmPulse)
                    {
                        SetProgress(55, "Aether Pulse ve dosya ilişkilendirmeleri kaldırılıyor...");
                        DeleteShortcutIfExists(desk, "Aether Pulse.lnk");
                        DeleteShortcutIfExists(prog, "Aether Pulse.lnk");
                        UnregisterPulseFileAssociations();
                        try { Registry.CurrentUser.DeleteSubKeyTree(PulseUninstallKey, false); } catch { }
                        deferredFolders.Add(Path.Combine(local, "AetherPlayer"));
                    }

                    if (rmTools)
                    {
                        SetProgress(72, "Medya Merkezi araçları (yt-dlp & FFmpeg) siliniyor...");
                        var tDir = Path.Combine(local, "AetherV2", "tools");
                        try { if (Directory.Exists(tDir)) Directory.Delete(tDir, recursive: true); } catch { deferredFolders.Add(tDir); }
                    }

                    if (rmUserData)
                    {
                        SetProgress(88, "Kişisel profil ve kullanıcı verileri temizleniyor...");
                        var v2Dir = Path.Combine(local, "AetherV2");
                        try { if (Directory.Exists(v2Dir)) Directory.Delete(v2Dir, recursive: true); } catch { deferredFolders.Add(v2Dir); }
                    }

                    SetProgress(96, "Son temizlik zamanlanıyor...");
                    ScheduleFolderDelete(deferredFolders.ToArray());
                    SetProgress(100, "Kaldırma tamamlandı!");
                });

                MessageBox.Show("Seçilen Aether bileşenleri başarıyla kaldırıldı.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                _status.Text = "Hata: " + ex.Message;
                _uninstallBtn.Enabled = true;
                MessageBox.Show("Kaldırma hatası: " + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void SetProgress(int pct, string msg)
        {
            try { BeginInvoke(() => { _bar.Value = Math.Clamp(pct, 0, 100); _status.Text = msg; }); } catch { }
        }
    }

    static bool IsDotNet9DesktopInstalled()
    {
        try
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var dir = Path.Combine(pf, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            if (Directory.Exists(dir))
                return Directory.GetDirectories(dir, "9.*").Length > 0;
        }
        catch { }
        return false;
    }

    sealed class SetupForm : Form
    {
        readonly CheckBox _folioChk;
        readonly CheckBox _pulseChk;
        readonly CheckBox _ytDlpChk;
        readonly CheckBox _ffmpegChk;
        readonly CheckBox _dotnetChk;
        readonly CheckBox _cleanResetChk;
        readonly ProgressBar _bar;
        readonly Label _status;
        readonly Button _installBtn;

        public SetupForm()
        {
            bool hasDotNet9 = IsDotNet9DesktopInstalled();
            bool hasPulseZip = Assembly.GetExecutingAssembly().GetManifestResourceStream("AetherPulse.zip") != null;

            Text = $"Aether Ekosistem v{AppVersion} Kurulum";
            ClientSize = new Size(540, 446);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = Color.FromArgb(14, 16, 22);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI", 9.5f);

            var title = new Label
            {
                Text = $"◈ Aether Browser v{AppVersion}",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = Color.FromArgb(126, 154, 208),
                Location = new Point(24, 18),
                AutoSize = true
            };
            var desc = new Label
            {
                Text = "Temiz, sıfır kişisel verili kurulum. Kurulmasını istediğin her bileşeni ayrı ayrı seç:",
                Location = new Point(24, 52),
                Size = new Size(492, 34),
                ForeColor = Color.FromArgb(148, 163, 184)
            };

            var browserChk = new CheckBox
            {
                Text = "Aether Browser (Zorunlu — %LocalAppData%\\AetherBrowser)",
                Checked = true,
                Enabled = false,
                Location = new Point(26, 94),
                AutoSize = true,
                ForeColor = Color.FromArgb(203, 213, 225)
            };
            _folioChk = new CheckBox
            {
                Text = "Aether Folio — Kitap / Manga / PDF Okuyucu",
                Checked = false,
                Location = new Point(26, 124),
                AutoSize = true,
                ForeColor = Color.FromArgb(226, 232, 240)
            };
            _pulseChk = new CheckBox
            {
                Text = hasPulseZip
                    ? "Aether Pulse — Medya, Radyo & Podcast Oynatıcı (Paket Dahil)"
                    : "Aether Pulse — Medya, Radyo & Podcast Oynatıcı",
                Checked = false,
                Location = new Point(26, 154),
                AutoSize = true,
                ForeColor = Color.FromArgb(226, 232, 240)
            };
            _ytDlpChk = new CheckBox
            {
                Text = "yt-dlp — Medya Merkezi video / ses / playlist indirme motoru (~15 MB)",
                Checked = false,
                Location = new Point(26, 184),
                AutoSize = true,
                ForeColor = Color.FromArgb(226, 232, 240)
            };
            _ffmpegChk = new CheckBox
            {
                Text = "FFmpeg & FFprobe — Video birleştirme, MP3/FLAC çıkarma & dönüştürücü (~80 MB)",
                Checked = false,
                Location = new Point(26, 214),
                AutoSize = true,
                ForeColor = Color.FromArgb(226, 232, 240)
            };
            _dotnetChk = new CheckBox
            {
                Text = hasDotNet9
                    ? ".NET 9 Desktop Runtime (Sistemde zaten kurulu ✓)"
                    : ".NET 9 Desktop Runtime'ı indir ve kur (Çalışması için gerekli)",
                Checked = !hasDotNet9,
                Location = new Point(26, 244),
                AutoSize = true,
                ForeColor = hasDotNet9 ? Color.FromArgb(52, 211, 153) : Color.FromArgb(251, 191, 36)
            };
            _cleanResetChk = new CheckBox
            {
                Text = "Mevcut Aether tarayıcı ayarlarını sıfırla (Temiz fabrika başlangıcı)",
                Checked = false,
                Location = new Point(26, 278),
                AutoSize = true,
                ForeColor = Color.FromArgb(148, 163, 184)
            };

            _status = new Label
            {
                Text = "Kuruluma hazır. Yalnızca işaretlediğin bileşenler kurulacak.",
                Location = new Point(24, 324),
                Size = new Size(492, 24),
                ForeColor = Color.FromArgb(148, 163, 184)
            };
            _bar = new ProgressBar
            {
                Location = new Point(24, 354),
                Size = new Size(492, 14),
                Style = ProgressBarStyle.Continuous
            };
            _installBtn = new Button
            {
                Text = "Seçilenleri Kur",
                Location = new Point(366, 386),
                Size = new Size(150, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(91, 118, 168),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += async (_, _) => await RunInstallAsync();

            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            bool anyInstalled = Directory.Exists(Path.Combine(localApp, "AetherBrowser")) ||
                                Directory.Exists(Path.Combine(localApp, "AetherPlayer"));
            var uninstallBtn = new Button
            {
                Text = "🗑 Kaldır (Uninstall)...",
                Location = new Point(24, 386),
                Size = new Size(168, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(42, 24, 32),
                ForeColor = Color.FromArgb(248, 113, 113),
                Visible = anyInstalled,
                Cursor = Cursors.Hand
            };
            uninstallBtn.FlatAppearance.BorderSize = 0;
            uninstallBtn.Click += (_, _) =>
            {
                Hide();
                using var uf = new UninstallForm();
                uf.ShowDialog();
                Close();
            };

            Controls.AddRange([title, desc, browserChk, _folioChk, _pulseChk, _ytDlpChk, _ffmpegChk, _dotnetChk, _cleanResetChk, _status, _bar, uninstallBtn, _installBtn]);
        }

        async Task RunInstallAsync()
        {
            _installBtn.Enabled = false;
            bool installFolio = _folioChk.Checked;
            bool installPulse = _pulseChk.Checked;
            bool installYtDlp = _ytDlpChk.Checked;
            bool installFfmpeg = _ffmpegChk.Checked;
            bool installDotNet = _dotnetChk.Checked;
            bool cleanReset = _cleanResetChk.Checked;

            try
            {
                await Task.Run(async () =>
                {
                    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var browserDir = Path.Combine(local, "AetherBrowser");
                    var pulseDir = Path.Combine(local, "AetherPlayer");
                    var toolsDir = Path.Combine(local, "AetherV2", "tools");
                    var profileDir = Path.Combine(local, "AetherV2", "profile_data");

                    SetProgress(5, "Açık Aether uygulamaları kapatılıyor...");
                    KillProcess("Aether");
                    KillProcess("AetherPlayer");

                    // 1. .NET 9 Desktop Runtime (if selected & missing)
                    if (installDotNet && !IsDotNet9DesktopInstalled())
                    {
                        SetProgress(12, ".NET 9 Desktop Runtime indiriliyor...");
                        var tmpNet = Path.Combine(Path.GetTempPath(), "windowsdesktop-runtime-9-win-x64.exe");
                        await DownloadFileAsync(DotNet9DesktopUrl, tmpNet);
                        SetProgress(24, ".NET 9 Desktop Runtime kuruluyor (sessiz)...");
                        using var p = Process.Start(new ProcessStartInfo(tmpNet, "/install /quiet /norestart")
                        { UseShellExecute = true });
                        if (p != null) await p.WaitForExitAsync();
                        try { if (File.Exists(tmpNet)) File.Delete(tmpNet); } catch { }
                    }

                    // 2. Clean factory reset if requested
                    if (cleanReset)
                    {
                        SetProgress(28, "Eski tarayıcı ayarları sıfırlanıyor...");
                        foreach (var f in new[] { "settings.json", "newtab.html", "settings.html", "session.json" })
                        {
                            var fp = Path.Combine(profileDir, f);
                            try { if (File.Exists(fp)) File.Delete(fp); } catch { }
                        }
                    }

                    // 3. Extract Aether Browser (embedded AetherApp.zip)
                    SetProgress(35, "Aether Browser dosyaları çıkarılıyor...");
                    ExtractEmbeddedZip("AetherApp.zip", browserDir);

                    // Write components.json accurately
                    var compJson = $"{{\n  \"bookReader\": {(installFolio ? "true" : "false")},\n  \"mediaPlayer\": {(installPulse ? "true" : "false")}\n}}";
                    File.WriteAllText(Path.Combine(browserDir, "components.json"), compJson, Encoding.UTF8);

                    var browserExe = Path.Combine(browserDir, "Aether.exe");
                    var uninstallerExe = Path.Combine(browserDir, "AetherBrowserSetup.exe");
                    try
                    {
                        if (!string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(uninstallerExe), StringComparison.OrdinalIgnoreCase))
                            File.Copy(Application.ExecutablePath, uninstallerExe, true);
                    }
                    catch { }

                    // 4. Extract Aether Pulse (embedded AetherPulse.zip)
                    if (installPulse)
                    {
                        SetProgress(55, "Aether Pulse kuruluyor (LibVLC dahil)...");
                        ExtractEmbeddedZip("AetherPulse.zip", pulseDir);
                        var pulseExe = Path.Combine(pulseDir, "AetherPlayer.exe");
                        if (File.Exists(pulseExe))
                        {
                            CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Aether Pulse.lnk"), pulseExe, pulseDir, "");
                            CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Aether Pulse.lnk"), pulseExe, pulseDir, "");
                            RegisterPulseFileAssociations(pulseExe);
                            WriteUninstallReg(PulseUninstallKey, "Aether Pulse", "1.4.5", pulseExe, pulseDir, $"\"{uninstallerExe}\" /uninstall");
                        }
                    }

                    // 5. Optional Media Center Tools (each selected individually by user)
                    if (installYtDlp)
                    {
                        Directory.CreateDirectory(toolsDir);
                        var ytdlpTarget = Path.Combine(toolsDir, "yt-dlp.exe");
                        SetProgress(70, "yt-dlp indiriliyor...");
                        try { await DownloadFileAsync(YtDlpUrl, ytdlpTarget); } catch { }
                    }

                    if (installFfmpeg)
                    {
                        Directory.CreateDirectory(toolsDir);
                        var ffmpegTarget = Path.Combine(toolsDir, "ffmpeg.exe");
                        SetProgress(80, "FFmpeg & FFprobe indiriliyor (~80 MB)...");
                        var tmpZip = Path.Combine(toolsDir, "ffmpeg.zip.tmp");
                        foreach (var u in FfmpegZipUrls)
                        {
                            try
                            {
                                await DownloadFileAsync(u, tmpZip);
                                SetProgress(88, "FFmpeg & FFprobe çıkarılıyor...");
                                using (var zip = ZipFile.OpenRead(tmpZip))
                                {
                                    foreach (var entry in zip.Entries)
                                    {
                                        if (entry.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ||
                                            entry.Name.Equals("ffprobe.exe", StringComparison.OrdinalIgnoreCase))
                                            entry.ExtractToFile(Path.Combine(toolsDir, entry.Name.ToLowerInvariant()), true);
                                    }
                                }
                                try { File.Delete(tmpZip); } catch { }
                                if (File.Exists(ffmpegTarget)) break;
                            }
                            catch { try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { } }
                        }
                    }

                    // 6. Shortcuts & Uninstall Registry
                    SetProgress(95, "Kısayollar ve kayıt defteri ayarlanıyor...");
                    CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Aether Browser.lnk"), browserExe, browserDir, "");
                    CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Aether Browser.lnk"), browserExe, browserDir, "");
                    CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Aether Kaldır.lnk"), uninstallerExe, browserDir, "/uninstall");
                    if (installFolio)
                    {
                        var folioIco = Path.Combine(browserDir, "Assets", "folio_icon.ico");
                        CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Aether Folio.lnk"), browserExe, browserDir, "--reader", File.Exists(folioIco) ? folioIco : null);
                        CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Aether Folio.lnk"), browserExe, browserDir, "--reader", File.Exists(folioIco) ? folioIco : null);
                    }
                    WriteUninstallReg(BrowserUninstallKey, AppName, AppVersion, browserExe, browserDir, $"\"{uninstallerExe}\" /uninstall");

                    SetProgress(100, "Kurulum tamamlandı!");
                    BeginInvoke(() =>
                    {
                        try { Process.Start(new ProcessStartInfo(browserExe) { WorkingDirectory = browserDir, UseShellExecute = true }); } catch { }
                        Close();
                    });
                });
            }
            catch (Exception ex)
            {
                _status.Text = "Hata: " + ex.Message;
                _installBtn.Enabled = true;
                MessageBox.Show(ex.Message, "Kurulum Hatası", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void SetProgress(int pct, string msg)
        {
            try { BeginInvoke(() => { _bar.Value = Math.Clamp(pct, 0, 100); _status.Text = msg; }); } catch { }
        }

        static void ExtractEmbeddedZip(string resourceName, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
                ?? throw new InvalidDataException($"Gömülü kurulum paketi bulunamadı: {resourceName}");
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            string fullRoot = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var entry in zip.Entries)
            {
                string destPath = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
                if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(destPath); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                entry.ExtractToFile(destPath, overwrite: true);
            }
        }

        static async Task DownloadFileAsync(string url, string destPath)
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"AetherSetup/{AppVersion}");
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            await using var net = await resp.Content.ReadAsStreamAsync();
            await using var fs = File.Create(destPath);
            await net.CopyToAsync(fs);
        }

        static void WriteUninstallReg(string subKey, string name, string ver, string exe, string dir, string uninstallCmd)
        {
            using var k = Registry.CurrentUser.CreateSubKey(subKey);
            if (k == null) return;
            k.SetValue("DisplayName", name);
            k.SetValue("DisplayVersion", ver);
            k.SetValue("Publisher", "Aether");
            k.SetValue("DisplayIcon", exe);
            k.SetValue("InstallLocation", dir);
            k.SetValue("UninstallString", uninstallCmd);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        static void CreateShortcut(string lnkPath, string targetExe, string workDir, string args, string? iconPath = null)
        {
            try
            {
                Type? t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                dynamic? shell = Activator.CreateInstance(t);
                if (shell == null) return;
                var sc = shell.CreateShortcut(lnkPath);
                sc.TargetPath = targetExe;
                sc.WorkingDirectory = workDir;
                if (!string.IsNullOrWhiteSpace(args)) sc.Arguments = args;
                sc.IconLocation = !string.IsNullOrWhiteSpace(iconPath) ? iconPath : (targetExe + ",0");
                sc.Save();
            }
            catch { }
        }

        static void RegisterPulseFileAssociations(string exePath)
        {
            string[] exts = [".mkv", ".mp4", ".webm", ".avi", ".mov", ".ts", ".m2ts", ".flv", ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a"];
            try
            {
                using (var appKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\AetherPlayer.exe\shell\open\command"))
                    appKey?.SetValue("", $"\"{exePath}\" \"%1\"");
                foreach (var ext in exts)
                {
                    using var owKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithList\AetherPlayer.exe");
                    owKey?.SetValue("", "");
                }
            }
            catch { }
        }
    }
}
