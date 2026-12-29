using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Aether Pulse Setup")]
[assembly: AssemblyDescription("Aether Pulse v1.3.13 Installer")]
[assembly: AssemblyCompany("Aether")]
[assembly: AssemblyProduct("Aether Pulse")]
[assembly: AssemblyVersion("1.3.13.0")]
[assembly: AssemblyFileVersion("1.3.13.0")]

namespace AetherPlayerSetup
{
    static class Program
    {
        const string AppName = "Aether Pulse";
        const string AppVersion = "1.3.13";
        const string ExeName = "AetherPlayer.exe";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AetherPlayer";

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args != null && args.Length > 0 && string.Equals(args[0], "/uninstall", StringComparison.OrdinalIgnoreCase))
            {
                RunUninstall();
                return;
            }
            Application.Run(new SetupForm());
        }

        static void RunUninstall()
        {
            var res = MessageBox.Show("Aether Pulse kaldirilsin mi?", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (res != DialogResult.Yes) return;
            try
            {
                foreach (var p in Process.GetProcessesByName("AetherPlayer")) { try { p.Kill(); p.WaitForExit(2000); } catch { } }
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherPlayer");
                string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
                if (File.Exists(desk)) File.Delete(desk);
                string start = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
                if (File.Exists(start)) File.Delete(start);
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
                if (Directory.Exists(dir))
                {
                    string cmd = "/c ping 127.0.0.1 -n 3 > nul & rd /s /q \"" + dir + "\"";
                    Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false });
                }
                MessageBox.Show("Aether Pulse kaldirildi.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show("Kaldirma hatasi: " + ex.Message, AppName); }
        }

        sealed class SetupForm : Form
        {
            ProgressBar _bar;
            Label _status;
            Button _installBtn;
            CheckBox _assocChk;

            public SetupForm()
            {
                Text = "Aether Pulse v" + AppVersion + " Kurulum";
                ClientSize = new Size(460, 250);
                StartPosition = FormStartPosition.CenterScreen;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                BackColor = Color.FromArgb(14, 14, 20);
                ForeColor = Color.FromArgb(241, 245, 249);
                Font = new Font("Segoe UI", 9.5f);

                var title = new Label { Text = "◈ Aether Pulse v" + AppVersion, Font = new Font("Segoe UI", 14f, FontStyle.Bold), ForeColor = Color.FromArgb(192, 132, 252), Location = new Point(22, 18), AutoSize = true };
                var desc = new Label { Text = "Aether Browser uyumlu yerel medya oynatıcı (LibVLC, 10-Bant EQ, Çift Altyazı, 4K HDR).", Location = new Point(22, 52), Size = new Size(416, 38), ForeColor = Color.FromArgb(160, 174, 192) };
                _assocChk = new CheckBox { Text = "Video & ses dosyalarına 'Aether Pulse ile Aç' menüsü ekle", Checked = true, Location = new Point(24, 98), AutoSize = true, ForeColor = Color.FromArgb(226, 232, 240) };
                _status = new Label { Text = "Kuruluma hazır (%LocalAppData%\\AetherPlayer)", Location = new Point(22, 132), Size = new Size(416, 22), ForeColor = Color.FromArgb(148, 163, 184) };
                _bar = new ProgressBar { Location = new Point(22, 160), Size = new Size(416, 14), Style = ProgressBarStyle.Continuous };
                _installBtn = new Button { Text = "Kur ve Başlat", Location = new Point(296, 194), Size = new Size(142, 34), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(139, 92, 246), ForeColor = Color.White, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Cursor = Cursors.Hand };
                _installBtn.FlatAppearance.BorderSize = 0;
                _installBtn.Click += delegate { StartInstall(); };

                Controls.AddRange(new Control[] { title, desc, _assocChk, _status, _bar, _installBtn });
            }

            void StartInstall()
            {
                _installBtn.Enabled = false;
                bool registerAssoc = _assocChk.Checked;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        SetProgress(10, "Açık Aether Pulse kapatılıyor...");
                        foreach (var p in Process.GetProcessesByName("AetherPlayer")) { try { p.Kill(); p.WaitForExit(2000); } catch { } }

                        string installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherPlayer");
                        Directory.CreateDirectory(installDir);

                        SetProgress(35, "Dosyalar çıkarılıyor (AetherPlayer.zip)...");
                        var asm = Assembly.GetExecutingAssembly();
                        using (var stream = asm.GetManifestResourceStream("AetherPlayer.zip"))
                        {
                            if (stream == null) throw new Exception("Kurulum paketi (AetherPlayer.zip) bulunamadı!");
                            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                            {
                                string fullRoot = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                                foreach (var entry in zip.Entries)
                                {
                                    string destPath = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
                                    if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                                        throw new InvalidDataException("Kurulum ZIP'i hedef klasörün dışına dosya çıkarmaya çalışıyor.");
                                    if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(destPath); continue; }
                                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                                    entry.ExtractToFile(destPath, true);
                                }
                            }
                        }

                        string exePath = Path.Combine(installDir, ExeName);
                        string uninstallerPath = Path.Combine(installDir, "AetherPlayerSetup.exe");
                        if (!string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Copy(Application.ExecutablePath, uninstallerPath, true); } catch { }
                        }

                        SetProgress(78, "Kısayollar ve dosya ilişkilendirmeleri oluşturuluyor...");
                        CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk"), exePath, installDir);
                        CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"), exePath, installDir);

                        if (registerAssoc)
                            RegisterFileAssociations(exePath);

                        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
                        {
                            if (k != null)
                            {
                                k.SetValue("DisplayName", AppName);
                                k.SetValue("DisplayVersion", AppVersion);
                                k.SetValue("Publisher", "Aether");
                                k.SetValue("DisplayIcon", exePath);
                                k.SetValue("InstallLocation", installDir);
                                k.SetValue("UninstallString", "\"" + uninstallerPath + "\" /uninstall");
                                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                            }
                        }

                        SetProgress(100, "Kurulum tamamlandı!");
                        BeginInvoke((Action)delegate
                        {
                            try { Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = installDir, UseShellExecute = true }); } catch { }
                            Close();
                        });
                    }
                    catch (Exception ex)
                    {
                        BeginInvoke((Action)delegate
                        {
                            _status.Text = "Hata: " + ex.Message;
                            _installBtn.Enabled = true;
                            MessageBox.Show(ex.Message, "Kurulum Hatası", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        });
                    }
                });
            }

            void SetProgress(int pct, string msg)
            {
                try { BeginInvoke((Action)delegate { _bar.Value = pct; _status.Text = msg; }); } catch { }
            }

            static void CreateShortcut(string lnkPath, string targetExe, string workDir)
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
                    sc.IconLocation = targetExe + ",0";
                    sc.Save();
                }
                catch { }
            }

            static void RegisterFileAssociations(string exePath)
            {
                string[] exts = new[] { ".mkv", ".mp4", ".webm", ".avi", ".mov", ".ts", ".m2ts", ".flv", ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a" };
                try
                {
                    using (var appKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\AetherPlayer.exe\shell\open\command"))
                    {
                        if (appKey != null) appKey.SetValue("", "\"" + exePath + "\" \"%1\"");
                    }
                    foreach (var ext in exts)
                    {
                        using (var owKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithList\AetherPlayer.exe"))
                        {
                            if (owKey != null) owKey.SetValue("", "");
                        }
                    }
                }
                catch { }
            }
        }
    }
}
