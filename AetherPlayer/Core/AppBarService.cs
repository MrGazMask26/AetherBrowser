using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AetherPlayer.Core;

/// <summary>
/// Native Windows Desktop Application Toolbar (SHAppBarMessage) helper for WindowShade Mode.
/// Reserves the docked edge (Top / Bottom / Left / Right) in Windows' monitor work area so
/// maximized and normal windows never get their title bars or drag handles trapped under WindowShade.
/// Always restores the desktop work area cleanly on Unregister or ProcessExit.
/// </summary>
public static class AppBarService
{
    private const uint ABM_NEW = 0x00000000;
    private const uint ABM_REMOVE = 0x00000001;
    private const uint ABM_QUERYPOS = 0x00000002;
    private const uint ABM_SETPOS = 0x00000003;

    private const uint ABE_LEFT = 0;
    private const uint ABE_TOP = 1;
    private const uint ABE_RIGHT = 2;
    private const uint ABE_BOTTOM = 3;

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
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

    [DllImport("shell32.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    private static IntPtr _registeredHwnd = IntPtr.Zero;
    private static uint _callbackMsg;
    private static bool _exitHooked;

    /// <summary>
    /// Registers or repositions the given WPF window as a Windows AppBar on the requested screen edge,
    /// returning the final reserved DIP rectangle (Left, Top, Width, Height) for the strip.
    /// </summary>
    public static Rect? RegisterOrUpdate(Window window, string edge, double thicknessDip)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return null;

            if (!_exitHooked)
            {
                _exitHooked = true;
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Unregister();
            }

            if (_callbackMsg == 0)
                _callbackMsg = RegisterWindowMessage("AetherPulse_AppBarCallback");

            // Reuse existing AppBar registration if same HWND so Explorer never lags behind an async ABM_REMOVE!
            if (_registeredHwnd != IntPtr.Zero && _registeredHwnd != hwnd)
                Unregister();

            var abd = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = hwnd,
                uCallbackMessage = _callbackMsg
            };
            if (_registeredHwnd == IntPtr.Zero)
            {
                SHAppBarMessage(ABM_NEW, ref abd);
                _registeredHwnd = hwnd;
            }

            var hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(hMon, ref mi))
                return null;

            var dpi = VisualTreeHelper.GetDpi(window);
            double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            int thickPxX = Math.Max(24, (int)Math.Round(thicknessDip * scaleX));
            int thickPxY = Math.Max(24, (int)Math.Round(thicknessDip * scaleY));

            // CRITICAL: Always start from full rcMonitor (NEVER rcWork, which already excludes our own previous AppBar!)
            // ABM_QUERYPOS automatically trims around the Windows Taskbar and other AppBars while ignoring our own hWnd.
            abd.rc = mi.rcMonitor;
            switch (edge.ToLowerInvariant())
            {
                case "bottom":
                    abd.uEdge = ABE_BOTTOM;
                    abd.rc.Top = abd.rc.Bottom - thickPxY;
                    break;
                case "left":
                    abd.uEdge = ABE_LEFT;
                    abd.rc.Right = abd.rc.Left + thickPxX;
                    break;
                case "right":
                    abd.uEdge = ABE_RIGHT;
                    abd.rc.Left = abd.rc.Right - thickPxX;
                    break;
                default:
                    abd.uEdge = ABE_TOP;
                    abd.rc.Bottom = abd.rc.Top + thickPxY;
                    break;
            }

            SHAppBarMessage(ABM_QUERYPOS, ref abd);

            // Re-enforce exact requested thickness after ABM_QUERYPOS adjusts for taskbar/other appbars
            switch (abd.uEdge)
            {
                case ABE_TOP: abd.rc.Bottom = abd.rc.Top + thickPxY; break;
                case ABE_BOTTOM: abd.rc.Top = abd.rc.Bottom - thickPxY; break;
                case ABE_LEFT: abd.rc.Right = abd.rc.Left + thickPxX; break;
                case ABE_RIGHT: abd.rc.Left = abd.rc.Right - thickPxX; break;
            }

            SHAppBarMessage(ABM_SETPOS, ref abd);

            // Lock our window to the exact reserved physical pixels immediately
            SetWindowPos(hwnd, IntPtr.Zero, abd.rc.Left, abd.rc.Top,
                Math.Max(40, abd.rc.Right - abd.rc.Left),
                Math.Max(36, abd.rc.Bottom - abd.rc.Top),
                SWP_NOZORDER | SWP_NOACTIVATE);

            // Also gently nudge any non-maximized normal windows whose title bar would sit under a Top AppBar
            if (abd.uEdge == ABE_TOP)
                NudgeOverlappingTopWindows(hwnd, hMon, abd.rc.Bottom);

            return new Rect(
                abd.rc.Left / scaleX,
                abd.rc.Top / scaleY,
                Math.Max(40, (abd.rc.Right - abd.rc.Left) / scaleX),
                Math.Max(36, (abd.rc.Bottom - abd.rc.Top) / scaleY));
        }
        catch (Exception ex)
        {
            PulseLogger.Warn("AppBar", "RegisterOrUpdate failed: " + ex.Message);
            return null;
        }
    }

    public static void Unregister()
    {
        if (_registeredHwnd == IntPtr.Zero) return;
        try
        {
            var abd = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = _registeredHwnd
            };
            SHAppBarMessage(ABM_REMOVE, ref abd);
        }
        catch { }
        finally
        {
            _registeredHwnd = IntPtr.Zero;
        }
    }

    private static void NudgeOverlappingTopWindows(IntPtr selfHwnd, IntPtr targetMonitor, int minTopPx)
    {
        try
        {
            uint myPid = (uint)Environment.ProcessId;
            EnumWindows((h, _) =>
            {
                if (h == selfHwnd || !IsWindowVisible(h) || IsIconic(h) || IsZoomed(h))
                    return true;
                GetWindowThreadProcessId(h, out uint pid);
                if (pid == myPid) return true;
                if (MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST) != targetMonitor) return true;
                if (!GetWindowRect(h, out var r)) return true;
                int w = r.Right - r.Left;
                int ht = r.Bottom - r.Top;
                // Only nudge normal user application windows (ignore tiny tooltips/overlays/desktop shell)
                if (w < 200 || ht < 120) return true;
                if (r.Top >= 0 && r.Top < minTopPx)
                {
                    SetWindowPos(h, IntPtr.Zero, r.Left, minTopPx, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
    }
}
