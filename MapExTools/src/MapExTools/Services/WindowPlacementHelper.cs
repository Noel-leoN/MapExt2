using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using MapExTools.Core.Config;

namespace MapExTools.Services;

/// <summary>
/// 封装 Win32 <c>GetWindowPlacement</c> / <c>SetWindowPlacement</c> 与在线显示器枚举，
/// 在 <c>PerMonitorV2</c> 下安全保存与恢复主窗口的 workspace 物理像素几何。
/// </summary>
internal static class WindowPlacementHelper
{
    private const int SwShowNormal = 1;
    private const int SwShowMaximized = 3;
    private const uint MonitorInfoPrimaryFlag = 1;
    private const double BaseDpi = 96.0;

    /// <summary>在 <see cref="Window.SourceInitialized"/> 时机恢复上次保存的窗口位置、尺寸与最大化状态。</summary>
    public static bool TryApply(Window window, WindowPlacementConfig saved)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return false;

        WindowPlacementConfig? normalized = WindowPlacementMath.Normalize(saved);
        if (normalized == null)
            return false;

        List<MonitorWorkRect> monitors = EnumerateMonitors();
        double dpiScale = GetDpiScale(hwnd, window);
        WindowPlacementConfig resolved = ResolveForScale(normalized, monitors, window, dpiScale);

        if (!ApplyRaw(hwnd, resolved))
            return false;

        // 跨 DPI 显示器恢复时，首次 SetWindowPlacement 可能触发 WM_DPICHANGED 自动缩放，按新 DPI 再校准一次
        double afterDpiScale = GetDpiScale(hwnd, window);
        if (Math.Abs(afterDpiScale - dpiScale) > 0.001)
        {
            resolved = ResolveForScale(normalized, monitors, window, afterDpiScale);
            ApplyRaw(hwnd, resolved);
        }

        if (resolved.Maximized && window.WindowState != WindowState.Maximized)
            window.WindowState = WindowState.Maximized;

        return true;
    }

    /// <summary>捕获主窗口当前的还原矩形与最大化状态；最小化关闭时按 <c>Maximized = false</c> 记录。</summary>
    public static WindowPlacementConfig? TryCapture(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return null;

        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref wp))
            return null;

        long width = (long)wp.rcNormalPosition.Right - wp.rcNormalPosition.Left;
        long height = (long)wp.rcNormalPosition.Bottom - wp.rcNormalPosition.Top;
        if (width is < int.MinValue or > int.MaxValue || height is < int.MinValue or > int.MaxValue)
            return null;

        bool maximized = wp.showCmd == SwShowMaximized;
        return WindowPlacementMath.Normalize(new WindowPlacementConfig(
            wp.rcNormalPosition.Left,
            wp.rcNormalPosition.Top,
            (int)width,
            (int)height,
            maximized));
    }

    private static WindowPlacementConfig ResolveForScale(
        WindowPlacementConfig saved,
        IReadOnlyList<MonitorWorkRect> monitors,
        Window window,
        double dpiScale)
    {
        int minWidthPx = (int)Math.Ceiling(Math.Max(0, window.MinWidth) * dpiScale);
        int minHeightPx = (int)Math.Ceiling(Math.Max(0, window.MinHeight) * dpiScale);
        return WindowPlacementMath.ResolvePlacement(saved, monitors, minWidthPx, minHeightPx);
    }

    private static bool ApplyRaw(IntPtr hwnd, WindowPlacementConfig resolved)
    {
        var wp = new WINDOWPLACEMENT
        {
            length = Marshal.SizeOf<WINDOWPLACEMENT>(),
            flags = 0,
            showCmd = resolved.Maximized ? SwShowMaximized : SwShowNormal,
            ptMinPosition = new POINT(-1, -1),
            ptMaxPosition = new POINT(-1, -1),
            rcNormalPosition = new RECT(
                resolved.Left,
                resolved.Top,
                resolved.Left + resolved.Width,
                resolved.Top + resolved.Height),
        };
        return SetWindowPlacement(hwnd, ref wp);
    }

    private static List<MonitorWorkRect> EnumerateMonitors()
    {
        var result = new List<MonitorWorkRect>();
        MonitorEnumProc callback = (IntPtr hMonitor, IntPtr _, IntPtr _, IntPtr _) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(hMonitor, ref info))
            {
                var monitor = new PixelRect(
                    info.rcMonitor.Left,
                    info.rcMonitor.Top,
                    info.rcMonitor.Right - info.rcMonitor.Left,
                    info.rcMonitor.Bottom - info.rcMonitor.Top);
                var work = new PixelRect(
                    info.rcWork.Left,
                    info.rcWork.Top,
                    info.rcWork.Right - info.rcWork.Left,
                    info.rcWork.Bottom - info.rcWork.Top);
                result.Add(new MonitorWorkRect(monitor, work, (info.dwFlags & MonitorInfoPrimaryFlag) != 0));
            }

            return true;
        };

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        return result;
    }

    private static double GetDpiScale(IntPtr hwnd, Window window)
    {
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi > 0)
                return dpi / BaseDpi;
        }
        catch (EntryPointNotFoundException)
        {
            // Win10 1607 之前无 GetDpiForWindow，回退至 WPF VisualTreeHelper.GetDpi
        }

        DpiScale fallback = VisualTreeHelper.GetDpi(window);
        return fallback.DpiScaleX > 0 ? fallback.DpiScaleX : 1.0;
    }

    // === Win32 ===

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, [In] ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT(int x, int y)
    {
        public int X = x;
        public int Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT(int left, int top, int right, int bottom)
    {
        public int Left = left;
        public int Top = top;
        public int Right = right;
        public int Bottom = bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}
