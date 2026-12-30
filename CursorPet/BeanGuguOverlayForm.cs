using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GuguPet.CursorPet;

internal sealed class BeanOverlayConfig
{
    public bool FollowCursor { get; set; }
    public int ModelStyle { get; set; }
    public int Skin { get; set; }
    public double PetWidth { get; set; } = 180;
    public double Opacity { get; set; } = 1.0;
    public double AnimationSpeed { get; set; } = 1.0;
    public bool StayOnTop { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public bool GazeEnabled { get; set; } = true;
    public double GazeHoldSeconds { get; set; } = 1.5;
    public bool AutoIdleActions { get; set; } = true;
    public double IdleActionIntervalSeconds { get; set; } = 45;
    public bool AutoRoam { get; set; } = true;
    public double RoamSpeed { get; set; } = 72;
    public bool ChaseFastCursor { get; set; }
    public bool EdgeActionsEnabled { get; set; } = true;
    public bool WindowEdgePerchEnabled { get; set; } = true;
    public int Accessory { get; set; }
    public int SoundVolume { get; set; } = 35;
    public bool CookieDragEnabled { get; set; } = true;
    public bool HideFromCapture { get; set; }
    public int CursorToy { get; set; }
}

// Unified Win32 Layered 3D Pet Window supporting TWO seamlessly switchable modes:
//   1. Autonomous Desktop Pet Mode (FollowCursor = false, DEFAULT):
//      Pixel-accurate Alpha hit-testing (transparent areas click-through; body responds to grab/drag + inertia throw,
//      head-pat, belly-poke, right-click menu, file drag-and-drop to Codex, cookie drop, random roam, fast-cursor chase,
//      exposed screen-edge 3-pose sleep, system music sync, auto idle actions, gaze, and live status-bubble anchoring).
//   2. Cursor Companion Mode (FollowCursor = true):
//      Full click-through (WS_EX_TRANSPARENT) cursor pursuit, global click swats, cookie drag, wheel 360° roll,
//      shake spin/dizzy, hover-rub pet, rapid-click pout, volume-key GUGA!, and cursor toys.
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
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(RawInputDevice[] dev, uint n, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr h, uint command, byte[] data, ref uint size, uint header);

    private const int HotkeyToggleControlsId = 1;
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;

