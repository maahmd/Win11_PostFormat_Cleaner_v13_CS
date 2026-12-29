using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Win11Cleaner.Models;

namespace Win11Cleaner.UI;

/// <summary>
/// DPI-aware Win32 monitor work-area helper ensuring WinMax and every modal/popup dialog
/// always fit completely inside the visible screen (fixes clipping on 1366x768 &amp; 125%/150% DPI).
/// </summary>
public static class WindowBoundsHelper
{
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    public static Rect GetWorkAreaDip(Window? referenceWindow)
    {
        try
        {
            if (referenceWindow != null)
            {
                var hwnd = new WindowInteropHelper(referenceWindow).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    IntPtr hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                    if (hMon != IntPtr.Zero)
                    {
                        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                        if (GetMonitorInfo(hMon, ref mi))
                        {
                            var dpi = VisualTreeHelper.GetDpi(referenceWindow);
                            double sx = dpi.DpiScaleX > 0.1 ? dpi.DpiScaleX : 1.0;
                            double sy = dpi.DpiScaleY > 0.1 ? dpi.DpiScaleY : 1.0;
                            double left = mi.rcWork.Left / sx;
                            double top = mi.rcWork.Top / sy;
                            double right = mi.rcWork.Right / sx;
                            double bottom = mi.rcWork.Bottom / sy;
                            if (right > left + 100 && bottom > top + 100)
                                return new Rect(left, top, right - left, bottom - top);
                        }
                    }
                }
            }
        }
        catch { }

        return SystemParameters.WorkArea;
    }

    public static void ApplyResponsiveMainWindowBounds(Window win, LayoutSizesSettings? saved)
    {
        var wa = GetWorkAreaDip(win);
        if (wa.Width < 300 || wa.Height < 300) return;

        double minW = Math.Min(820, Math.Max(640, wa.Width - 24));
        double minH = Math.Min(520, Math.Max(420, wa.Height - 24));
        win.MinWidth = minW;
        win.MinHeight = minH;

        double maxW = Math.Max(minW, wa.Width - 16);
        double maxH = Math.Max(minH, wa.Height - 16);

        double desiredW = saved?.WindowWidth is double sw && sw >= 500 ? sw : 1200;
        double desiredH = saved?.WindowHeight is double sh && sh >= 400 ? sh : 820;

        double finalW = Math.Clamp(desiredW, minW, maxW);
        double finalH = Math.Clamp(desiredH, minH, maxH);

        double finalLeft;
        double finalTop;
        if (saved?.WindowLeft is double sl && saved?.WindowTop is double st &&
            double.IsFinite(sl) && double.IsFinite(st) &&
            sl >= wa.Left - 80 && sl <= wa.Right - 160 &&
            st >= wa.Top - 20 && st <= wa.Bottom - 120)
        {
            finalLeft = sl;
            finalTop = st;
        }
        else
        {
            finalLeft = wa.Left + (wa.Width - finalW) / 2.0;
            finalTop = wa.Top + (wa.Height - finalH) / 2.0;
        }

        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Width = finalW;
        win.Height = finalH;
        win.Left = Math.Clamp(finalLeft, wa.Left, Math.Max(wa.Left, wa.Right - finalW));
        win.Top = Math.Clamp(finalTop, wa.Top, Math.Max(wa.Top, wa.Bottom - finalH));

        if (saved?.WindowMaximized == true || wa.Height < 680 || wa.Width < 1000)
            win.WindowState = WindowState.Maximized;
    }

    public static void SaveMainWindowBounds(Window win, LayoutSizesSettings target)
    {
        if (target == null) return;
        target.WindowMaximized = win.WindowState == WindowState.Maximized;
        var rect = win.WindowState == WindowState.Maximized ? win.RestoreBounds : new Rect(win.Left, win.Top, win.Width, win.Height);
        if (rect.Width >= 400 && rect.Height >= 300 && double.IsFinite(rect.Left) && double.IsFinite(rect.Top))
        {
            target.WindowWidth = Math.Round(rect.Width, 0);
            target.WindowHeight = Math.Round(rect.Height, 0);
            target.WindowLeft = Math.Round(rect.Left, 0);
            target.WindowTop = Math.Round(rect.Top, 0);
        }
    }

    public static void AttachResponsiveDialogBounds(Window dlg, Window? owner = null)
    {
        void Clamp()
        {
            var wa = GetWorkAreaDip(owner ?? dlg);
            if (wa.Width < 300 || wa.Height < 300) return;

            double maxW = Math.Max(320, wa.Width - 24);
            double maxH = Math.Max(260, wa.Height - 24);

            if (dlg.MinWidth > maxW) dlg.MinWidth = maxW;
            if (dlg.MinHeight > maxH) dlg.MinHeight = maxH;

            if (dlg.SizeToContent != SizeToContent.Width && dlg.SizeToContent != SizeToContent.WidthAndHeight)
            {
                if (!double.IsNaN(dlg.Width) && dlg.Width > maxW) dlg.Width = maxW;
            }
            if (dlg.SizeToContent != SizeToContent.Height && dlg.SizeToContent != SizeToContent.WidthAndHeight)
            {
                if (!double.IsNaN(dlg.Height) && dlg.Height > maxH) dlg.Height = maxH;
            }

            dlg.MaxWidth = Math.Min(dlg.MaxWidth, wa.Width - 16);
            dlg.MaxHeight = Math.Min(dlg.MaxHeight, wa.Height - 16);

            double curW = dlg.ActualWidth > 0 ? dlg.ActualWidth : (!double.IsNaN(dlg.Width) ? dlg.Width : maxW);
            double curH = dlg.ActualHeight > 0 ? dlg.ActualHeight : (!double.IsNaN(dlg.Height) ? dlg.Height : maxH);

            double targetLeft = double.IsFinite(dlg.Left) ? dlg.Left : wa.Left + (wa.Width - curW) / 2.0;
            double targetTop = double.IsFinite(dlg.Top) ? dlg.Top : wa.Top + (wa.Height - curH) / 2.0;

            dlg.Left = Math.Clamp(targetLeft, wa.Left, Math.Max(wa.Left, wa.Right - curW));
            dlg.Top = Math.Clamp(targetTop, wa.Top, Math.Max(wa.Top, wa.Bottom - curH));
        }

        dlg.SourceInitialized += (_, _) => Clamp();
        dlg.Loaded += (_, _) => Clamp();
    }

    public static void ClampFloatingWindowToWorkArea(Window win)
    {
        var wa = GetWorkAreaDip(win);
        if (wa.Width < 300 || wa.Height < 300) return;
        double curW = win.ActualWidth > 0 ? win.ActualWidth : (!double.IsNaN(win.Width) ? win.Width : 380);
        double curH = win.ActualHeight > 0 ? win.ActualHeight : (!double.IsNaN(win.Height) ? win.Height : 220);
        if (double.IsFinite(win.Left))
            win.Left = Math.Clamp(win.Left, wa.Left, Math.Max(wa.Left, wa.Right - curW));
        if (double.IsFinite(win.Top))
            win.Top = Math.Clamp(win.Top, wa.Top, Math.Max(wa.Top, wa.Bottom - curH));
    }
}
