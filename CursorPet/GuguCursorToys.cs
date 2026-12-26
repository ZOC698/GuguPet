using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GuguPet.CursorPet;

// Pure C# in-memory Windows cursor toy switcher (Cookie / Laser / Fish) with zero Registry edits
// and multi-guard automatic restoration on pause, exit, unhandled exception, or session end.
// Adapted from MIT-licensed PawCursor CursorToys pattern.
internal static class GuguCursorToys
{
    public const int Default = 0;
    public const int Cookie = 1;
    public const int Laser = 2;
    public const int Fish = 3;
    public const int Count = 4;

    public static readonly string[] ToyNames =
    {
        "系统默认指针",
        "小饼干指针 🍪",
        "激光红点 🔴",
        "小鱼干指针 🐟"
    };

    private const uint OcrNormal = 32512;
    private const uint SpiSetCursors = 0x0057;
    private const int SmCxCursor = 13;

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public bool FIcon;
        public int XHotspot;
        public int YHotspot;
        public IntPtr HbmMask;
        public IntPtr HbmColor;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr CreateIconIndirect(ref IconInfo piconinfo);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyCursor(IntPtr hCursor);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetSystemCursor(IntPtr hcur, uint id);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, IntPtr lpvBits);

    private static readonly object Sync = new();
    private static bool _applied;
    private static bool _hooksRegistered;

    private static void EnsureSafetyHooks()
    {
        if (_hooksRegistered) return;
        _hooksRegistered = true;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Restore();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Restore();
        try { SystemEvents.SessionEnding += (_, _) => Restore(); }
        catch { }
    }

    public static void Restore()
    {
        lock (Sync)
        {
            if (!_applied) return;
            _applied = false;
            try { SystemParametersInfo(SpiSetCursors, 0, IntPtr.Zero, 0); }
            catch { }
        }
    }

    public static bool Apply(int toyId)
    {
        lock (Sync)
        {
            EnsureSafetyHooks();
            if (toyId <= Default || toyId >= Count)
            {
                if (_applied)
                {
                    _applied = false;
                    try { SystemParametersInfo(SpiSetCursors, 0, IntPtr.Zero, 0); }
                    catch { }
                }
                return true;
            }

            int size = Math.Clamp(GetSystemMetrics(SmCxCursor), 32, 64);
            using var bmp = RenderToyBitmap(toyId, size, out int hx, out int hy);
            IntPtr hcur = CreateCursorFromBitmap(bmp, hx, hy);
            if (hcur == IntPtr.Zero) return false;

            if (!SetSystemCursor(hcur, OcrNormal))
            {
                DestroyCursor(hcur);
                return false;
            }
            _applied = true;
            return true;
        }
    }

    private static IntPtr CreateCursorFromBitmap(Bitmap bmp, int hotX, int hotY)
    {
        IntPtr hColor = IntPtr.Zero;
        IntPtr hMask = IntPtr.Zero;
        try
        {
            hColor = bmp.GetHbitmap(Color.FromArgb(0));
            hMask = CreateBitmap(bmp.Width, bmp.Height, 1, 1, IntPtr.Zero);
            var info = new IconInfo
            {
                FIcon = false,
                XHotspot = Math.Clamp(hotX, 0, bmp.Width - 1),
                YHotspot = Math.Clamp(hotY, 0, bmp.Height - 1),
                HbmMask = hMask,
                HbmColor = hColor
            };
            return CreateIconIndirect(ref info);
        }
        finally
        {
            if (hColor != IntPtr.Zero) DeleteObject(hColor);
            if (hMask != IntPtr.Zero) DeleteObject(hMask);
        }
    }

    private static Bitmap RenderToyBitmap(int toyId, int size, out int hotX, out int hotY)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size;

        if (toyId == Laser)
        {
            hotX = size / 2;
            hotY = size / 2;
            float cx = s * 0.5f, cy = s * 0.5f;
            using var glow = new SolidBrush(Color.FromArgb(75, 255, 52, 74));
            using var mid = new SolidBrush(Color.FromArgb(190, 255, 42, 64));
            using var core = new SolidBrush(Color.FromArgb(255, 255, 240, 244));
            g.FillEllipse(glow, cx - s * 0.34f, cy - s * 0.34f, s * 0.68f, s * 0.68f);
            g.FillEllipse(mid, cx - s * 0.20f, cy - s * 0.20f, s * 0.40f, s * 0.40f);
            g.FillEllipse(core, cx - s * 0.09f, cy - s * 0.09f, s * 0.18f, s * 0.18f);
            return bmp;
        }

        if (toyId == Fish)
        {
            hotX = (int)(s * 0.18f);
            hotY = (int)(s * 0.48f);
            using var bodyBrush = new SolidBrush(Color.FromArgb(255, 98, 196, 232));
            using var finBrush = new SolidBrush(Color.FromArgb(255, 58, 148, 196));
            using var border = new Pen(Color.FromArgb(255, 252, 252, 250), Math.Max(1.8f, s * 0.06f));
            var tail = new[]
            {
                new PointF(s * 0.68f, s * 0.48f),
                new PointF(s * 0.92f, s * 0.26f),
                new PointF(s * 0.88f, s * 0.72f)
            };
            g.FillPolygon(finBrush, tail);
            g.DrawPolygon(border, tail);
            var oval = new RectangleF(s * 0.14f, s * 0.26f, s * 0.60f, s * 0.44f);
            g.FillEllipse(bodyBrush, oval);
            g.DrawEllipse(border, oval);
            using var eye = new SolidBrush(Color.FromArgb(255, 28, 32, 42));
            g.FillEllipse(eye, s * 0.26f, s * 0.40f, s * 0.10f, s * 0.10f);
            return bmp;
        }

        // Default toy: Golden Chocolate-Chip Cookie!
        hotX = (int)(s * 0.22f);
        hotY = (int)(s * 0.22f);
        var rect = new RectangleF(s * 0.12f, s * 0.12f, s * 0.76f, s * 0.76f);
        using var rim = new Pen(Color.FromArgb(255, 255, 252, 245), Math.Max(2.0f, s * 0.07f));
        using var dough = new SolidBrush(Color.FromArgb(255, 230, 170, 88));
        using var edge = new Pen(Color.FromArgb(255, 168, 108, 42), Math.Max(1.4f, s * 0.045f));
        using var chip = new SolidBrush(Color.FromArgb(255, 76, 44, 28));
        g.DrawEllipse(rim, rect);
        g.FillEllipse(dough, rect);
        g.DrawEllipse(edge, rect);
        float cs = s * 0.11f;
        g.FillEllipse(chip, s * 0.30f, s * 0.28f, cs, cs);
        g.FillEllipse(chip, s * 0.56f, s * 0.32f, cs, cs);
        g.FillEllipse(chip, s * 0.42f, s * 0.50f, cs, cs);
        g.FillEllipse(chip, s * 0.28f, s * 0.58f, cs, cs);
        g.FillEllipse(chip, s * 0.58f, s * 0.60f, cs, cs);
        return bmp;
    }
}
