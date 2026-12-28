using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace AetherPlayer.Core;

public sealed record MonitorDescriptor(int Index, string Label, int Left, int Top, int Width, int Height, bool IsPrimary);

public static class Win11Dwm
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_DONOTROUND = 1;
    private const int DWMWCP_ROUND = 2;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    private const int GCLP_HBRBACKGROUND = -10;
    private const int BLACK_BRUSH = 4;
    private const uint WM_PAINT = 0x000F;
    private const uint WM_ERASEBKGND = 0x0014;
    private const uint WM_NCDESTROY = 0x0082;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const uint RDW_INVALIDATE = 0x0001;
    private const uint RDW_ERASE = 0x0004;
    private const uint RDW_ALLCHILDREN = 0x0080;
    private const uint RDW_UPDATENOW = 0x0100;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly UIntPtr SubclassId = new(0xAE7E0001);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public bool fErase;
        public RECT rcPaint;
        public bool fRestore;
        public bool fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);
    private delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData);

    // Keep static delegate alive for the lifetime of the process so native callbacks never get GC'd
    private static readonly SubclassProc BlackBgSubclassProc = OnChildSubclassMessage;
    private static readonly ConcurrentDictionary<IntPtr, byte> SubclassedHwnds = new();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
    private static extern IntPtr SetClassLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int fnObject);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

    [DllImport("gdi32.dll")]
    private static extern uint SetBkColor(IntPtr hdc, int color);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass, UIntPtr dwRefData);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    private static IntPtr OnChildSubclassMessage(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData)
    {
        if (uMsg == WM_ERASEBKGND)
        {
            if (wParam != IntPtr.Zero && GetClientRect(hWnd, out var rc))
            {
                FillRect(wParam, ref rc, GetStockObject(BLACK_BRUSH));
                return new IntPtr(1);
            }
        }
        else if (uMsg == WM_PAINT)
        {
            // LibVLCSharp.WPF's VideoView hosts a Win32 'Static' control whose default StaticWndProc
            // paints COLOR_3DFACE (#F0F0F0) via WM_CTLCOLORSTATIC on WM_PAINT! Override WM_PAINT to pure black.
            var hdc = BeginPaint(hWnd, out var ps);
            if (hdc != IntPtr.Zero)
            {
                FillRect(hdc, ref ps.rcPaint, GetStockObject(BLACK_BRUSH));
                EndPaint(hWnd, ref ps);
                return IntPtr.Zero;
            }
        }
        else if (uMsg == WM_NCDESTROY)
        {
            SubclassedHwnds.TryRemove(hWnd, out _);
            try { RemoveWindowSubclass(hWnd, BlackBgSubclassProc, SubclassId); } catch { }
        }
        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    public static IntPtr HandleCtlColorBlack(IntPtr hdc)
    {
        try { if (hdc != IntPtr.Zero) SetBkColor(hdc, 0x000000); } catch { }
        return GetStockObject(BLACK_BRUSH);
    }

    public const string PulseAppId = "Aether.MediaPlayer.v1";

    private const uint WM_SETICON = 0x0080;
    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x0010;
    private const int GCLP_HICON = -14;
    private const int GCLP_HICONSM = -34;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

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

    private static IntPtr _cachedBigIcon = IntPtr.Zero;
    private static IntPtr _cachedSmallIcon = IntPtr.Zero;

    private static void SetPropString(IPropertyStore store, PROPERTYKEY key, string value)
    {
        var pv = new PROPVARIANT { vt = 31 /* VT_LPWSTR */, ptr = Marshal.StringToCoTaskMemUni(value) };
        try { store.SetValue(ref key, ref pv); }
        finally { _ = PropVariantClear(ref pv); }
    }

    public static void SetAppId(string appId = PulseAppId)
    {
        try { _ = SetCurrentProcessExplicitAppUserModelID(appId); } catch { }
    }

    public static void ApplyWindowIconFromIco(Window window)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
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

            if (_cachedBigIcon == IntPtr.Zero)
            {
                _cachedBigIcon = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 48, 48, LR_LOADFROMFILE);
                if (_cachedBigIcon == IntPtr.Zero) _cachedBigIcon = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
            }
            if (_cachedSmallIcon == IntPtr.Zero)
                _cachedSmallIcon = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);

            if (_cachedBigIcon != IntPtr.Zero)
            {
                SendMessage(hwnd, WM_SETICON, (IntPtr)1, _cachedBigIcon);
                SetClassLongPtr(hwnd, GCLP_HICON, _cachedBigIcon);
            }
            if (_cachedSmallIcon != IntPtr.Zero)
            {
                SendMessage(hwnd, WM_SETICON, (IntPtr)0, _cachedSmallIcon);
                SendMessage(hwnd, WM_SETICON, (IntPtr)2, _cachedSmallIcon);
                SetClassLongPtr(hwnd, GCLP_HICONSM, _cachedSmallIcon);
            }
        }
        catch { }
    }

    public static void ApplyTaskbarPinProperties(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
            var iconRes = File.Exists(ico) ? $"{ico},0" : $"{exe},0";

            Guid iid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return;
            try
            {
                Guid gAppUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 5), PulseAppId);
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 2), $"\"{exe}\"");
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 4), "Aether Pulse");
                SetPropString(store, new PROPERTYKEY(gAppUserModel, 3), iconRes);
                store.Commit();
            }
            finally
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
        catch { }
    }

    public static void EnsureTaskbarAppRegistration()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

            const string appKey = @"Software\Classes\Applications\AetherPlayer.exe";
            using (var k = Registry.CurrentUser.CreateSubKey(appKey, true))
            {
                k?.SetValue("FriendlyAppName", "Aether Pulse", RegistryValueKind.String);
                k?.SetValue("AppUserModelID", PulseAppId, RegistryValueKind.String);
            }
            using (var k = Registry.CurrentUser.CreateSubKey($@"{appKey}\DefaultIcon", true))
                k?.SetValue("", $"{exe},0", RegistryValueKind.String);
            using (var k = Registry.CurrentUser.CreateSubKey($@"{appKey}\shell\open\command", true))
                k?.SetValue("", $"\"{exe}\" \"%1\"", RegistryValueKind.String);

            try
            {
                using var mui = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", true);
                if (mui != null)
                {
                    mui.SetValue($"{exe}.FriendlyAppName", "Aether Pulse", RegistryValueKind.String);
                    mui.SetValue($"{exe}.ApplicationCompany", "Aether", RegistryValueKind.String);
                }
            }
            catch { }

            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string[] links =
            [
                Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar", "Aether Pulse.lnk"),
                Path.Combine(roaming, "Microsoft", "Windows", "Start Menu", "Programs", "Aether Pulse.lnk"),
                Path.Combine(desktop, "Aether Pulse.lnk")
            ];
            Guid iid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
            Guid gAppUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
            foreach (var lnk in links)
            {
                if (!File.Exists(lnk)) continue;
                try
                {
                    if (SHGetPropertyStoreFromParsingName(lnk, IntPtr.Zero, 0x2, ref iid, out var store) == 0 && store != null)
                    {
                        try
                        {
                            SetPropString(store, new PROPERTYKEY(gAppUserModel, 5), PulseAppId);
                            store.Commit();
                        }
                        finally { try { Marshal.ReleaseComObject(store); } catch { } }
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    public static void ApplyDarkRounded(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            int round = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            SetClassLongPtr(hwnd, GCLP_HBRBACKGROUND, GetStockObject(BLACK_BRUSH));
        }
        catch { }
    }

    public static void SetRoundedCorners(Window window, bool rounded)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int pref = rounded ? DWMWCP_ROUND : DWMWCP_DONOTROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch { }
    }

    /// <summary>
    /// Replaces default Win32 COLOR_BTNFACE (#F0F0F0) background brush with pure BLACK_BRUSH (#000000)
    /// and subclasses WM_ERASEBKGND on the host window and every native child HWND (VideoView HwndHost + LibVLC D3D11 vout)
    /// so off-white corner/letterbox artifacts can never appear during fullscreen, maximize, resize, or HUD hide.
    /// </summary>
    public static void ForceBlackHwndTree(Window window)
    {
        try
        {
            var rootHwnd = new WindowInteropHelper(window).Handle;
            if (rootHwnd == IntPtr.Zero) return;

            IntPtr blackBrush = GetStockObject(BLACK_BRUSH);
            SetClassLongPtr(rootHwnd, GCLP_HBRBACKGROUND, blackBrush);
            uint rootTid = GetWindowThreadProcessId(rootHwnd, out _);

            EnumChildWindows(rootHwnd, (childHwnd, lParam) =>
            {
                try
                {
                    SetClassLongPtr(childHwnd, GCLP_HBRBACKGROUND, blackBrush);
                    if (GetWindowThreadProcessId(childHwnd, out uint _) == rootTid && !SubclassedHwnds.ContainsKey(childHwnd))
                    {
                        if (SetWindowSubclass(childHwnd, BlackBgSubclassProc, SubclassId, UIntPtr.Zero))
                            SubclassedHwnds.TryAdd(childHwnd, 1);
                    }
                }
                catch { }
                return true;
            }, IntPtr.Zero);

            RedrawWindow(rootHwnd, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW);
        }
        catch { }
    }

    /// <summary>
    /// Enumerates all connected physical displays for Multi-Monitor Fullscreen Picker.
    /// </summary>
    public static List<MonitorDescriptor> EnumerateMonitors()
    {
        var list = new List<MonitorDescriptor>();
        try
        {
            int idx = 0;
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(hMon, ref mi))
                {
                    idx++;
                    int w = mi.rcMonitor.Right - mi.rcMonitor.Left;
                    int h = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                    bool primary = (mi.dwFlags & 1) != 0;
                    string label = primary
                        ? $"Monitör {idx} ({w}×{h}) • Birincil"
                        : $"Monitör {idx} ({w}×{h})";
                    list.Add(new MonitorDescriptor(idx, label, mi.rcMonitor.Left, mi.rcMonitor.Top, w, h, primary));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return list;
    }

    /// <summary>
    /// Positions <paramref name="window"/> to the exact physical pixel rectangle of its host or selected monitor
    /// (zero 1px DPI rounding gaps on 100%/125%/150% displays) WITHOUT burying owned foreground overlay windows.
    /// </summary>
    public static void ApplyExactMonitorFullscreen(Window window, MonitorDescriptor? targetMonitor = null)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            if (targetMonitor != null)
            {
                // CRITICAL: Use SWP_NOZORDER (never HWND_TOP + SWP_NOOWNERZORDER!) so LibVLC's owned ForegroundWindow HUD
                // is NEVER buried underneath the VideoView HWND!
                SetWindowPos(hwnd, IntPtr.Zero, targetMonitor.Left, targetMonitor.Top, targetMonitor.Width, targetMonitor.Height,
                    SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
                ForceBlackHwndTree(window);
                return;
            }
            var hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi))
            {
                int w = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int h = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                SetWindowPos(hwnd, IntPtr.Zero, mi.rcMonitor.Left, mi.rcMonitor.Top, w, h,
                    SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
                ForceBlackHwndTree(window);
            }
        }
        catch { }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private const uint GW_HWNDPREV = 3;

    /// <summary>
    /// Guarantees the LibVLCSharp VideoView ForegroundWindow (HUD overlay) sits strictly above the owner MainWindow
    /// WITHOUT EVER popping over other applications or un-minimizing when Aether Pulse is minimized or in the background!
    /// </summary>
    public static void EnsureOverlayZOrder(Window owner, Window? overlayWin, params Window?[] toolWindows)
    {
        try
        {
            // NEVER touch Z-order or show overlay when MainWindow is minimized or hidden!
            if (!owner.IsVisible || owner.WindowState == WindowState.Minimized) return;

            var ownerHwnd = new WindowInteropHelper(owner).Handle;
            if (ownerHwnd == IntPtr.Zero) return;

            // Check if our process currently owns the foreground window (or window is Topmost/PiP)
            GetWindowThreadProcessId(ownerHwnd, out uint myPid);
            IntPtr activeFg = GetForegroundWindow();
            uint activePid = 0;
            if (activeFg != IntPtr.Zero) GetWindowThreadProcessId(activeFg, out activePid);
            bool ourAppIsForeground = (activePid == myPid) || owner.Topmost;

            if (overlayWin != null && !ReferenceEquals(overlayWin, owner))
            {
                var fgHwnd = new WindowInteropHelper(overlayWin).Handle;
                if (fgHwnd != IntPtr.Zero && GetWindowRect(ownerHwnd, out var rc))
                {
                    int w = Math.Max(1, rc.Right - rc.Left);
                    int h = Math.Max(1, rc.Bottom - rc.Top);

                    if (ourAppIsForeground)
                    {
                        // App is active in foreground: place overlay cleanly above owner
                        IntPtr insertAfter = GetWindow(ownerHwnd, GW_HWNDPREV);
                        if (insertAfter == fgHwnd)
                        {
                            // Already directly above owner — sync bounds only, zero Z-order churn
                            SetWindowPos(fgHwnd, IntPtr.Zero, rc.Left, rc.Top, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
                        }
                        else
                        {
                            // Place strictly above owner (and below any window that was above owner)
                            SetWindowPos(fgHwnd, insertAfter == IntPtr.Zero ? HWND_TOP : insertAfter,
                                rc.Left, rc.Top, w, h, SWP_NOACTIVATE);
                        }
                    }
                    else
                    {
                        // App is in the BACKGROUND behind another app (browser/game/etc.):
                        // NEVER use HWND_TOP or SWP_SHOWWINDOW — stay strictly behind the user's active app!
                        IntPtr aboveOwner = GetWindow(ownerHwnd, GW_HWNDPREV);
                        if (aboveOwner != fgHwnd && aboveOwner != IntPtr.Zero)
                        {
                            // Keep overlay tucked directly above ownerHwnd but STILL beneath whatever app is above ownerHwnd
                            SetWindowPos(fgHwnd, aboveOwner, rc.Left, rc.Top, w, h, SWP_NOACTIVATE);
                        }
                        else
                        {
                            SetWindowPos(fgHwnd, IntPtr.Zero, rc.Left, rc.Top, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
                        }
                    }
                }
            }

            // Re-assert any open tool windows above overlay ONLY when our app is in foreground!
            if (ourAppIsForeground)
            {
                foreach (var tw in toolWindows)
                {
                    if (tw == null || !tw.IsVisible) continue;
                    var twHwnd = new WindowInteropHelper(tw).Handle;
                    if (twHwnd != IntPtr.Zero)
                        SetWindowPos(twHwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }
            }
        }
        catch { }
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_NCLBUTTONDOWN = 0x00A1;

    /// <summary>
    /// Initiates native Win32 border/corner resize on the host Window from LibVLCSharp's ForegroundWindow grips.
    /// htDirection: 10=Left, 11=Right, 12=Top, 13=TopLeft, 14=TopRight, 15=Bottom, 16=BottomLeft, 17=BottomRight.
    /// </summary>
    public static void BeginNativeResize(Window window, int htDirection)
    {
        try
        {
            if (window.WindowState != WindowState.Normal) return;
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            ReleaseCapture();
            SendMessage(hwnd, WM_NCLBUTTONDOWN, new IntPtr(htDirection), IntPtr.Zero);
        }
        catch { }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);

    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    /// <summary>
    /// Prevents Windows from turning off the monitor or putting the PC to sleep during active media playback.
    /// Video mode keeps both display and system awake; audio-only mode keeps system awake while allowing display dim;
    /// pause/stop/close restores normal Windows power policy.
    /// </summary>
    public static void PreventSystemSleep(bool keepDisplayOn, bool keepSystemAwake)
    {
        try
        {
            uint flags = ES_CONTINUOUS;
            if (keepSystemAwake) flags |= ES_SYSTEM_REQUIRED;
            if (keepDisplayOn) flags |= ES_DISPLAY_REQUIRED;
            SetThreadExecutionState(flags);
        }
        catch { }
    }

    /// <summary>
    /// Clamps a saved window rectangle onto the current virtual desktop so unplugging a monitor never strands the player off-screen.
    /// </summary>
    public static Rect ClampBoundsToVirtualScreen(Rect bounds)
    {
        double vsLeft = SystemParameters.VirtualScreenLeft;
        double vsTop = SystemParameters.VirtualScreenTop;
        double vsRight = vsLeft + SystemParameters.VirtualScreenWidth;
        double vsBottom = vsTop + SystemParameters.VirtualScreenHeight;
        double w = Math.Clamp(bounds.Width, 520, Math.Max(520, SystemParameters.VirtualScreenWidth));
        double h = Math.Clamp(bounds.Height, 340, Math.Max(340, SystemParameters.VirtualScreenHeight));
        double l = Math.Clamp(bounds.Left, vsLeft, Math.Max(vsLeft, vsRight - w));
        double t = Math.Clamp(bounds.Top, vsTop, Math.Max(vsTop, vsBottom - h));
        return new Rect(l, t, w, h);
    }

    public static Point GetCursorScreenPos()
    {
        try
        {
            if (GetCursorPos(out var pt)) return new Point(pt.X, pt.Y);
        }
        catch { }
        return new Point(0, 0);
    }

    /// <summary>
    /// Returns true if the physical screen cursor is currently inside <paramref name="window"/>'s bounding rectangle.
    /// </summary>
    public static bool IsCursorInsideWindow(Window? window)
    {
        if (window == null || !window.IsVisible) return false;
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return false;
            if (GetCursorPos(out var pt) && GetWindowRect(hwnd, out var rc))
                return pt.X >= rc.Left && pt.X <= rc.Right && pt.Y >= rc.Top && pt.Y <= rc.Bottom;
        }
        catch { }
        return false;
    }

    public static bool HandleBlackEraseBkgnd(IntPtr hwnd, IntPtr hdc)
    {
        try
        {
            if (hdc != IntPtr.Zero && GetClientRect(hwnd, out var rc))
            {
                FillRect(hdc, ref rc, GetStockObject(BLACK_BRUSH));
                return true;
            }
        }
        catch { }
        return false;
    }

    public static void RefreshWindowFrame(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | 0x0001 | 0x0002); // SWP_NOSIZE | SWP_NOMOVE
            ForceBlackHwndTree(window);
        }
        catch { }
    }

    /// <summary>
    /// Returns the exact full bounds (including taskbar area) of the monitor hosting <paramref name="window"/>,
    /// converted to WPF device-independent pixels (DIPs) for glitch-free multi-monitor DPI fullscreen.
    /// </summary>
    public static Rect GetMonitorBoundsDip(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi))
            {
                var dpi = VisualTreeHelper.GetDpi(window);
                double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                return new Rect(
                    mi.rcMonitor.Left / sx,
                    mi.rcMonitor.Top / sy,
                    (mi.rcMonitor.Right - mi.rcMonitor.Left) / sx,
                    (mi.rcMonitor.Bottom - mi.rcMonitor.Top) / sy);
            }
        }
        catch { }
        return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }

    /// <summary>
    /// Returns the taskbar-respecting work area of the monitor hosting <paramref name="window"/> in WPF DIPs.
    /// Used for pixel-clean Mini Player and Docked Sidebar Mode placement across single &amp; multi-monitor setups.
    /// </summary>
    public static Rect GetMonitorWorkAreaDip(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi))
            {
                var dpi = VisualTreeHelper.GetDpi(window);
                double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                return new Rect(
                    mi.rcWork.Left / sx,
                    mi.rcWork.Top / sy,
                    (mi.rcWork.Right - mi.rcWork.Left) / sx,
                    (mi.rcWork.Bottom - mi.rcWork.Top) / sy);
            }
        }
        catch { }
        return SystemParameters.WorkArea;
    }
}
