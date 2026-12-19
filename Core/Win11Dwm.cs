using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace AetherV2.Core;

/// <summary>
/// Native Windows 11 DWM, Snap Layouts (HTMAXBUTTON + WM_NCLBUTTONUP), Rounded Corners,
/// Auto-Hide Taskbar Safe Maximize, and HKCU Default Browser Registration.
/// </summary>
public static class Win11Dwm
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_DONOTROUND = 1;
    private const int DWMWCP_ROUND = 2;

    private const int WM_NCHITTEST = 0x0084;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int WM_NCLBUTTONUP = 0x00A2;
    private const int WM_GETMINMAXINFO = 0x0024;
    private const int HTMAXBUTTON = 9;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    public static bool IsLeftMouseButtonDown() => (GetAsyncKeyState(0x01) & 0x8000) != 0;

    /// <summary>Applies native Windows 11 dark titlebar and rounded corners to any WPF Window.</summary>
    public static void ApplyDarkTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            int round = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }
        catch { }
    }

    /// <summary>
    /// Writes Windows 10/11 per-app GPU preference (HKCU\Software\Microsoft\DirectX\UserGpuPreferences)
    /// for both Aether.exe and Edge WebView2 (msedgewebview2.exe):
    /// "low_power" / "no_gpu" -> GpuPreference=1; (Power Saving / Integrated Intel Iris Xe),
    /// "auto" -> removes override (Windows default).
    /// </summary>
    public static void ApplyWindowsGpuPreference(string pref)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\DirectX\UserGpuPreferences");
            if (key == null) return;

            var targets = new List<string>();
            if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
                targets.Add(Environment.ProcessPath);

            try
            {
                var wvRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    "Microsoft", "EdgeWebView", "Application");
                if (Directory.Exists(wvRoot))
                {
                    foreach (var exe in Directory.EnumerateFiles(wvRoot, "msedgewebview2.exe", SearchOption.AllDirectories))
                        targets.Add(exe);
                }
            }
            catch { }

            bool useLowPower = pref is "low_power" or "no_gpu";
            foreach (var exe in targets.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (useLowPower)
                    key.SetValue(exe, "GpuPreference=1;", Microsoft.Win32.RegistryValueKind.String);
                else
                    key.DeleteValue(exe, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    public static bool IsWindowForeground(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            return hwnd != IntPtr.Zero && GetForegroundWindow() == hwnd;
        }
        catch { return false; }
    }

    public static Point GetCursorScreenPixels()
    {
        return GetCursorPos(out var pt) ? new Point(pt.X, pt.Y) : new Point(0, 0);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    public static void SetAppUserModelId(string appId)
    {
        try { SetCurrentProcessExplicitAppUserModelID(appId); } catch { }
    }

    public static void ApplyWin11Frame(Window window, bool maximized, string? backdropMode = null, string? accentBorderHex = null)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int dark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            int corner = maximized ? DWMWCP_DONOTROUND : DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            int border = maximized ? unchecked((int)0xFFFFFFFE) : (0x48 << 16) | (0x36 << 8) | 0x32;
            if (!maximized && !string.IsNullOrWhiteSpace(accentBorderHex))
            {
                try
                {
                    var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(accentBorderHex);
                    border = (c.B << 16) | (c.G << 8) | c.R;
                }
                catch { }
            }
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));

            // Windows 11 22H2+ native backdrop: 1=None, 2=Mica, 3=Acrylic, 4=MicaAlt
            int backdrop = (backdropMode ?? "none").ToLowerInvariant() switch
            {
                "mica" => 2,
                "acrylic" => 3,
                "mica_alt" => 4,
                _ => 1
            };
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
        catch { }
    }

    /// <summary>
    /// Hooks WndProc to enable:
    /// 1) Real Windows 11 Snap Layouts on Maximize hover (HTMAXBUTTON) + working click (WM_NCLBUTTONUP)
    /// 2) Auto-hide Windows taskbar compatibility (1px bottom clearance when maximized)
    /// </summary>
    public static void AttachNativeWindowHooks(Window window, Func<Point, bool> isPointOverMaximizeButton, Action onToggleMaximize, Func<bool>? isFullscreen = null)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        if (source == null) return;

        bool inHitTest = false;
        source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WM_NCHITTEST)
            {
                if (inHitTest) return IntPtr.Zero;
                inHitTest = true;
                try
                {
                    int x = unchecked((short)(long)lParam);
                    int y = unchecked((short)((long)lParam >> 16));
                    if (isPointOverMaximizeButton(new Point(x, y)))
                    {
                        handled = true;
                        return new IntPtr(HTMAXBUTTON);
                    }
                }
                catch { }
                finally { inHitTest = false; }
            }
            else if (msg == WM_NCLBUTTONDOWN && wParam.ToInt32() == HTMAXBUTTON)
            {
                handled = true;
                return IntPtr.Zero;
            }
            else if (msg == WM_NCLBUTTONUP && wParam.ToInt32() == HTMAXBUTTON)
            {
                handled = true;
                window.Dispatcher.BeginInvoke(onToggleMaximize);
                return IntPtr.Zero;
            }
            else if (msg == WM_GETMINMAXINFO)
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                IntPtr monitor = MonitorFromWindow(hwnd, 2);
                if (monitor != IntPtr.Zero)
                {
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(monitor, ref mi))
                    {
                        var work = mi.rcWork;
                        var mon = mi.rcMonitor;
                        bool fs = isFullscreen?.Invoke() == true;
                        if (fs)
                        {
                            // True borderless fullscreen: cover the entire monitor (including taskbar) with 0px gap!
                            mmi.ptMaxPosition.X = 0;
                            mmi.ptMaxPosition.Y = 0;
                            mmi.ptMaxSize.X = Math.Abs(mon.Right - mon.Left);
                            mmi.ptMaxSize.Y = Math.Abs(mon.Bottom - mon.Top);
                        }
                        else
                        {
                            bool autoHideTaskbar = (work.Left == mon.Left && work.Top == mon.Top &&
                                                    work.Right == mon.Right && work.Bottom == mon.Bottom);
                            mmi.ptMaxPosition.X = Math.Abs(work.Left - mon.Left);
                            mmi.ptMaxPosition.Y = Math.Abs(work.Top - mon.Top);
                            mmi.ptMaxSize.X = Math.Abs(work.Right - work.Left);
                            mmi.ptMaxSize.Y = Math.Abs(work.Bottom - work.Top) - (autoHideTaskbar ? 1 : 0);
                        }
                        mmi.ptMinTrackSize.X = 760;
                        mmi.ptMinTrackSize.Y = 500;
                        Marshal.StructureToPtr(mmi, lParam, true);
                        handled = true;
                    }
                }
            }
            return IntPtr.Zero;
        });
    }

    public static (bool Ok, string Message) RegisterAsDefaultBrowser(string exePath, string iconPath)
    {
        try
        {
            const string baseClient = @"Software\Clients\StartMenuInternet\AetherV2";
            const string progId = "AetherV2HTML";
            string cmd = $"\"{exePath}\"";

            static void SetVal(string path, string name, string value)
            {
                using var k = Registry.CurrentUser.CreateSubKey(path, true);
                k?.SetValue(name, value, RegistryValueKind.String);
            }

            SetVal(baseClient, "", "Aether");
            SetVal($@"{baseClient}\DefaultIcon", "", $"{iconPath},0");
            SetVal($@"{baseClient}\shell\open\command", "", cmd);

            string cap = $@"{baseClient}\Capabilities";
            SetVal(cap, "ApplicationName", "Aether");
            SetVal(cap, "ApplicationDescription", "Aether v2 — Native Windows 11 Web Browser");
            SetVal(cap, "ApplicationIcon", $"{iconPath},0");
            SetVal($@"{cap}\URLAssociations", "http", progId);
            SetVal($@"{cap}\URLAssociations", "https", progId);
            SetVal($@"{cap}\FileAssociations", ".htm", progId);
            SetVal($@"{cap}\FileAssociations", ".html", progId);
            SetVal($@"{cap}\FileAssociations", ".pdf", progId);

            SetVal(@"Software\RegisteredApplications", "Aether", cap);

            string cls = $@"Software\Classes\{progId}";
            SetVal(cls, "", "Aether Web Document");
            SetVal(cls, "AppUserModelID", "Aether.Browser.2");
            SetVal($@"{cls}\DefaultIcon", "", $"{iconPath},0");
            SetVal($@"{cls}\shell\open\command", "", $"{cmd} \"%1\"");

            return (true, "Aether v2, Windows Varsayılan Uygulamalar listesine kaydedildi.");
        }
        catch (Exception ex)
        {
            return (false, $"Windows kaydı başarısız: {ex.Message}");
        }
    }
}
