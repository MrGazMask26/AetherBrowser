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
    public static bool IsCtrlKeyDown() => (GetAsyncKeyState(0x11) & 0x8000) != 0;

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

    public const string AppId = "Aether.Browser.2";
    public const string FolioAppId = "Aether.Folio.2";

    private const uint WM_SETICON = 0x0080;
    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x0010;
    private const int GCLP_HICON = -14;
    private const int GCLP_HICONSM = -34;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
    private static extern IntPtr SetClassLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    private static readonly Dictionary<string, (IntPtr Big, IntPtr Small)> CachedHIcons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Stamps crisp native Win32 ICON_BIG (48px) and ICON_SMALL (16px) via WM_SETICON directly from a .ico file
    /// and sets WPF Window.Icon using BitmapCacheOption.OnLoad so the .ico file is never locked and no window
    /// ever falls back to the generic Windows white-page taskbar icon.
    /// </summary>
    public static void ApplyWindowIconFromIco(Window window, string? icoPath = null)
    {
        try
        {
            var path = icoPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                var hybrid = Path.Combine(AppContext.BaseDirectory, "Assets", "aether_browser.ico");
                path = File.Exists(hybrid) ? hybrid : Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
            }
            if (!File.Exists(path)) return;

            if (window.Icon == null)
            {
                try
                {
                    using var fs = File.OpenRead(path);
                    var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(
                        fs,
                        System.Windows.Media.Imaging.BitmapCreateOptions.None,
                        System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    var best = dec.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
                    if (best != null)
                    {
                        best.Freeze();
                        window.Icon = best;
                    }
                }
                catch { }
            }

            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            if (!CachedHIcons.TryGetValue(path, out var pair))
            {
                IntPtr big = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 48, 48, LR_LOADFROMFILE);
                if (big == IntPtr.Zero) big = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
                IntPtr small = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
                pair = (big, small);
                if (big != IntPtr.Zero || small != IntPtr.Zero)
                    CachedHIcons[path] = pair;
            }
            if (pair.Big != IntPtr.Zero)
            {
                SendMessage(hwnd, WM_SETICON, (IntPtr)1, pair.Big);
                SetClassLongPtr(hwnd, GCLP_HICON, pair.Big);
            }
            if (pair.Small != IntPtr.Zero)
            {
                SendMessage(hwnd, WM_SETICON, (IntPtr)0, pair.Small);
                SendMessage(hwnd, WM_SETICON, (IntPtr)2, pair.Small);
                SetClassLongPtr(hwnd, GCLP_HICONSM, pair.Small);
            }
        }
        catch { }
    }

    public static void SetAppUserModelId(string appId)
    {
        try { SetCurrentProcessExplicitAppUserModelID(appId); } catch { }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
        public PROPERTYKEY(Guid g, uint p) { fmtid = g; pid = p; }
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr ptr;
        [FieldOffset(16)] public ulong padding;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint cProps);
        int GetAt(uint iProp, out PROPERTYKEY pkey);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        int Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string pszPath, IntPtr pbc, uint flags, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    private static void SetPropString(IPropertyStore store, PROPERTYKEY key, string value)
    {
        var pv = new PROPVARIANT { vt = 31 /* VT_LPWSTR */, ptr = Marshal.StringToCoTaskMemUni(value) };
        try { store.SetValue(ref key, ref pv); }
        finally { _ = PropVariantClear(ref pv); }
    }

    public static void StampShortcutAppUserModelId(string lnkPath, string appId = AppId)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return;
            Guid iid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
            const uint GPS_READWRITE = 0x2;
            if (SHGetPropertyStoreFromParsingName(lnkPath, IntPtr.Zero, GPS_READWRITE, ref iid, out var store) != 0 || store == null)
                return;
            try
            {
                Guid gAppUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 5), appId);
                store.Commit();
            }
            finally
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
        catch { }
    }

    /// <summary>
    /// Stamps System.AppUserModel.ID + RelaunchCommand/DisplayName/Icon on the HWND so Windows Taskbar
    /// "Pin to taskbar" pins cleanly with crisp icon, "Aether Browser" name, and zero duplicate icons.
    /// </summary>
    public static void ApplyTaskbarPinProperties(Window window, string appId = AppId, string? exePath = null, string displayName = "Aether Browser", string? relaunchArgs = null, string? iconResource = null)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            var exe = string.IsNullOrWhiteSpace(exePath) ? Environment.ProcessPath : exePath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            var cmd = string.IsNullOrWhiteSpace(relaunchArgs) ? $"\"{exe}\"" : $"\"{exe}\" {relaunchArgs}";
            var ico = string.IsNullOrWhiteSpace(iconResource) ? $"{exe},-32512" : iconResource;

            Guid iid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return;
            try
            {
                Guid gAppUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 5), appId);               // System.AppUserModel.ID
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 2), cmd);                 // System.AppUserModel.RelaunchCommand
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 4), displayName);         // System.AppUserModel.RelaunchDisplayNameResource
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 3), ico);                 // System.AppUserModel.RelaunchIconResource
                store.Commit();
            }
            finally
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
        catch { }
    }

    /// <summary>
    /// Registers Aether.exe under HKCU\Software\Classes\Applications\Aether.exe so Windows Shell
    /// recognizes its AppUserModelID, friendly name, and icon when pinned to the Taskbar.
    /// </summary>
    public static void EnsureTaskbarAppRegistration(string? exePath = null)
    {
        try
        {
            var exe = string.IsNullOrWhiteSpace(exePath) ? Environment.ProcessPath : exePath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

            const string appKey = @"Software\Classes\Applications\Aether.exe";
            using (var k = Registry.CurrentUser.CreateSubKey(appKey, true))
            {
                k?.SetValue("FriendlyAppName", "Aether Browser", RegistryValueKind.String);
                k?.SetValue("AppUserModelID", AppId, RegistryValueKind.String);
            }
            using (var k = Registry.CurrentUser.CreateSubKey($@"{appKey}\DefaultIcon", true))
                k?.SetValue("", $"{exe},0", RegistryValueKind.String);
            using (var k = Registry.CurrentUser.CreateSubKey($@"{appKey}\shell\open\command", true))
                k?.SetValue("", $"\"{exe}\" \"%1\"", RegistryValueKind.String);

            // Ensure Windows Shell MUI Cache reflects "Aether Browser" (not old "Aether")
            try
            {
                using var mui = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", true);
                if (mui != null)
                {
                    mui.SetValue($"{exe}.FriendlyAppName", "Aether Browser", RegistryValueKind.String);
                    mui.SetValue($"{exe}.ApplicationCompany", "Aether", RegistryValueKind.String);
                }
            }
            catch { }

            // Stamp System.AppUserModel.ID onto Start Menu, Desktop & Pinned TaskBar shortcuts so Windows 11 NEVER splits into 2 icons!
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string[] links =
            [
                Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar", "Aether Browser.lnk"),
                Path.Combine(roaming, "Microsoft", "Windows", "Start Menu", "Programs", "Aether Browser.lnk"),
                Path.Combine(desktop, "Aether Browser.lnk")
            ];
            foreach (var lnk in links)
                StampShortcutAppUserModelId(lnk, AppId);

            string[] folioLinks =
            [
                Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar", "Aether Folio.lnk"),
                Path.Combine(roaming, "Microsoft", "Windows", "Start Menu", "Programs", "Aether Folio.lnk"),
                Path.Combine(desktop, "Aether Folio.lnk")
            ];
            foreach (var lnk in folioLinks)
                StampShortcutAppUserModelId(lnk, FolioAppId);
        }
        catch { }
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
