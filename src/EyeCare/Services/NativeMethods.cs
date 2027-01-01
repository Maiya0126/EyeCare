using System.Runtime.InteropServices;

namespace EyeCare.Services;

public enum DockEdge
{
    None,
    Left,
    Top,
    Right,
    Bottom,
}

/// <summary>Win32 互操作：窗口吸附、贴边隐藏、定位到物理像素、图标释放。</summary>
internal static class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public static readonly IntPtr HWND_TOPMOST = new(-1);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("user32.dll")]
    public static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    public static RECT GetWorkArea(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(monitor, ref info))
        {
            return info.rcWork;
        }
        return new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
    }

    /// <summary>
    /// 窗口靠近工作区边缘时吸附过去，返回吸附的边。阈值 thresholdPx 为物理像素。
    /// 同时靠两边（角落）时优先按左右边处理。
    /// </summary>
    public static DockEdge SnapToEdges(IntPtr hwnd, int thresholdPx)
    {
        if (!GetWindowRect(hwnd, out var r)) return DockEdge.None;
        var w = GetWorkArea(hwnd);

        var snapLeft = Math.Abs(r.Left - w.Left) <= thresholdPx;
        var snapRight = !snapLeft && Math.Abs(r.Right - w.Right) <= thresholdPx;
        var snapTop = Math.Abs(r.Top - w.Top) <= thresholdPx;
        var snapBottom = !snapTop && Math.Abs(r.Bottom - w.Bottom) <= thresholdPx;

        var x = snapLeft ? w.Left : snapRight ? w.Right - r.Width : r.Left;
        var y = snapTop ? w.Top : snapBottom ? w.Bottom - r.Height : r.Top;

        if (x != r.Left || y != r.Top)
        {
            SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        if (snapLeft) return DockEdge.Left;
        if (snapRight) return DockEdge.Right;
        if (snapTop) return DockEdge.Top;
        if (snapBottom) return DockEdge.Bottom;
        return DockEdge.None;
    }

    /// <summary>
    /// 把已吸附的窗口向对应工作区边缘外移，只留 stripPx 物理像素在屏内。
    /// work 必须是隐藏前窗口所在显示器的工作区，同时用窗口区域裁掉落在相邻显示器上的部分。
    /// </summary>
    public static bool HideToEdge(IntPtr hwnd, DockEdge edge, int stripPx, RECT work)
    {
        if (edge == DockEdge.None || stripPx <= 0) return false;
        if (!GetWindowRect(hwnd, out var r)) return false;

        var x = r.Left;
        var y = r.Top;
        int regionLeft, regionTop, regionRight, regionBottom;
        switch (edge)
        {
            case DockEdge.Left:
                x = work.Left - r.Width + stripPx;
                regionLeft = r.Width - stripPx;
                regionTop = 0;
                regionRight = r.Width;
                regionBottom = r.Height;
                break;
            case DockEdge.Right:
                x = work.Right - stripPx;
                regionLeft = 0;
                regionTop = 0;
                regionRight = stripPx;
                regionBottom = r.Height;
                break;
            case DockEdge.Top:
                y = work.Top - r.Height + stripPx;
                regionLeft = 0;
                regionTop = r.Height - stripPx;
                regionRight = r.Width;
                regionBottom = r.Height;
                break;
            case DockEdge.Bottom:
                y = work.Bottom - stripPx;
                regionLeft = 0;
                regionTop = 0;
                regionRight = r.Width;
                regionBottom = stripPx;
                break;
            default:
                return false;
        }
        if (!SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE))
        {
            return false;
        }
        var region = CreateRectRgn(regionLeft, regionTop, regionRight, regionBottom);
        if (region != IntPtr.Zero)
        {
            SetWindowRgn(hwnd, region, true);
        }
        return true;
    }

    /// <summary>清除隐藏区域裁切，并把贴边隐藏的窗口移回指定工作区该边的吸附位置。</summary>
    public static bool RestoreFromEdge(IntPtr hwnd, DockEdge edge, RECT work)
    {
        if (edge == DockEdge.None) return false;
        if (!GetWindowRect(hwnd, out var r)) return false;

        var x = r.Left;
        var y = r.Top;
        switch (edge)
        {
            case DockEdge.Left:
                x = work.Left;
                break;
            case DockEdge.Right:
                x = work.Right - r.Width;
                break;
            case DockEdge.Top:
                y = work.Top;
                break;
            case DockEdge.Bottom:
                y = work.Bottom - r.Height;
                break;
            default:
                return false;
        }
        var moved = SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        SetWindowRgn(hwnd, IntPtr.Zero, true);
        return moved;
    }

    /// <summary>如果窗口几乎完全在显示器工作区之外，把它挪回最近工作区的右下角。</summary>
    public static bool EnsureVisible(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var r)) return false;
        var w = GetWorkArea(hwnd);

        var intersects = r.Right > w.Left + 80 && r.Left < w.Right - 80
                         && r.Bottom > w.Top + 60 && r.Top < w.Bottom - 60;
        if (intersects) return false;

        var x = w.Right - r.Width - 24;
        var y = w.Bottom - r.Height - 24;
        return SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>把弹窗摆到参考窗口所在显示器的右上角，按顺序向下排列。</summary>
    public static void PlaceTopRight(IntPtr refWindow, IntPtr popup, int topOffsetPx, int gapPx)
    {
        if (!GetWindowRect(popup, out var r)) return;
        var w = GetWorkArea(refWindow);
        var x = w.Right - r.Width - 24;
        SetWindowPos(popup, IntPtr.Zero, x, topOffsetPx, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        _ = gapPx;
    }
}
