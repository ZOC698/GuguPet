using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace GuguPet;

public readonly record struct ForegroundWindowInfo(IntPtr Handle, Rectangle Bounds, bool IsValid);

/// <summary>
/// Read-only Win32/DWM helper that resolves the active foreground application window's
/// visible frame bounds so Gugu can perch on its top border or peek from its left/right edge.
/// </summary>
internal static class ForegroundWindowTracker
{
    private const int DwmwaExtendedFrameBounds = 9;
    private static readonly uint CurrentProcessId = (uint)Environment.ProcessId;

    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "TaskListThumbnailWnd",
        "Windows.UI.Core.CoreWindow",
        "ApplicationFrameWindow"
    };

    public static ForegroundWindowInfo GetForegroundTarget(Rectangle monitorWorkArea)
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return default;
        return TryInspectWindow(hwnd, monitorWorkArea, out var info) ? info : default;
    }

    public static bool TryTrackWindow(IntPtr hwnd, Rectangle monitorWorkArea, out ForegroundWindowInfo info)
    {
        info = default;
        if (hwnd == IntPtr.Zero) return false;
        return TryInspectWindow(hwnd, monitorWorkArea, out info);
    }

    private static bool TryInspectWindow(IntPtr hwnd, Rectangle monitorWorkArea, out ForegroundWindowInfo info)
    {
        info = default;
        if (!IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            return false;

        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == CurrentProcessId)
            return false;

        var cls = new StringBuilder(64);
        if (GetClassName(hwnd, cls, cls.Capacity) > 0 && IgnoredClasses.Contains(cls.ToString()))
            return false;

        if (!TryGetVisibleBounds(hwnd, out var bounds))
            return false;

        if (bounds.Width < 260 || bounds.Height < 180)
            return false;

        // Skip fullscreen games / videos covering nearly the entire monitor.
        if (monitorWorkArea.Width > 0 && monitorWorkArea.Height > 0)
        {
            var inter = Rectangle.Intersect(bounds, monitorWorkArea);
            if (inter.Width < 160 || inter.Height < 120)
                return false;
            if (bounds.Width >= monitorWorkArea.Width * 0.98 && bounds.Height >= monitorWorkArea.Height * 0.98)
                return false;
        }

        info = new ForegroundWindowInfo(hwnd, bounds, IsValid: true);
        return true;
    }

    private static bool TryGetVisibleBounds(IntPtr hwnd, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out RECT dwmRect, Marshal.SizeOf<RECT>()) == 0 &&
            dwmRect.Right > dwmRect.Left && dwmRect.Bottom > dwmRect.Top)
        {
            bounds = Rectangle.FromLTRB(dwmRect.Left, dwmRect.Top, dwmRect.Right, dwmRect.Bottom);
            return true;
        }

        if (GetWindowRect(hwnd, out RECT winRect) && winRect.Right > winRect.Left && winRect.Bottom > winRect.Top)
        {
            bounds = Rectangle.FromLTRB(winRect.Left, winRect.Top, winRect.Right, winRect.Bottom);
            return true;
        }

        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hWnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
}
