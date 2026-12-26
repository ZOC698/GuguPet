using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GuguPet.CursorPet;

// Win32 Layered click-through transparent overlay window for the 3D Parametric Bean-Eyed Gugu.
// Uses RawInput (RIDEV_INPUTSINK) for mouse wheel, GetCursorInfo/GetAsyncKeyState for clicks/drag/volume,
// SetWindowDisplayAffinity (WDA_EXCLUDEFROMCAPTURE) for screenshot/recording auto-hide, and Alt+P hotkey.
internal sealed class BeanGuguOverlayForm : Form
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfoState
    {
        public int Size, Flags;
        public IntPtr Cursor;
        public Point Pos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, Depth;
        public int Format, Length, X, Y, Used, Important;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte Op, Flags, Opacity, Alpha;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort Page, Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfoState c);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int k);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point pt, int mode);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr pixels, IntPtr file, int offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr target, ref Point topLeft, ref Size size, IntPtr dc, ref Point source, uint key, ref BlendFunction blend, uint mode);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr z, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(RawInputDevice[] dev, uint n, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr h, uint command, byte[] data, ref uint size, uint header);

    private const int HotkeyToggleControlsId = 1;
    private static readonly float[] SizeScales = { 0.74f, 1.05f, 1.42f };

    private readonly BeanGuguController _controller = new();
    private readonly BeanSoundEffects _sounds = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 14 };
    private readonly byte[] _rawBuf = new byte[64];

    private BeanGuguModel? _model;
    private int _modelDensity;
    private IntPtr _dc, _dib, _dibPixels, _previousBmp, _monitor;
    private Bitmap? _bitmap;
    private Graphics? _bmpGraphics;
    private int _side;
    private float _dpi = 1f;
    private Rectangle _virtualArea;

    private bool _active;
    private bool _paused;
    private bool _ready;
    private bool _drawing;
    private bool _hotkeyRegistered;
    private bool _rawInputRegistered;

    private int _skin;
    private int _sizeIndex = 1;
    private bool _cookieDragEnabled = true;
    private bool _hideFromCapture;
    private int _cursorToy;
    private string _aiState = "idle";

    private int _wheelAccum;
    private int _priorButtons;
    private int _priorVol;
    private double _lastTickTime;
    private double _lastVolTime = -1;
    private double _nextRaiseTime;
    private Point _dragAnchor;
    private bool _dragging;
    private string _pendingDemo = "";

    public event EventHandler? ToggleControlPanelRequested;

    public bool IsActive => _active;
    public bool IsPaused => _paused;
    public int Skin => _skin;
    public int SizeIndex => _sizeIndex;
    public int SoundVolume => _sounds.Volume;
    public bool CookieDragEnabled => _cookieDragEnabled;
    public bool HideFromCapture => _hideFromCapture;
    public int CursorToy => _cursorToy;

    public BeanGuguOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(-20000, -20000, 1, 1);
        AutoScaleMode = AutoScaleMode.None;
        Text = "GuguPet Bean 3D Overlay";

        _timer.Tick += OnTick;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x00FF) // WM_INPUT
            ReadRawWheel(m.LParam);
        if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyToggleControlsId) // WM_HOTKEY (Alt+P)
        {
            ToggleControlPanelRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (m.Msg == 0x0084) // WM_NCHITTEST -> HTTRANSPARENT
        {
            m.Result = new IntPtr(-1);
            return;
        }
        base.WndProc(ref m);
    }

    public void ApplySettings(int skin, int sizeIndex, int soundVolume, bool cookieDrag, bool hideFromCapture, int cursorToy)
    {
        _skin = Math.Clamp(skin, 0, BeanGuguModel.SkinCount - 1);
        int newSize = Math.Clamp(sizeIndex, 0, SizeScales.Length - 1);
        if (newSize != _sizeIndex)
        {
            _sizeIndex = newSize;
            _ready = false;
        }
        _sounds.SetVolume(soundVolume);
        _cookieDragEnabled = cookieDrag;
        _hideFromCapture = hideFromCapture;
        _cursorToy = Math.Clamp(cursorToy, 0, GuguCursorToys.Count - 1);

        if (_active)
        {
            ApplyCaptureAffinity();
            ApplyCursorToy();
        }
    }

    public void SetAiState(string state) => _aiState = state ?? "idle";

    public void TriggerDemoAction(string action)
    {
        if (!_active || _paused) return;
        _pendingDemo = action;
        if (_timer.Interval > 14) _timer.Interval = 14;
    }

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        if (_active)
        {
            _paused = false;
            _ready = false;
            EnsureHandleCreated();
            RegisterInputs();
            ApplyCaptureAffinity();
            ApplyCursorToy();
            _lastTickTime = _clock.Elapsed.TotalSeconds;
            _timer.Interval = 14;
            _timer.Start();
            Show();
        }
        else
        {
            _timer.Stop();
            _sounds.Stop();
            GuguCursorToys.Restore();
            UnregisterHotkey();
            if (Visible) Hide();
        }
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        if (!_active) return;
        if (_paused)
        {
            _sounds.Stop();
            GuguCursorToys.Restore();
            if (Visible) Hide();
            _timer.Interval = 140;
        }
        else
        {
            _ready = false;
            ApplyCursorToy();
            _timer.Interval = 14;
            Show();
        }
    }

    private void EnsureHandleCreated()
    {
        if (!IsHandleCreated) CreateHandle();
    }

    private void RegisterInputs()
    {
        if (!IsHandleCreated) return;
        if (!_rawInputRegistered)
        {
            var dev = new[] { new RawInputDevice { Page = 1, Usage = 2, Flags = 0x100, Target = Handle } };
            _rawInputRegistered = RegisterRawInputDevices(dev, 1, (uint)Marshal.SizeOf<RawInputDevice>());
        }
        if (!_hotkeyRegistered)
        {
            // Alt + P
            _hotkeyRegistered = RegisterHotKey(Handle, HotkeyToggleControlsId, 0x0001, 0x50);
        }
    }

    private void UnregisterHotkey()
    {
        if (_hotkeyRegistered && IsHandleCreated)
        {
            UnregisterHotKey(Handle, HotkeyToggleControlsId);
            _hotkeyRegistered = false;
        }
    }

    private void ApplyCaptureAffinity()
    {
        if (!IsHandleCreated) return;
        // WDA_EXCLUDEFROMCAPTURE (0x11) hides overlay from screenshots/recordings on Win10 2004+ / Win11
        SetWindowDisplayAffinity(Handle, _hideFromCapture ? 0x11u : 0x00u);
    }

    private void ApplyCursorToy()
    {
        if (!_active || _paused || _cursorToy == GuguCursorToys.Default)
        {
            GuguCursorToys.Restore();
            return;
        }
        if (!GuguCursorToys.Apply(_cursorToy))
        {
            _cursorToy = GuguCursorToys.Default;
            GuguCursorToys.Restore();
        }
    }

    private void ReadRawWheel(IntPtr lParam)
    {
        uint headerSize = (uint)(8 + 2 * IntPtr.Size);
        uint len = (uint)_rawBuf.Length;
        uint read = GetRawInputData(lParam, 0x10000003, _rawBuf, ref len, headerSize);
        if (read == uint.MaxValue || read < headerSize + 8 || len > _rawBuf.Length || _rawBuf[0] != 0)
            return;
        int pos = (int)headerSize + 4;
        if ((BitConverter.ToUInt16(_rawBuf, pos) & 0x0400) != 0)
        {
            _wheelAccum -= BitConverter.ToInt16(_rawBuf, pos + 2);
            if (_timer.Interval > 14) _timer.Interval = 14;
        }
    }

    private static bool IsKeyDown(int vk) => GetAsyncKeyState(vk) < 0;

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_active || _paused || _drawing || IsDisposed) return;
        _drawing = true;
        try
        {
            var ci = new CursorInfoState { Size = Marshal.SizeOf<CursorInfoState>() };
            bool cursorVisible = GetCursorInfo(ref ci) && ci.Flags == 1;
            if (!cursorVisible)
            {
                if (Visible) Hide();
                _ready = false;
                _sounds.Stop();
                _timer.Interval = 80;
                return;
            }

            double now = _clock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - _lastTickTime, 0.001, 0.05);
            _lastTickTime = now;

            IntPtr mon = MonitorFromPoint(ci.Pos, 2);
            bool reset = !_ready || mon != _monitor;
            if (reset)
            {
                _monitor = mon;
                _virtualArea = SystemInformation.VirtualScreen;
                _dpi = GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 ? dx / 96f : 1f;
                EnsureSurface();
                _ready = true;
            }

            int buttons = (IsKeyDown(0x01) ? 1 : 0) | (IsKeyDown(0x02) ? 2 : 0) | (IsKeyDown(0x04) ? 4 : 0);
            int edge = buttons & ~_priorButtons;
            _priorButtons = buttons;

            if ((edge & 4) != 0 && IsKeyDown(0x12)) // Alt + Middle Click toggles Control Panel
            {
                ToggleControlPanelRequested?.Invoke(this, EventArgs.Empty);
                _wheelAccum = 0;
                return;
            }

            if ((edge & 1) != 0) _dragAnchor = ci.Pos;
            if ((buttons & 1) == 0) _dragging = false;
            else if (Math.Abs(ci.Pos.X - _dragAnchor.X) + Math.Abs(ci.Pos.Y - _dragAnchor.Y) > 9 * _dpi) _dragging = true;

            int vol = IsKeyDown(0xAF) ? 1 : IsKeyDown(0xAE) ? -1 : IsKeyDown(0xAD) ? -2 : 0;
            int volTrigger = 0;
            if (vol != 0 && (_priorVol != vol || now - _lastVolTime > 0.28))
            {
                volTrigger = vol;
                _lastVolTime = now;
            }
            _priorVol = vol;

            float unit = SizeScales[_sizeIndex] * _dpi;
            var frame = new BeanFrameInput
            {
                Time = now,
                Dt = dt,
                PointerX = ci.Pos.X - _virtualArea.X,
                PointerY = ci.Pos.Y - _virtualArea.Y,
                AreaWidth = _virtualArea.Width,
                AreaHeight = _virtualArea.Height,
                Unit = unit,
                Press = edge >= 3 ? 3 : edge,
                Scroll = _wheelAccum,
                Volume = volTrigger,
                Grab = _dragging && _cookieDragEnabled,
                Busy = ci.Cursor == Cursors.WaitCursor.Handle || ci.Cursor == Cursors.AppStarting.Handle,
                Reset = reset,
                DemoAction = _pendingDemo,
                AiState = _aiState
            };
            _wheelAccum = 0;
            _pendingDemo = "";

            _controller.Step(frame);
            _sounds.Step(_controller.State, now, _controller.HitEvent, _controller.VoiceEvent);

            int needDensity = unit > 1.75f ? 3 : 2;
            if (_model is null || needDensity != _modelDensity)
            {
                _model?.Dispose();
                _model = new BeanGuguModel(needDensity);
                _modelDensity = needDensity;
            }

            int ox = (int)Math.Round(_controller.X - _side * 0.5);
            int oy = (int)Math.Round(_controller.Y - _side * 0.72);
            float drawX = (float)(_controller.X - ox);
            float drawY = (float)(_controller.Y - oy);

            ClearDib();
            _model.DrawDirect(_dibPixels, _side, _bmpGraphics!, drawX, drawY, unit, _skin, _controller.Posture, now);

            var origin = new Point(_virtualArea.X + ox, _virtualArea.Y + oy);
            var size = new Size(_side, _side);
            var src = Point.Empty;
            var blend = new BlendFunction { Opacity = 255, Alpha = 1 };
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref origin, ref size, _dc, ref src, 0, ref blend, 2);

            if (!Visible) Show();

            if (now > _nextRaiseTime && _controller.State != "roll")
            {
                SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
                _nextRaiseTime = now + 3.0;
            }

            bool calm = _controller.State is "idle" or "sit" && frame.Press == 0 && frame.Scroll == 0 && !frame.Grab;
            _timer.Interval = _controller.State == "sleep" ? 45 : calm ? 22 : 14;
        }
        catch (Win32Exception) { }
        finally
        {
            _drawing = false;
        }
    }

    private void EnsureSurface()
    {
        float scale = SizeScales[_sizeIndex];
        int n = Math.Min(720, (int)Math.Ceiling(204 * scale * _dpi));
        if (n == _side && _dc != IntPtr.Zero) return;

        ReleaseSurface();
        _side = n;
        _dc = CreateCompatibleDC(IntPtr.Zero);
        var hdr = new BitmapInfoHeader { Size = 40, Width = n, Height = -n, Planes = 1, Depth = 32 };
        _dib = CreateDIBSection(_dc, ref hdr, 0, out _dibPixels, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero) throw new Win32Exception();
        _previousBmp = SelectObject(_dc, _dib);
        _bitmap = new Bitmap(n, n, n * 4, PixelFormat.Format32bppPArgb, _dibPixels);
        _bmpGraphics = Graphics.FromImage(_bitmap);
        _bmpGraphics.SmoothingMode = SmoothingMode.AntiAlias;
        _bmpGraphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        _bmpGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    private unsafe void ClearDib()
    {
        if (_dibPixels == IntPtr.Zero || _side <= 0) return;
        int total = _side * _side;
        long* p = (long*)_dibPixels;
        int quads = total >> 1;
        while (quads >= 8)
        {
            p[0] = 0; p[1] = 0; p[2] = 0; p[3] = 0;
            p[4] = 0; p[5] = 0; p[6] = 0; p[7] = 0;
            p += 8;
            quads -= 8;
        }
        while (quads-- > 0) *p++ = 0;
        if ((total & 1) != 0) *(int*)p = 0;
    }

    private void ReleaseSurface()
    {
        _bmpGraphics?.Dispose();
        _bmpGraphics = null;
        _bitmap?.Dispose();
        _bitmap = null;
        if (_dc != IntPtr.Zero)
        {
            SelectObject(_dc, _previousBmp);
            DeleteObject(_dib);
            DeleteDC(_dc);
            _dc = IntPtr.Zero;
            _dib = IntPtr.Zero;
            _dibPixels = IntPtr.Zero;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            GuguCursorToys.Restore();
            UnregisterHotkey();
            _sounds.Dispose();
            _model?.Dispose();
            ReleaseSurface();
        }
        base.Dispose(disposing);
    }

    // Visual QA generator: renders a 4x4 turnaround + action + skin contact sheet PNG for inspection.
    public static unsafe void RenderQaContactSheet(string outputPngPath)
    {
        const int cell = 240;
        const int cols = 4;
        const int rows = 4;
        using var sheet = new Bitmap(cell * cols, cell * rows, PixelFormat.Format32bppArgb);
        using var sg = Graphics.FromImage(sheet);
        sg.SmoothingMode = SmoothingMode.AntiAlias;
        sg.Clear(Color.FromArgb(255, 226, 229, 235));

        var cases = new (string Label, int Skin, BeanPosture Pose)[]
        {
            // Row 1: 360 turnaround
            ("Front (0°)", BeanGuguModel.SkinClassic, BeanPosture.Standing(0.0)),
            ("3/4 Turn (40°)", BeanGuguModel.SkinClassic, BeanPosture.Standing(0.70)),
            ("Side (90°)", BeanGuguModel.SkinClassic, BeanPosture.Standing(1.57)),
            ("Back (180°)", BeanGuguModel.SkinClassic, BeanPosture.Standing(3.14)),

            // Row 2: Core interactions
            ("Waddle Walk", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.55), (ref BeanPosture p) => {
                p.Roll = 0.14; p.Pitch = 0.10; p.FootOffsetL = new Vec3(0, 3.8, 5.2); p.FootOffsetR = new Vec3(0, 0, -4.6);
                p.FlipperRaiseL = 0.55; p.FlipperSwingL = -0.45; p.FlipperRaiseR = 0.25; p.FlipperSwingR = 0.50; p.ScarfSwing = -0.75;
            })),
            ("Left Swat", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.22), (ref BeanPosture p) => {
                p.FlipperRaiseL = 1.05; p.FlipperSwingL = 1.08; p.SlapL = 0.85; p.Pitch = 0.15; p.Roll = -0.14;
            })),
            ("Both Swat", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.0), (ref BeanPosture p) => {
                p.FlipperRaiseL = 1.25; p.FlipperRaiseR = 1.25; p.FlipperSwingL = 0.95; p.FlipperSwingR = 0.95;
                p.SlapL = 0.9; p.SlapR = 0.9; p.Happy = 0.85; p.Offset = new Vec3(0, 7, 0);
            })),
            ("Drag Cookie", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.18), (ref BeanPosture p) => {
                p.CookieAmount = 1.0; p.CookieSpin = 0.4; p.FlipperRaiseL = 0.55; p.FlipperRaiseR = 0.45;
                p.FlipperSwingL = 0.98; p.FlipperSwingR = 0.90; p.Happy = 0.85; p.Blush = 0.78;
            })),

            // Row 3: Expressive states
            ("Roll Ball", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.35), (ref BeanPosture p) => {
                p.Pitch = 1.45; p.Pivot = 28; p.Offset = new Vec3(0, 12, 0); p.Squish = 0.88; p.Squeeze = 1.0;
            })),
            ("Volume GUGA!", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.15), (ref BeanPosture p) => {
                p.Look = new Vec3(0, -0.25, 0.05); p.MouthOpen = 0.95; p.FlipperRaiseL = 1.1; p.FlipperRaiseR = 1.1;
                p.CallAlpha = 1.0; p.Blush = 0.7;
            })),
            ("Pet Happy", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.15), (ref BeanPosture p) => {
                p.Happy = 1.0; p.Blush = 0.95; p.HeartsAlpha = 1.0; p.Look = new Vec3(0, -0.16, 0.16);
                p.FlipperRaiseL = 0.72; p.FlipperRaiseR = 0.72; p.Squish = 0.91;
            })),
            ("Dizzy Fall", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.22), (ref BeanPosture p) => {
                p.Pitch = -1.12; p.Pivot = 24; p.Dizzy = 1.0; p.StarsAlpha = 1.0; p.MouthOpen = 0.45;
                p.FlipperRaiseL = 1.1; p.FlipperRaiseR = 0.85; p.Phase = 0.3;
            })),

            // Row 4: Sleep & Skins
            ("Sleep Zzz", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.35), (ref BeanPosture p) => {
                p.Pitch = 0.28; p.Roll = 0.22; p.Squish = 0.86; p.EyeOpen = 0.05; p.SnoozeAlpha = 1.0; p.Phase = 0.5;
            })),
            ("Moonlight Skin", BeanGuguModel.SkinMoonlight, With(BeanPosture.Standing(-0.32), (ref BeanPosture p) => {
                p.Starry = 1.0; p.SpinnerAlpha = 0.95; p.FlipperRaiseL = 0.9;
            })),
            ("Sakura Skin", BeanGuguModel.SkinSakura, With(BeanPosture.Standing(0.30), (ref BeanPosture p) => {
                p.Happy = 0.9; p.Blush = 0.8; p.FlipperRaiseR = 0.85;
            })),
            ("Glacier Skin", BeanGuguModel.SkinGlacier, With(BeanPosture.Standing(-0.20), (ref BeanPosture p) => {
                p.Squeeze = 0.9; p.FlipperRaiseL = 0.65; p.FlipperRaiseR = 0.65;
            }))
        };

        using var model = new BeanGuguModel(2);
        using var font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var labelBg = new SolidBrush(Color.FromArgb(200, 32, 34, 42));
        using var labelFg = new SolidBrush(Color.White);
        using var gridPen = new Pen(Color.FromArgb(90, 150, 156, 168), 1f);
        int[] buf = new int[cell * cell];

        for (int idx = 0; idx < cases.Length; idx++)
        {
            var (label, skin, pose) = cases[idx];
            Array.Clear(buf, 0, buf.Length);
            fixed (int* pBuf = buf)
            {
                using var tmpBmp = new Bitmap(cell, cell, cell * 4, PixelFormat.Format32bppPArgb, (IntPtr)pBuf);
                using var tg = Graphics.FromImage(tmpBmp);
                tg.SmoothingMode = SmoothingMode.AntiAlias;
                model.DrawDirect((IntPtr)pBuf, cell, tg, cell * 0.5f, cell * 0.82f, 1.70f, skin, pose, 1.35);

                int col = idx % cols;
                int row = idx / cols;
                int ox = col * cell;
                int oy = row * cell;
                sg.DrawRectangle(gridPen, ox, oy, cell, cell);
                sg.DrawImageUnscaled(tmpBmp, ox, oy);
                sg.FillRectangle(labelBg, ox + 8, oy + 8, 124, 22);
                sg.DrawString(label, font, labelFg, ox + 14, oy + 11);
            }
        }

        string? dir = Path.GetDirectoryName(outputPngPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        sheet.Save(outputPngPath, ImageFormat.Png);
    }

    private delegate void Mutator(ref BeanPosture p);
    private static BeanPosture With(BeanPosture p, Mutator mutate)
    {
        mutate(ref p);
        return p;
    }
}