    private readonly BeanGuguController _controller = new();
    private readonly GuguSoundService _sounds;
    private readonly Random _audioRng = new();
    private string _lastAudioState = "";
    private double _next3DSleepSoundTime;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 14 };
    private readonly byte[] _rawBuf = new byte[64];
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _followCursorMenuItem;

    private BeanOverlayConfig _cfg = new();
    private IBeanRenderer? _model;
    private int _loadedStyle = -1;
    private int _modelDensity;
    private IntPtr _dc, _dib, _dibPixels, _previousBmp, _monitor;
    private Bitmap? _bitmap;
    private Graphics? _bmpGraphics;
    private int _side;
    private float _dpi = 1f;
    private float _lastUnit = 1.15f;
    private int _windowOriginX;
    private int _windowOriginY;
    private float _lastDrawY;
    private Rectangle _virtualArea;
    private Rectangle _currentWorkArea;
    private IReadOnlyList<DisplayEdge>? _currentExposedEdges;

    private bool _active;
    private bool _paused;
    private bool _ready;
    private bool _drawing;
    private bool _hotkeyRegistered;
    private bool _rawInputRegistered;
    private string _aiState = "idle";
    private bool _musicPlaying;

    // Global cursor-follow tracking
    private int _wheelAccum;
    private int _priorButtons;
    private int _priorVol;
    private double _lastTickTime;
    private double _lastVolTime = -1;
    private double _nextRaiseTime;
    private Point _globalDragAnchor;
    private bool _globalDragging;
    private string _pendingDemo = "";

    // Direct autonomous pet window interaction state
    private bool _isHovered;
    private bool _pendingHoverEnter;
    private bool _pendingHeadPat;
    private bool _pendingBellyPoke;
    private bool _pendingDirectClick;
    private bool _petPointerDown;
    private bool _draggingPet;
    private Point _petDragStartCursor;
    private Point _petDragLastCursor;
    private double _petDragStartX, _petDragStartY;
    private double _petDragTargetX, _petDragTargetY;
    private double _petDragVelX, _petDragVelY;
    private readonly Stopwatch _petDragClock = new();
    private int _petDownLocalY;
    private int _petClickCount;
    private bool _pendingThrow;
    private double _pendingThrowVx, _pendingThrowVy;

    // Saved initial position & throttled position notifications
    private double? _savedInitialWpfLeft;
    private double? _savedInitialWpfTop;
    private double _lastReportedX = double.NaN, _lastReportedY = double.NaN;
    private double _lastAnchorNotifyTime;
    private double _lastFgPollTime;
    private ForegroundWindowInfo _fgWindow;
    private string? _pomodoroBadgeText;
    private bool _pomodoroIsBreak;

    public event EventHandler? ToggleControlPanelRequested;
    public event EventHandler? NewCodexTaskRequested;
    public event EventHandler? OpenDshRequested;
    public event EventHandler? OpenAntigravityRequested;
    public event EventHandler? PomodoroToggleRequested;
    public event Action<IReadOnlyList<string>>? FilesDropped;
    public event EventHandler<bool>? FollowCursorToggledRequested;
    public event EventHandler? PositionChanged;
    public event EventHandler? AnchorMoved;

    public bool IsActive => _active;
    public bool IsPaused => _paused;
    public bool FollowCursor => _cfg.FollowCursor;
    public int ModelStyle => _cfg.ModelStyle;
    public int Skin => _cfg.Skin;
    public int SoundVolume => _sounds.Volume;

    public BeanGuguOverlayForm(GuguSoundService sounds)
    {
        _sounds = sounds;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(-20000, -20000, 1, 1);
        AutoScaleMode = AutoScaleMode.None;
        AllowDrop = true;
        Text = "GuguPet 3D";

        _contextMenu = new ContextMenuStrip();
        _contextMenu.Items.Add(LocalizationService.T("新建 Codex 任务"), null, (_, _) => NewCodexTaskRequested?.Invoke(this, EventArgs.Empty));
        _contextMenu.Items.Add(LocalizationService.T("打开 DSH"), null, (_, _) => OpenDshRequested?.Invoke(this, EventArgs.Empty));
        _contextMenu.Items.Add(LocalizationService.T("打开 Antigravity"), null, (_, _) => OpenAntigravityRequested?.Invoke(this, EventArgs.Empty));
        _contextMenu.Items.Add(LocalizationService.T("投喂饼干"), null, (_, _) => TriggerDemoAction("cookie"));
        _contextMenu.Items.Add(LocalizationService.T("开始 / 暂停番茄钟"), null, (_, _) => PomodoroToggleRequested?.Invoke(this, EventArgs.Empty));
        _contextMenu.Items.Add(new ToolStripSeparator());
        _followCursorMenuItem = new ToolStripMenuItem(LocalizationService.T("持续跟随光标（点击穿透）")) { CheckOnClick = false };
        _followCursorMenuItem.Click += (_, _) => FollowCursorToggledRequested?.Invoke(this, !_cfg.FollowCursor);
        _contextMenu.Items.Add(_followCursorMenuItem);
        _contextMenu.Items.Add(LocalizationService.T("打开控制台 (Alt+P)"), null, (_, _) => ToggleControlPanelRequested?.Invoke(this, EventArgs.Empty));

        MouseEnter += OnPetMouseEnter;
        MouseLeave += OnPetMouseLeave;
        MouseDown += OnPetMouseDown;
        MouseMove += OnPetMouseMove;
        MouseUp += OnPetMouseUp;
        DragEnter += OnPetDragEnter;
        DragOver += OnPetDragEnter;
        DragDrop += OnPetDragDrop;

        _timer.Tick += OnTick;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE (+ WS_EX_TRANSPARENT dynamically when FollowCursor is ON)
            cp.ExStyle |= 0x80000 | 0x80 | 0x08000000;
            if (_cfg.FollowCursor) cp.ExStyle |= WsExTransparent;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override unsafe void WndProc(ref Message m)
    {
        if (m.Msg == 0x00FF) // WM_INPUT
            ReadRawWheel(m.LParam);
        if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyToggleControlsId) // WM_HOTKEY (Alt+P)
        {
            ToggleControlPanelRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (m.Msg == 0x0021) // WM_MOUSEACTIVATE -> MA_NOACTIVATE (never steal keyboard focus from user's IDE!)
        {
            m.Result = new IntPtr(3);
            return;
        }
        if (m.Msg == 0x0084) // WM_NCHITTEST -> O(1) pixel-accurate Alpha hit-testing in Autonomous mode!
        {
            if (_cfg.FollowCursor || _dibPixels == IntPtr.Zero || _side <= 0)
            {
                m.Result = new IntPtr(-1); // HTTRANSPARENT
                return;
            }
            if (_draggingPet || _petPointerDown)
            {
                m.Result = new IntPtr(1); // HTCLIENT
                return;
            }
            long lp = m.LParam.ToInt64();
            int sx = unchecked((short)(lp & 0xFFFF));
            int sy = unchecked((short)((lp >> 16) & 0xFFFF));
            int lx = sx - _windowOriginX;
            int ly = sy - _windowOriginY;
            if ((uint)lx < (uint)_side && (uint)ly < (uint)_side)
            {
                int pixel = ((int*)_dibPixels)[ly * _side + lx];
                if (((pixel >> 24) & 0xFF) > 20)
                {
                    m.Result = new IntPtr(1); // HTCLIENT
                    return;
                }
            }
            m.Result = new IntPtr(-1); // HTTRANSPARENT
            return;
        }
        base.WndProc(ref m);
    }

    public void SetInitialSavedPosition(double? wpfLeft, double? wpfTop)
    {
        _savedInitialWpfLeft = wpfLeft;
        _savedInitialWpfTop = wpfTop;
    }

    public (double Left, double Top)? GetSavedWpfTopLeft()
    {
        if (!_ready || _cfg.FollowCursor || _dpi <= 0) return null;
        double left = (_virtualArea.X + _controller.X - 30.0 * _lastUnit) / _dpi;
        double top = (_virtualArea.Y + _controller.Y - 78.0 * _lastUnit) / _dpi;
        if (!double.IsFinite(left) || !double.IsFinite(top)) return null;
        return (left, top);
    }

    public (System.Windows.Rect PetRect, System.Windows.Rect WorkArea)? GetWpfAnchor()
    {
        if (!_active || _paused || !_ready || _cfg.FollowCursor || _dpi <= 0)
            return null;

        double invDpi = 1.0 / _dpi;
        double pxLeft = _virtualArea.X + _controller.X - 30.0 * _lastUnit;
        double pxTop = _virtualArea.Y + _controller.Y - 78.0 * _lastUnit;
        double pxW = 60.0 * _lastUnit;
        double pxH = 84.0 * _lastUnit;

        var petRect = new System.Windows.Rect(pxLeft * invDpi, pxTop * invDpi, pxW * invDpi, pxH * invDpi);
        var wa = _currentWorkArea.Width > 20 ? _currentWorkArea : Screen.PrimaryScreen!.WorkingArea;
        var workRect = new System.Windows.Rect(wa.Left * invDpi, wa.Top * invDpi, wa.Width * invDpi, wa.Height * invDpi);
        return (petRect, workRect);
    }

    public void ApplyConfig(BeanOverlayConfig cfg)
    {
        bool sizeChanged = Math.Abs(cfg.PetWidth - _cfg.PetWidth) > 0.5;
        bool followChanged = cfg.FollowCursor != _cfg.FollowCursor;
        bool topChanged = cfg.StayOnTop != _cfg.StayOnTop;

        _cfg = new BeanOverlayConfig
        {
            FollowCursor = cfg.FollowCursor,
            ModelStyle = Math.Clamp(cfg.ModelStyle, 0, BeanGuguModel.StyleCount - 1),
            Skin = Math.Clamp(cfg.Skin, 0, BeanGuguModel.SkinCount - 1),
            PetWidth = Math.Clamp(cfg.PetWidth, 80, 448),
            Opacity = Math.Clamp(cfg.Opacity, 0.2, 1.0),
            AnimationSpeed = Math.Clamp(cfg.AnimationSpeed, 0.25, 3.0),
            StayOnTop = cfg.StayOnTop,
            ReducedMotion = cfg.ReducedMotion,
            GazeEnabled = cfg.GazeEnabled,
            GazeHoldSeconds = Math.Clamp(cfg.GazeHoldSeconds, 0.4, 4.0),
            AutoIdleActions = cfg.AutoIdleActions,
            IdleActionIntervalSeconds = Math.Clamp(cfg.IdleActionIntervalSeconds, 15, 300),
            AutoRoam = cfg.AutoRoam,
            RoamSpeed = Math.Clamp(cfg.RoamSpeed, 30, 180),
            ChaseFastCursor = cfg.ChaseFastCursor,
            EdgeActionsEnabled = cfg.EdgeActionsEnabled,
            WindowEdgePerchEnabled = cfg.WindowEdgePerchEnabled,
            Accessory = Math.Clamp(cfg.Accessory, 0, BeanGuguModel.AccessoryCount - 1),
            SoundVolume = Math.Clamp(cfg.SoundVolume, 0, 100),
            CookieDragEnabled = cfg.CookieDragEnabled,
            HideFromCapture = cfg.HideFromCapture,
            CursorToy = Math.Clamp(cfg.CursorToy, 0, GuguCursorToys.Count - 1)
        };

        _followCursorMenuItem.Checked = _cfg.FollowCursor;
        if (sizeChanged) _ready = false;

        if (_active)
        {
            ApplyInteractionStyle();
            ApplyCaptureAffinity();
            ApplyCursorToy();
            if (topChanged) ApplyTopMost();
            if (followChanged) AnchorMoved?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetAiState(string state) => _aiState = state ?? "idle";

    public void SetMusicPlayback(bool isPlaying) => _musicPlaying = isPlaying;

    public void SetPomodoroDisplay(string? badgeText, bool isBreak)
    {
        _pomodoroBadgeText = badgeText;
        _pomodoroIsBreak = isBreak;
    }

    public void AcknowledgeProgress(double wpfScreenX, double wpfScreenY)
    {
        if (!_active || _paused || _cfg.FollowCursor) return;
        double physX = wpfScreenX * _dpi - _virtualArea.X;
        double physY = wpfScreenY * _dpi - _virtualArea.Y;
        _controller.AcknowledgeProgress(physX, physY);
    }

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
            ApplyInteractionStyle();
            ApplyCaptureAffinity();
            ApplyTopMost();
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

    private void ApplyInteractionStyle()
    {
        if (!IsHandleCreated) return;
        int ex = GetWindowLong(Handle, GwlExStyle);
        int desired = _cfg.FollowCursor ? (ex | WsExTransparent) : (ex & ~WsExTransparent);
        if (desired != ex)
        {
            SetWindowLong(Handle, GwlExStyle, desired);
            SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027);
        }
        AllowDrop = !_cfg.FollowCursor;
    }

    private void ApplyTopMost()
    {
        if (!IsHandleCreated) return;
        TopMost = _cfg.StayOnTop;
        SetWindowPos(Handle, _cfg.StayOnTop ? new IntPtr(-1) : new IntPtr(-2), 0, 0, 0, 0, 0x0013);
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
            _hotkeyRegistered = RegisterHotKey(Handle, HotkeyToggleControlsId, 0x0001, 0x50); // Alt + P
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
        SetWindowDisplayAffinity(Handle, _cfg.HideFromCapture ? 0x11u : 0x00u);
    }

    private void ApplyCursorToy()
    {
        if (!_active || _paused || !_cfg.FollowCursor || _cfg.CursorToy == GuguCursorToys.Default)
        {
            GuguCursorToys.Restore();
            return;
        }
        if (!GuguCursorToys.Apply(_cfg.CursorToy))
        {
            _cfg.CursorToy = GuguCursorToys.Default;
            GuguCursorToys.Restore();
        }
    }

    // --- Direct Mouse & Drag-Drop Handlers (Autonomous Mode!) ---
    private void OnPetMouseEnter(object? sender, EventArgs e)
    {
        if (_cfg.FollowCursor) return;
        _isHovered = true;
        if (!_draggingPet) _pendingHoverEnter = true;
        if (_timer.Interval > 14) _timer.Interval = 14;
    }

    private void OnPetMouseLeave(object? sender, EventArgs e)
    {
        _isHovered = false;
    }

    private void OnPetMouseDown(object? sender, MouseEventArgs e)
    {
        if (_cfg.FollowCursor) return;
        if (e.Button == MouseButtons.Middle && IsKeyDown(0x12))
        {
            ToggleControlPanelRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        _petPointerDown = true;
        _draggingPet = false;
        _petDragStartCursor = Cursor.Position;
        _petDragLastCursor = _petDragStartCursor;
        _petDragStartX = _controller.X;
        _petDragStartY = _controller.Y;
        _petDragTargetX = _controller.X;
        _petDragTargetY = _controller.Y;
        _petDragVelX = 0;
        _petDragVelY = 0;
        _petDownLocalY = e.Y;
        _petClickCount = e.Clicks;
        _petDragClock.Restart();
        Capture = true;
        if (_timer.Interval > 14) _timer.Interval = 14;
    }

    private void OnPetMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_petPointerDown || _cfg.FollowCursor) return;
        var cur = Cursor.Position;
        int dx = cur.X - _petDragStartCursor.X;
        int dy = cur.Y - _petDragStartCursor.Y;
        if (!_draggingPet && dx * dx + dy * dy < 36) return;

        _draggingPet = true;
        _petDragTargetX = _petDragStartX + dx;
        _petDragTargetY = _petDragStartY + dy;

        double elapsed = _petDragClock.Elapsed.TotalSeconds;
        if (elapsed >= 0.008)
        {
            double vx = (cur.X - _petDragLastCursor.X) / elapsed;
            double vy = (cur.Y - _petDragLastCursor.Y) / elapsed;
            _petDragVelX = _petDragVelX * 0.55 + vx * 0.45;
            _petDragVelY = _petDragVelY * 0.55 + vy * 0.45;
            _petDragLastCursor = cur;
            _petDragClock.Restart();
        }
    }

    private void OnPetMouseUp(object? sender, MouseEventArgs e)
    {
        if (_cfg.FollowCursor) return;
        if (e.Button == MouseButtons.Right)
        {
            _sounds.Play("click_tap");
            _followCursorMenuItem.Checked = _cfg.FollowCursor;
            _contextMenu.Show(Cursor.Position);
            return;
        }
        if (e.Button != MouseButtons.Left || !_petPointerDown) return;

        bool wasDragging = _draggingPet;
        _petPointerDown = false;
        _draggingPet = false;
        Capture = false;

        if (wasDragging)
        {
            double speed = Math.Sqrt(_petDragVelX * _petDragVelX + _petDragVelY * _petDragVelY);
            if (speed >= 80.0)
            {
                _pendingThrow = true;
                _pendingThrowVx = _petDragVelX;
                _pendingThrowVy = _petDragVelY;
                _sounds.Play("jump");
            }
            else
            {
                _sounds.Play("land");
                PositionChanged?.Invoke(this, EventArgs.Empty);
                AnchorMoved?.Invoke(this, EventArgs.Empty);
            }
        }
        else
        {
            _pendingDirectClick = true;
            // Upper half of Gugu -> head pat; lower half double-click -> belly poke (exact classic 2D feel!)
            if (_petDownLocalY <= _lastDrawY - 36f * _lastUnit)
                _pendingHeadPat = true;
            else if (_petClickCount >= 2)
                _pendingBellyPoke = true;
            else
                _sounds.Play("click_pat");
        }
    }

    private void OnPetDragEnter(object? sender, DragEventArgs e)
    {
        if (_cfg.FollowCursor || e.Data is null)
        {
            e.Effect = DragDropEffects.None;
            return;
        }
        e.Effect = e.Data.GetDataPresent("GuguPet.Cookie") || e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void OnPetDragDrop(object? sender, DragEventArgs e)
    {
        if (_cfg.FollowCursor || e.Data is null) return;
        if (e.Data.GetDataPresent("GuguPet.Cookie"))
        {
            TriggerDemoAction("cookie");
            return;
        }
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            FilesDropped?.Invoke(files);
            TriggerDemoAction("celebrate-cheer");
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
            if (_cfg.FollowCursor && !cursorVisible)
            {
                if (Visible) Hide();
                _ready = false;
                _sounds.Stop();
                _timer.Interval = 80;
                return;
            }
            Point cursorPos = cursorVisible ? ci.Pos : Cursor.Position;

            double now = _clock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - _lastTickTime, 0.001, 0.05);
            _lastTickTime = now;

            // Resolve active monitor from pet location (Autonomous) or cursor (FollowCursor)
            Point monAnchor = _ready && !_cfg.FollowCursor
                ? new Point((int)Math.Round(_virtualArea.X + _controller.X), (int)Math.Round(_virtualArea.Y + _controller.Y))
                : cursorPos;
            IntPtr mon = MonitorFromPoint(monAnchor, 2);
            bool reset = !_ready || (_cfg.FollowCursor && mon != _monitor);
            if (reset || mon != _monitor)
            {
                _monitor = mon;
                _virtualArea = SystemInformation.VirtualScreen;
                _dpi = GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 ? dx / 96f : 1f;
                var (wa, exposed) = DisplayGeometry.ForPhysicalPoint(monAnchor);
                _currentWorkArea = wa;
                _currentExposedEdges = exposed;
                EnsureSurface();

                if (!_ready && !_cfg.FollowCursor && _savedInitialWpfLeft.HasValue && _savedInitialWpfTop.HasValue)
                {
                    float initScale = (float)Math.Clamp(_cfg.PetWidth / 156.0, 0.50, 2.90);
                    float initUnit = initScale * _dpi;
                    double px = _savedInitialWpfLeft.Value * _dpi + 30.0 * initUnit - _virtualArea.X;
                    double py = _savedInitialWpfTop.Value * _dpi + 78.0 * initUnit - _virtualArea.Y;
                    double wL = wa.Left - _virtualArea.X, wT = wa.Top - _virtualArea.Y;
                    double wR = wa.Right - _virtualArea.X, wB = wa.Bottom - _virtualArea.Y;
                    px = Math.Clamp(px, wL + 34 * initUnit, Math.Max(wL + 34 * initUnit, wR - 34 * initUnit));
                    py = Math.Clamp(py, wT + 78 * initUnit, Math.Max(wT + 78 * initUnit, wB - 16 * initUnit));
                    _controller.SetPosition(px, py);
                    _savedInitialWpfLeft = null;
                    _savedInitialWpfTop = null;
                }
                _ready = true;
            }
            else if (!_cfg.FollowCursor)
            {
                var (wa, exposed) = DisplayGeometry.ForPhysicalPoint(monAnchor);
                _currentWorkArea = wa;
                _currentExposedEdges = exposed;
            }

            // Global input polling (only trigger global click swats / global cookie drag in FollowCursor mode!)
            int edge = 0;
            if (_cfg.FollowCursor)
            {
                int buttons = (IsKeyDown(0x01) ? 1 : 0) | (IsKeyDown(0x02) ? 2 : 0) | (IsKeyDown(0x04) ? 4 : 0);
                edge = buttons & ~_priorButtons;
                _priorButtons = buttons;

                if ((edge & 4) != 0 && IsKeyDown(0x12)) // Alt + Middle Click toggles Control Panel
                {
                    ToggleControlPanelRequested?.Invoke(this, EventArgs.Empty);
                    _wheelAccum = 0;
                    return;
                }

                if ((edge & 1) != 0) _globalDragAnchor = cursorPos;
                if ((buttons & 1) == 0) _globalDragging = false;
                else if (Math.Abs(cursorPos.X - _globalDragAnchor.X) + Math.Abs(cursorPos.Y - _globalDragAnchor.Y) > 9 * _dpi)
                    _globalDragging = true;
            }
            else
            {
                _priorButtons = 0;
                _globalDragging = false;
            }

            int vol = IsKeyDown(0xAF) ? 1 : IsKeyDown(0xAE) ? -1 : IsKeyDown(0xAD) ? -2 : 0;
            int volTrigger = 0;
            if (vol != 0 && (_priorVol != vol || now - _lastVolTime > 0.28))
            {
                volTrigger = vol;
                _lastVolTime = now;
            }
            _priorVol = vol;

            float scale = (float)Math.Clamp(_cfg.PetWidth / 156.0, 0.50, 2.90);
            float unit = scale * _dpi;
            _lastUnit = unit;

            // Gently track foreground active window in Autonomous mode (60Hz when actively perched, ~7Hz when idle)
            if (!_cfg.FollowCursor && (_cfg.WindowEdgePerchEnabled || _controller.TrackedWindowHandle != IntPtr.Zero ||
                _pendingDemo is "window-perch" or "window-peek"))
            {
                var tracked = _controller.TrackedWindowHandle;
                if (tracked != IntPtr.Zero)
                {
                    if (!ForegroundWindowTracker.TryTrackWindow(tracked, _currentWorkArea, out _fgWindow))
                        _fgWindow = default;
                }
                else if (now - _lastFgPollTime >= 0.15 || _pendingDemo is "window-perch" or "window-peek")
                {
                    _lastFgPollTime = now;
                    _fgWindow = ForegroundWindowTracker.GetForegroundTarget(_currentWorkArea);
                }
            }
            else
            {
                _fgWindow = default;
            }

            var frame = new BeanFrameInput
            {
                Time = now,
                Dt = dt,
                PointerX = cursorPos.X - _virtualArea.X,
                PointerY = cursorPos.Y - _virtualArea.Y,
                AreaWidth = _virtualArea.Width,
                AreaHeight = _virtualArea.Height,
                Unit = unit,
                FollowCursor = _cfg.FollowCursor,
                WorkLeft = _currentWorkArea.Left - _virtualArea.X,
                WorkTop = _currentWorkArea.Top - _virtualArea.Y,
                WorkRight = _currentWorkArea.Right - _virtualArea.X,
                WorkBottom = _currentWorkArea.Bottom - _virtualArea.Y,
                ExposedEdges = _currentExposedEdges,
                GazeEnabled = _cfg.GazeEnabled,
                GazeHoldSeconds = _cfg.GazeHoldSeconds,
                AutoIdleActions = _cfg.AutoIdleActions,
                IdleActionIntervalSeconds = _cfg.IdleActionIntervalSeconds,
                AutoRoam = _cfg.AutoRoam,
                RoamSpeed = _cfg.RoamSpeed * _dpi,
                ChaseFastCursor = _cfg.ChaseFastCursor,
                EdgeActionsEnabled = _cfg.EdgeActionsEnabled,
                WindowEdgePerchEnabled = _cfg.WindowEdgePerchEnabled,
                HasForegroundWindow = _fgWindow.IsValid,
                ForegroundWindowHandle = _fgWindow.Handle,
                FgLeft = _fgWindow.Bounds.Left - _virtualArea.X,
                FgTop = _fgWindow.Bounds.Top - _virtualArea.Y,
                FgRight = _fgWindow.Bounds.Right - _virtualArea.X,
                FgBottom = _fgWindow.Bounds.Bottom - _virtualArea.Y,
                Accessory = _cfg.Accessory,
                PomodoroBadgeText = _pomodoroBadgeText,
                PomodoroIsBreak = _pomodoroIsBreak,
                MusicPlaying = _musicPlaying,
                AnimationSpeed = _cfg.AnimationSpeed,
                ReducedMotion = _cfg.ReducedMotion,
                Press = _cfg.FollowCursor ? (edge >= 3 ? 3 : edge) : 0,
                Scroll = _wheelAccum,
                Volume = volTrigger,
                Grab = _cfg.FollowCursor && _globalDragging && _cfg.CookieDragEnabled,
                Busy = cursorVisible && (ci.Cursor == Cursors.WaitCursor.Handle || ci.Cursor == Cursors.AppStarting.Handle),
                Reset = reset,
                IsHovered = _isHovered,
                HoverEnter = _pendingHoverEnter,
                DirectHeadPat = _pendingHeadPat,
                DirectBellyPoke = _pendingBellyPoke,
                DirectClickOnPet = _pendingDirectClick,
                IsBeingDragged = _draggingPet,
                DragPosX = _petDragTargetX,
                DragPosY = _petDragTargetY,
                DragVelX = _petDragVelX,
                StartThrow = _pendingThrow,
                ThrowVelX = _pendingThrowVx,
                ThrowVelY = _pendingThrowVy,
                DemoAction = _pendingDemo,
                AiState = _aiState
            };
            _wheelAccum = 0;
            _pendingDemo = "";
            _pendingHoverEnter = false;
            _pendingHeadPat = false;
            _pendingBellyPoke = false;
            _pendingDirectClick = false;
            _pendingThrow = false;

            _controller.Step(frame);
            Dispatch3DSounds(
                _controller.State,
                now,
                _controller.HitEvent,
                _controller.VoiceEvent,
                _controller.JumpEvent,
                _controller.LandEvent);

            int needDensity = unit > 1.75f ? 3 : 2;
            bool needRebuild = _model is null || _loadedStyle != _cfg.ModelStyle ||
                               (_cfg.ModelStyle == BeanGuguModel.StyleParametric && needDensity != _modelDensity);
            if (needRebuild)
            {
                _model?.Dispose();
                _model = _cfg.ModelStyle == BeanGuguModel.StyleClay
                    ? new ClayGuguModel()
                    : new BeanGuguModel(needDensity);
                _loadedStyle = _cfg.ModelStyle;
                _modelDensity = needDensity;
            }

            int ox = (int)Math.Round(_controller.X - _side * 0.5);
            int oy = (int)Math.Round(_controller.Y - _side * 0.72);
            float drawX = (float)(_controller.X - ox);
            float drawY = (float)(_controller.Y - oy);
            _windowOriginX = _virtualArea.X + ox;
            _windowOriginY = _virtualArea.Y + oy;
            _lastDrawY = drawY;

            ClearDib();
            _model!.DrawDirect(_dibPixels, _side, _bmpGraphics!, drawX, drawY, unit, _cfg.Skin, _controller.Posture, now);

            var origin = new Point(_windowOriginX, _windowOriginY);
            var size = new Size(_side, _side);
            var src = Point.Empty;
            byte opacityByte = (byte)Math.Clamp(Math.Round(_cfg.Opacity * 255.0), 40, 255);
            var blend = new BlendFunction { Opacity = opacityByte, Alpha = 1 };
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref origin, ref size, _dc, ref src, 0, ref blend, 2);

            if (!Visible) Show();

            // Notify status bubbles when Autonomous 3D Gugu moves across desktop
            if (!_cfg.FollowCursor && (double.IsNaN(_lastReportedX) ||
                Math.Abs(_controller.X - _lastReportedX) > 2.0 || Math.Abs(_controller.Y - _lastReportedY) > 2.0))
            {
                if (now - _lastAnchorNotifyTime > 0.032)
                {
                    _lastReportedX = _controller.X;
                    _lastReportedY = _controller.Y;
                    _lastAnchorNotifyTime = now;
                    AnchorMoved?.Invoke(this, EventArgs.Empty);
                    if (!_draggingPet) PositionChanged?.Invoke(this, EventArgs.Empty);
                }
            }

            if (_cfg.StayOnTop && now > _nextRaiseTime && _controller.State != "roll" && !_contextMenu.Visible)
            {
                SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
                _nextRaiseTime = now + 3.0;
            }

            bool calm = _controller.State is "idle" or "sit" && !_controller.IsAutonomousMoving &&
                        frame.Press == 0 && frame.Scroll == 0 && !frame.Grab && !_draggingPet && !_musicPlaying;
            _timer.Interval = _controller.State is "sleep" or "sleep-side" or "sleep-prone" or "sleep-supine"
                ? 45
                : calm ? 22 : 14;
        }
        catch (Win32Exception) { }
        finally
        {
            _drawing = false;
        }
    }

    private void EnsureSurface()
    {
        float scale = (float)Math.Clamp(_cfg.PetWidth / 156.0, 0.50, 2.90);
        int n = Math.Clamp((int)Math.Ceiling(216 * scale * _dpi), 150, 760);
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
            _contextMenu.Dispose();
            GuguCursorToys.Restore();
            UnregisterHotkey();
            _sounds.Stop();
            _model?.Dispose();
            ReleaseSurface();
        }
        base.Dispose(disposing);
    }

    private void Dispatch3DSounds(string state, double now, int hitEvent, bool voiceEvent, bool jumpEvent, bool landEvent)
    {
        if (!string.Equals(state, _lastAudioState, StringComparison.OrdinalIgnoreCase))
        {
            _lastAudioState = state;
            switch (state.ToLowerInvariant())
            {
                case "head-pat":
                case "pet":
                case "purrspin":
                case "laugh":
                case "squeeze":
                    _sounds.Play("head_pat");
                    break;
                case "belly-poke":
                    _sounds.Play("belly_poke");
                    break;
                case "cookie":
                case "cookie-toss":
                    _sounds.Play("cookie_eat");
                    break;
                case "dragcookie":
                    _sounds.Play("drag_cookie");
                    break;
                case "drag":
                    _sounds.Play("pet_drag");
                    break;
                case "swatl":
                    _sounds.Play("click_pat");
                    break;
                case "swatr":
                    _sounds.Play("click_tap");
                    break;
                case "swatboth":
                    _sounds.Play("click_both");
                    break;
                case "jumping":
                case "window-perch":
                case "window-peek":
                    _sounds.Play("jump");
                    break;
                case "pout":
                    _sounds.Play("angry_pout");
                    break;
                case "dizzyfall":
                    _sounds.Play("dizzy");
                    break;
                case "roll":
                    _sounds.Play("roll");
                    break;
                case "call":
                case "waving":
                    _sounds.Play("guga_call");
                    break;
                case "stretch":
                case "drink":
                    _sounds.Play("stretch_yawn");
                    break;
                case "guitar":
                    _sounds.Play("music_guitar");
                    break;
                case "drums":
                    _sounds.Play("music_drums");
                    break;
                case "celebrate-cheer":
                case "celebrate-clap":
                case "celebrate-dance":
                case "celebrate-confetti":
                case "celebrate-fireworks":
                    _sounds.Play("task_complete");
                    break;
                case "waiting-sign":
                case "needs-input":
                    _sounds.Play("task_waiting");
                    break;
                case "deadpan":
                    _sounds.Play("task_interrupted");
                    break;
                case "whimper":
                case "petrify":
                    _sounds.Play("task_failed");
                    break;
                case "sleep":
                case "sleep-side":
                case "sleep-prone":
                case "sleep-supine":
                    _next3DSleepSoundTime = now + 2.0 + _audioRng.NextDouble() * 1.5;
                    break;
            }
        }

        if (state is "sleep" or "sleep-side" or "sleep-prone" or "sleep-supine" && now >= _next3DSleepSoundTime)
        {
            _next3DSleepSoundTime = now + 12.5 + _audioRng.NextDouble() * 7.5;
            string sleepCue = _sounds.HasEvent("sleep_breath") && _audioRng.Next(100) >= 30
                ? "sleep_breath"
                : "sleep_snore";
            _sounds.Play(sleepCue);
        }

        if (jumpEvent) _sounds.Play("jump");
        if (landEvent) _sounds.Play("land");
        if (voiceEvent) _sounds.Play("guga_call");
        if (hitEvent == 1) _sounds.Play("click_pat");
        else if (hitEvent == 2) _sounds.Play("click_tap");
        else if (hitEvent == 3) _sounds.Play("click_both");
    }

    // Visual QA generator: renders a 4x4 turnaround + action + skin contact sheet PNG for inspection.
    public static unsafe void RenderQaContactSheet(string outputPngPath, int modelStyle = BeanGuguModel.StyleParametric)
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
            ("Front (0°)", BeanGuguModel.SkinClassic, BeanPosture.Standing(0.0)),
            ("3/4 Turn (40°)", BeanGuguModel.SkinClassic, BeanPosture.Standing(0.70)),
            ("Side (90°)", BeanGuguModel.SkinClassic, BeanPosture.Standing(1.57)),
            ("Back (180°)", BeanGuguModel.SkinClassic, BeanPosture.Standing(3.14)),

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

            ("Roll Ball", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.35), (ref BeanPosture p) => {
                p.Pitch = 1.45; p.Pivot = 28; p.Offset = new Vec3(0, 12, 0); p.Squish = 0.88; p.Squeeze = 1.0;
            })),
            ("Volume GUGA!", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.15), (ref BeanPosture p) => {
                p.Look = new Vec3(0, -0.25, 0.05); p.MouthOpen = 0.95; p.FlipperRaiseL = 1.1; p.FlipperRaiseR = 1.1;
                p.CallAlpha = 1.0; p.Blush = 0.7;
            })),
            ("Pet Happy", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.15), (ref BeanPosture p) => {
                p.Laugh = 1.0; p.Happy = 1.0; p.Blush = 0.95; p.HeartsAlpha = 1.0; p.Look = new Vec3(0, -0.16, 0.16);
                p.FlipperRaiseL = 0.72; p.FlipperRaiseR = 0.72; p.Squish = 0.91;
            })),
            ("Dizzy Fall", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.22), (ref BeanPosture p) => {
                p.Pitch = -1.12; p.Pivot = 24; p.Dizzy = 1.0; p.StarsAlpha = 1.0; p.MouthOpen = 0.45;
                p.FlipperRaiseL = 1.1; p.FlipperRaiseR = 0.85; p.Phase = 0.3;
            })),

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

        RenderGrid(outputPngPath, modelStyle, cell, cols, rows, 1.70f, cases);
    }

    // Dedicated 2x4 High-Res Expression Showcase QA Sheet matching the official Gugu character card!
    public static unsafe void RenderExpressionQaSheet(string outputPngPath, int modelStyle = BeanGuguModel.StyleClay)
    {
        var cases = new (string Label, int Skin, BeanPosture Pose)[]
        {
            ("1. Default Smile", BeanGuguModel.SkinClassic, BeanPosture.Standing(0.0)),
            ("2. Joyful Laugh", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.05), (ref BeanPosture p) => {
                p.Laugh = 1.0; p.Happy = 1.0; p.Blush = 0.95; p.HeartsAlpha = 1.0;
                p.FlipperRaiseL = 0.95; p.FlipperRaiseR = 0.95; p.Offset = new Vec3(0, 5, 0);
            })),
            ("3. >< Cat Mouth", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.04), (ref BeanPosture p) => {
                p.Squeeze = 1.0; p.Blush = 0.72; p.Roll = 0.08;
                p.FlipperRaiseL = 0.85; p.FlipperRaiseR = 0.85; p.FlipperSwingL = 0.5; p.FlipperSwingR = 0.5;
            })),
            ("4. Deadpan Dots", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.0), (ref BeanPosture p) => {
                p.Deadpan = 1.0; p.Blush = 0.0; p.Squish = 0.94;
            })),
            ("5. Angry Pout", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.04), (ref BeanPosture p) => {
                p.Pout = 1.0; p.Blush = 1.0; p.AngerAlpha = 1.0; p.Roll = -0.06;
                p.FlipperRaiseL = 0.82; p.FlipperRaiseR = 0.82; p.FootOffsetL = new Vec3(0, 3.2, 0);
            })),
            ("6. Teary Whimper", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.04), (ref BeanPosture p) => {
                p.Whimper = 1.0; p.TearAlpha = 1.0; p.Blush = 0.88; p.Pitch = 0.10;
                p.FlipperRaiseL = 0.52; p.FlipperRaiseR = 0.52; p.FlipperSwingL = 0.7; p.FlipperSwingR = 0.7;
            })),
            ("7. Starry AI Work", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.06), (ref BeanPosture p) => {
                p.Starry = 1.0; p.SpinnerAlpha = 1.0; p.FlipperRaiseL = 0.78;
            })),
            ("8. Volume GUGA!", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.05), (ref BeanPosture p) => {
                p.MouthOpen = 0.95; p.CallAlpha = 1.0; p.Blush = 0.7;
                p.FlipperRaiseL = 1.05; p.FlipperRaiseR = 1.05; p.Look = new Vec3(0, -0.18, 0);
            }))
        };
        RenderGrid(outputPngPath, modelStyle, 300, 4, 2, 2.55f, cases);
    }

    // 3x4 High-Res Classic-2D-Ported-to-3D Action & Prop Showcase QA Sheet!
    public static unsafe void RenderClassic3DActionsQaSheet(string outputPngPath, int modelStyle = BeanGuguModel.StyleClay)
    {
        var cases = new (string Label, int Skin, BeanPosture Pose)[]
        {
            ("Guitar", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.08), (ref BeanPosture p) => {
                p.GuitarAlpha = 1.0; p.MusicNotesAlpha = 1.0; p.Laugh = 1.0; p.Blush = 0.85; p.Roll = 0.08;
                p.FlipperRaiseL = 0.65; p.FlipperSwingL = 0.85; p.FlipperRaiseR = 0.62; p.FlipperSwingR = 0.65;
            })),
            ("Headphones", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.08), (ref BeanPosture p) => {
                p.HeadphonesAlpha = 1.0; p.MusicNotesAlpha = 1.0; p.Happy = 1.0; p.Blush = 0.72; p.Roll = -0.10;
                p.FlipperRaiseL = 0.45; p.FlipperRaiseR = 0.32;
            })),
            ("Drums", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.0), (ref BeanPosture p) => {
                p.DrumsAlpha = 1.0; p.MusicNotesAlpha = 1.0; p.Laugh = 1.0; p.Blush = 0.88; p.MusicBeat = 0.12;
                p.FlipperRaiseL = 0.95; p.FlipperRaiseR = 0.55; p.FlipperSwingL = 0.95; p.FlipperSwingR = 0.75;
            })),
            ("Drink Mug", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.05), (ref BeanPosture p) => {
                p.DrinkAlpha = 1.0; p.Happy = 1.0; p.Blush = 0.65; p.Pitch = -0.08;
                p.FlipperRaiseL = 0.65; p.FlipperRaiseR = 0.65; p.FlipperSwingL = 0.9; p.FlipperSwingR = 0.9;
            })),
            ("Sleep Prone", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.45), (ref BeanPosture p) => {
                p.Pitch = 1.12; p.Pivot = 26; p.EyeOpen = 0.05; p.SnoozeAlpha = 1.0; p.Squish = 0.87;
            })),
            ("Sleep Side", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.25), (ref BeanPosture p) => {
                p.Roll = 1.14; p.Pitch = 0.18; p.Pivot = 26; p.EyeOpen = 0.05; p.SnoozeAlpha = 1.0; p.Squish = 0.88;
            })),
            ("Sleep Supine", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.20), (ref BeanPosture p) => {
                p.Pitch = -1.24; p.Pivot = 25; p.EyeOpen = 0.05; p.SnoozeAlpha = 1.0; p.FlipperRaiseL = 0.42; p.FlipperRaiseR = 0.42;
            })),
            ("Grab Drag ><", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.12), (ref BeanPosture p) => {
                p.Roll = -0.26; p.Offset = new Vec3(0, 8, 0); p.Squish = 1.08; p.Squeeze = 1.0; p.Blush = 0.72;
                p.FlipperRaiseL = 1.05; p.FlipperRaiseR = 0.85;
            })),
            ("Cookie Munch", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.04), (ref BeanPosture p) => {
                p.CookieAmount = 1.0; p.Happy = 1.0; p.MouthOpen = 0.55; p.Blush = 0.85; p.HeartsAlpha = 0.85;
                p.FlipperRaiseL = 0.52; p.FlipperRaiseR = 0.52; p.FlipperSwingL = 0.95; p.FlipperSwingR = 0.95;
            })),
            ("Stretch Yawn", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.0), (ref BeanPosture p) => {
                p.Squish = 1.18; p.Pitch = -0.12; p.MouthOpen = 0.78; p.EyeOpen = 0.10;
                p.FlipperRaiseL = 1.25; p.FlipperRaiseR = 1.25;
            })),
            ("Penguin Dance", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.32), (ref BeanPosture p) => {
                p.Roll = 0.18; p.Offset = new Vec3(0, 6, 0); p.Laugh = 1.0; p.HeartsAlpha = 0.95; p.MusicNotesAlpha = 0.85;
                p.FlipperRaiseL = 1.15; p.FlipperRaiseR = 0.55; p.FootOffsetL = new Vec3(0, 4.0, 0);
            })),
            ("Sit Think", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.14), (ref BeanPosture p) => {
                p.Squish = 0.91; p.Look = new Vec3(0.20, -0.12, 0.14); p.Starry = 0.9; p.SpinnerAlpha = 0.95;
                p.FlipperRaiseL = 0.72; p.FlipperSwingL = 0.85;
            }))
        };
        RenderGrid(outputPngPath, modelStyle, 280, 4, 3, 2.25f, cases);
    }

    // 3x4 High-Res Tier-2 3D FX, Dream Bubble, Window Perch/Peek, Pomodoro Badge & Seasonal Accessories QA Sheet!
    public static unsafe void RenderTier2QaSheet(string outputPngPath, int modelStyle = BeanGuguModel.StyleClay)
    {
        var cases = new (string Label, int Skin, BeanPosture Pose)[]
        {
            ("Confetti", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.08), (ref BeanPosture p) => {
                p.ConfettiAlpha = 1.0; p.HeartsAlpha = 0.55; p.Laugh = 1.0; p.Blush = 0.95;
                p.Offset = new Vec3(0, 7, 0); p.FlipperRaiseL = 1.25; p.FlipperRaiseR = 1.25;
            })),
            ("Fireworks", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.06), (ref BeanPosture p) => {
                p.FireworksAlpha = 1.0; p.Laugh = 1.0; p.Blush = 0.92;
                p.Offset = new Vec3(0, 6, 0); p.Look = new Vec3(0, -0.20, 0); p.FlipperRaiseL = 1.2; p.FlipperRaiseR = 1.0;
            })),
            ("Petrify+Smoke", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.0), (ref BeanPosture p) => {
                p.PetrifyAmount = 1.0; p.SmokeAlpha = 1.0; p.Deadpan = 1.0; p.Blush = 0.0; p.Squish = 0.96;
            })),
            ("Waiting '?' Sign", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.08), (ref BeanPosture p) => {
                p.QuestionSignAlpha = 1.0; p.FlipperRaiseL = 0.92; p.FlipperSwingL = 0.45; p.FlipperRaiseR = 0.35; p.Blush = 0.55;
            })),
            ("Cookie Toss!", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.05), (ref BeanPosture p) => {
                p.CookieAmount = 1.0; p.CookieTossHeight = 64.0; p.CookieSpin = 0.9; p.Starry = 1.0; p.MouthOpen = 0.55;
                p.Look = new Vec3(0, -0.32, 0); p.FlipperRaiseL = 0.85; p.FlipperRaiseR = 0.85; p.Blush = 0.78;
            })),
            ("Dream: Cookie", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.32), (ref BeanPosture p) => {
                p.Pitch = 0.32; p.Roll = 0.20; p.EyeOpen = 0.05; p.SnoozeAlpha = 0.95; p.DreamBubbleAlpha = 1.0; p.DreamIcon = 0; p.Squish = 0.87;
            })),
            ("Dream: Fish", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.20), (ref BeanPosture p) => {
                p.Roll = 1.05; p.Pitch = 0.16; p.Pivot = 26; p.EyeOpen = 0.05; p.SnoozeAlpha = 0.95; p.DreamBubbleAlpha = 1.0; p.DreamIcon = 1; p.Squish = 0.88;
            })),
            ("Window Perch", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.0), (ref BeanPosture p) => {
                p.Squish = 0.91; p.Pitch = 0.08; p.Happy = 0.9; p.Blush = 0.55;
                p.FootOffsetL = new Vec3(0.6, -1.2, 4.5); p.FootOffsetR = new Vec3(-0.6, -1.2, 4.5); p.FootPitchL = 0.42; p.FootPitchR = 0.42;
            })),
            ("Window Peek", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.28), (ref BeanPosture p) => {
                p.Roll = -0.24; p.FlipperRaiseR = 1.05; p.Happy = 0.95; p.Blush = 0.65;
            })),
            ("Winter Scarf", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.10), (ref BeanPosture p) => {
                p.Accessory = BeanGuguModel.AccessoryWinterScarf; p.ScarfSwing = 0.45; p.Happy = 0.95; p.Blush = 0.65;
            })),
            ("Santa Hat", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(-0.08), (ref BeanPosture p) => {
                p.Accessory = BeanGuguModel.AccessorySantaHat; p.Laugh = 1.0; p.Blush = 0.85; p.FlipperRaiseL = 0.7; p.FlipperRaiseR = 0.7;
            })),
            ("Iced Drink + Pomo", BeanGuguModel.SkinClassic, With(BeanPosture.Standing(0.06), (ref BeanPosture p) => {
                p.Accessory = BeanGuguModel.AccessorySummerDrink; p.PomodoroBadgeText = "24:59"; p.PomodoroIsBreak = false; p.Happy = 0.9; p.Blush = 0.65;
            }))
        };
        RenderGrid(outputPngPath, modelStyle, 280, 4, 3, 2.20f, cases);
    }

    private static unsafe void RenderGrid(
        string outputPngPath, int modelStyle, int cell, int cols, int rows, float unit,
        (string Label, int Skin, BeanPosture Pose)[] cases)
    {
        using var sheet = new Bitmap(cell * cols, cell * rows, PixelFormat.Format32bppArgb);
        using var sg = Graphics.FromImage(sheet);
        sg.SmoothingMode = SmoothingMode.AntiAlias;
        sg.Clear(Color.FromArgb(255, 226, 229, 235));

        using IBeanRenderer model = modelStyle == BeanGuguModel.StyleClay
            ? new ClayGuguModel()
            : new BeanGuguModel(2);
        using var font = new Font("Segoe UI", 13.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var labelBg = new SolidBrush(Color.FromArgb(205, 32, 34, 42));
        using var labelFg = new SolidBrush(Color.White);
        using var gridPen = new Pen(Color.FromArgb(90, 150, 156, 168), 1f);
        int[] buf = new int[cell * cell];

        for (int idx = 0; idx < cases.Length; idx++)
        {
            var (label, skin, pose) = cases[idx];
            if (pose.Phase == 0) pose.Phase = 0.42;
            Array.Clear(buf, 0, buf.Length);
            fixed (int* pBuf = buf)
            {
                using var tmpBmp = new Bitmap(cell, cell, cell * 4, PixelFormat.Format32bppPArgb, (IntPtr)pBuf);
                using var tg = Graphics.FromImage(tmpBmp);
                tg.SmoothingMode = SmoothingMode.AntiAlias;
                model.DrawDirect((IntPtr)pBuf, cell, tg, cell * 0.5f, cell * 0.84f, unit, skin, pose, 1.35);

                int col = idx % cols;
                int row = idx / cols;
                int ox = col * cell;
                int oy = row * cell;
                sg.DrawRectangle(gridPen, ox, oy, cell, cell);
                sg.DrawImageUnscaled(tmpBmp, ox, oy);
                sg.FillRectangle(labelBg, ox + 8, oy + 8, 146, 24);
                sg.DrawString(label, font, labelFg, ox + 15, oy + 11);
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
