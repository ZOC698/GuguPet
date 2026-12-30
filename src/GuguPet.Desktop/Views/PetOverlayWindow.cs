using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using GuguPet.CursorPet;
using GuguPet.Platform;
using GuguPet.Rendering;
using SkiaSharp;

namespace GuguPet.Desktop.Views;

/// <summary>
/// Unified cross-platform transparent 60fps pet overlay window powered by SkiaSharp.
/// Supports all 3 companion forms (3D Clay / 3D Bean / Classic 2D Sprite),
/// both Autonomous Roaming and Follow-Cursor modes, active window edge perch,
/// Pomodoro pill, and optional floating Cursor Toy Buddy.
/// </summary>
internal sealed class PetOverlayWindow : Window
{
    private const int DefaultSideDip = 240;

    private readonly IPlatformHost _host;
    private readonly GuguSoundService _sound;
    private readonly PomodoroTimerService _pomodoro;
    private readonly BeanGuguController _controller = new();
    private readonly ClayGuguModel _clayModel = new();
    private readonly BeanGuguModel _beanModel = new(2);
    private readonly ClassicSpriteRenderer _spriteRenderer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _frameTimer;
    private readonly Image _canvasImage;

    private WriteableBitmap? _bitmap;
    private int _bitmapSidePx;
    private AppSettings _settings;

    private double _lastTickSec;
    private string _aiState = "idle";
    private bool _musicPlaying;
    private string? _pendingDemoAction;
    private bool _needsReset = true;

    // 2D Sprite animation state
    private string _spriteState = "idle";
    private AnimationSequence _spriteSeq = AnimationCatalog.GetSequence("idle", false);
    private int _spriteFrameIdx;
    private double _spriteFrameElapsedMs;

    // Autonomous pointer interaction state
    private bool _isHovered;
    private bool _hoverEnterPending;
    private bool _directHeadPatPending;
    private bool _directBellyPokePending;
    private bool _directClickPending;
    private int _localScrollDelta;
    private bool _isDragging;
    private PixelPoint _dragStartScreen;
    private double _dragOffsetX;
    private double _dragOffsetY;
    private double _lastDragX;
    private double _lastDragY;
    private double _dragVelX;
    private double _dragVelY;
    private bool _startThrowPending;
    private double _throwVelX;
    private double _throwVelY;
    private DateTimeOffset _lastClickTime = DateTimeOffset.MinValue;

    // Global mouse button edge detection (Follow Cursor mode)
    private bool _prevGlobalLeft;
    private bool _prevGlobalRight;
    private bool _prevGlobalMiddle;
    private string _prevControllerState = "idle";
    private double _lastSleepSnoreSec = -100;
    private bool _appliedClickThrough;
    private bool _appliedHideFromCapture;
    private bool _appliedStayOnTop = true;

    // Floating mini cursor toy buddy (for macOS/Linux/Avalonia where OS cursor replacement isn't used)
    private CursorToyBuddyWindow? _cursorToyWindow;

    public event Action? OpenControlPanelRequested;
    public event Action? ToggleFollowCursorRequested;
    public event Action? FeedCookieRequested;
    public event Action? TogglePomodoroRequested;
    public event Action<int>? SwitchFormRequested; // 0=Clay3D, 1=Bean3D, 2=Classic2D
    public event Action? CopyDiagnosticsRequested;
    public event Action? ExitRequested;
    public event Action<double, double, double, double>? PetMoved; // x, y, sideDip, scaling

    public double CurrentDpiScale => RenderScaling > 0.1 ? RenderScaling : 1.0;

    public PetOverlayWindow(
        IPlatformHost host,
        GuguSoundService sound,
        PomodoroTimerService pomodoro,
        AppSettings settings)
    {
        _host = host;
        _sound = sound;
        _pomodoro = pomodoro;
        _settings = settings;

        Title = "GuguPet";
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        CanResize = false;
        Topmost = settings.StayOnTop;
        ShowActivated = false;
        Width = DefaultSideDip;
        Height = DefaultSideDip;

        _canvasImage = new Image
        {
            Stretch = Stretch.Fill,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch
        };
        Content = _canvasImage;

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnFileDrop);

        PointerEntered += (_, _) =>
        {
            _isHovered = true;
            _hoverEnterPending = true;
        };
        PointerExited += (_, _) => _isHovered = false;
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerWheelChanged += OnPointerWheelChanged;

        BuildContextMenu();

        _frameTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _frameTimer.Tick += (_, _) => RenderOneFrame();

        Opened += (_, _) =>
        {
            ApplyWindowSurfaceFlags(force: true);
            InitializePosition();
            RenderOneFrame();
            _frameTimer.Start();
        };

        Closed += (_, _) =>
        {
            _frameTimer.Stop();
            _cursorToyWindow?.Close();
            _cursorToyWindow = null;
            _bitmap?.Dispose();
            _clayModel.Dispose();
            _beanModel.Dispose();
            _spriteRenderer.Dispose();
        };
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        Topmost = settings.StayOnTop;
        Opacity = Math.Clamp(settings.Opacity, 0.25, 1.0);
        UpdateCanvasSize();
        ApplyWindowSurfaceFlags(force: false);
        UpdateCursorToyWindow();
        BuildContextMenu();
    }

    public void SetAiState(string state)
    {
        _aiState = string.IsNullOrWhiteSpace(state) ? "idle" : state.ToLowerInvariant();
        if (!string.Equals(_spriteState, _aiState, StringComparison.OrdinalIgnoreCase) && AnimationCatalog.IsValidState(_aiState))
        {
            _spriteState = _aiState;
            _spriteSeq = AnimationCatalog.GetSequence(_spriteState, _settings.ReducedMotion);
            _spriteFrameIdx = 0;
            _spriteFrameElapsedMs = 0;
        }
    }

    public void SetMusicPlaying(bool playing) => _musicPlaying = playing;

    public void TriggerAction(string action)
    {
        _pendingDemoAction = action;
        if (AnimationCatalog.IsValidState(action))
        {
            _spriteState = action;
            _spriteSeq = AnimationCatalog.GetSequence(action, _settings.ReducedMotion);
            _spriteFrameIdx = 0;
            _spriteFrameElapsedMs = 0;
        }
        switch (action)
        {
            case "cookie":
            case "cookie-toss":
                _sound.Play("cookie_eat");
                break;
            case "head-pat":
                _sound.Play("head_pat");
                break;
            case "belly-poke":
                _sound.Play("belly_poke");
                break;
            case "guitar":
                _sound.Play("music_guitar");
                break;
            case "drums":
                _sound.Play("music_drums");
                break;
            case "celebrate-confetti":
            case "celebrate-fireworks":
                _sound.Play("task_complete");
                break;
            case "dizzy":
                _sound.Play("dizzy");
                break;
        }
    }

    public void AcknowledgeProgress(double screenX, double screenY)
    {
        _controller.AcknowledgeProgress(screenX, screenY);
    }

    private double ComputeSideDip()
    {
        if (!_settings.BeanCursorModeEnabled)
            return Math.Clamp(_settings.PetWidth, 120, 320);

        return _settings.BeanSize switch
        {
            0 => 190,
            2 => 300,
            _ => 240
        };
    }

    private float ComputeUnit(int pixelSide)
    {
        float baseScale = _settings.BeanSize switch
        {
            0 => 0.85f,
            2 => 1.12f,
            _ => 1.0f
        };
        return (pixelSide / 128f) * baseScale * 0.94f;
    }

    private void UpdateCanvasSize()
    {
        double sideDip = ComputeSideDip();
        if (Math.Abs(Width - sideDip) > 1 || Math.Abs(Height - sideDip) > 1)
        {
            Width = sideDip;
            Height = sideDip;
        }
    }

    private void ApplyWindowSurfaceFlags(bool force)
    {
        bool clickThrough = _settings.BeanCursorModeEnabled && _settings.BeanFollowCursorEnabled && _host.SupportsCursorFollow;
        bool hideFromCapture = _settings.BeanHideFromCapture && _host.SupportsHideFromCapture;
        bool stayOnTop = _settings.StayOnTop;

        if (!force &&
            clickThrough == _appliedClickThrough &&
            hideFromCapture == _appliedHideFromCapture &&
            stayOnTop == _appliedStayOnTop)
            return;

        _appliedClickThrough = clickThrough;
        _appliedHideFromCapture = hideFromCapture;
        _appliedStayOnTop = stayOnTop;

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle != IntPtr.Zero)
            _host.ConfigureOverlayWindow(handle, clickThrough, hideFromCapture, stayOnTop);
    }

    private void UpdateCursorToyWindow()
    {
        bool shouldShow = _settings.BeanCursorModeEnabled &&
                          _settings.BeanFollowCursorEnabled &&
                          _host.SupportsCursorFollow &&
                          _settings.BeanCursorToy > 0;
        if (!shouldShow)
        {
            if (_cursorToyWindow is not null)
            {
                _cursorToyWindow.Close();
                _cursorToyWindow = null;
            }
            return;
        }

        if (_cursorToyWindow is null)
        {
            _cursorToyWindow = new CursorToyBuddyWindow(_host, _settings.BeanCursorToy);
            _cursorToyWindow.Show();
        }
        else
        {
            _cursorToyWindow.SetToyType(_settings.BeanCursorToy);
        }
    }

    private void InitializePosition()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = screen.WorkingArea;
        double startX = _settings.Left ?? (wa.Right - 160);
        double startY = _settings.Top ?? (wa.Bottom - 80);
        startX = Math.Clamp(startX, wa.X + 40, Math.Max(wa.X + 40, wa.Right - 40));
        startY = Math.Clamp(startY, wa.Y + 80, Math.Max(wa.Y + 80, wa.Bottom - 20));
        _controller.SetPosition(startX, startY);
        _needsReset = true;
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();

        var openPanel = new MenuItem { Header = LocalizationService.T("打开控制台") };
        openPanel.Click += (_, _) => OpenControlPanelRequested?.Invoke();

        var followToggle = new MenuItem
        {
            Header = _settings.BeanFollowCursorEnabled
                ? LocalizationService.T("切换为自主漫步模式")
                : LocalizationService.T("开启持续跟随光标")
        };
        followToggle.Click += (_, _) => ToggleFollowCursorRequested?.Invoke();

        var feedCookie = new MenuItem { Header = LocalizationService.T("投喂饼干") };
        feedCookie.Click += (_, _) => FeedCookieRequested?.Invoke();

        var pomo = new MenuItem
        {
            Header = _pomodoro.Current.IsActive
                ? $"{LocalizationService.T("番茄钟")} ({_pomodoro.Current.RemainingText})"
                : LocalizationService.T("开始专注番茄钟")
        };
        pomo.Click += (_, _) => TogglePomodoroRequested?.Invoke();

        var formMenu = new MenuItem { Header = LocalizationService.T("切换形象") };
        var clayItem = new MenuItem { Header = LocalizationService.T("混元粘土 3D（低模）") };
        clayItem.Click += (_, _) => SwitchFormRequested?.Invoke(0);
        var beanItem = new MenuItem { Header = LocalizationService.T("极简豆豆眼 3D") };
        beanItem.Click += (_, _) => SwitchFormRequested?.Invoke(1);
        var classicItem = new MenuItem { Header = LocalizationService.T("经典 2D 精灵") };
        classicItem.Click += (_, _) => SwitchFormRequested?.Invoke(2);
        formMenu.Items.Add(clayItem);
        formMenu.Items.Add(beanItem);
        formMenu.Items.Add(classicItem);

        var diagItem = new MenuItem { Header = LocalizationService.T("复制诊断信息") };
        diagItem.Click += (_, _) => CopyDiagnosticsRequested?.Invoke();

        var quitItem = new MenuItem { Header = LocalizationService.T("退出") };
        quitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(openPanel);
        menu.Items.Add(followToggle);
        menu.Items.Add(feedCookie);
        menu.Items.Add(pomo);
        menu.Items.Add(formMenu);
        menu.Items.Add(new Separator());
        menu.Items.Add(diagItem);
        menu.Items.Add(quitItem);

        ContextMenu = menu;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_appliedClickThrough) return;
        var pt = e.GetCurrentPoint(this);
        if (pt.Properties.IsRightButtonPressed) return; // ContextMenu handles right-click
        if (!pt.Properties.IsLeftButtonPressed) return;

        var pos = pt.Position;
        var screenPt = this.PointToScreen(pos);
        var now = DateTimeOffset.UtcNow;
        bool isDoubleClick = (now - _lastClickTime).TotalMilliseconds < 360;
        _lastClickTime = now;

        _directClickPending = true;
        if (isDoubleClick && pos.Y > Height * 0.45)
        {
            _directBellyPokePending = true;
            _sound.Play("belly_poke");
        }
        else if (pos.Y <= Height * 0.50)
        {
            _directHeadPatPending = true;
            _sound.Play("head_pat");
        }
        else
        {
            _sound.Play("click_pat");
        }

        _isDragging = true;
        _dragStartScreen = screenPt;
        _dragOffsetX = _controller.X - screenPt.X;
        _dragOffsetY = _controller.Y - screenPt.Y;
        _lastDragX = _controller.X;
        _lastDragY = _controller.Y;
        _dragVelX = 0;
        _dragVelY = 0;
        e.Pointer.Capture(this);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging) return;
        var screenPt = this.PointToScreen(e.GetPosition(this));
        double nx = screenPt.X + _dragOffsetX;
        double ny = screenPt.Y + _dragOffsetY;
        if (Math.Abs(screenPt.X - _dragStartScreen.X) > 6 || Math.Abs(screenPt.Y - _dragStartScreen.Y) > 6)
        {
            if (_dragVelX == 0 && _dragVelY == 0)
                _sound.Play("pet_drag");
        }
        _dragVelX = (nx - _lastDragX) * 45.0;
        _dragVelY = (ny - _lastDragY) * 45.0;
        _lastDragX = nx;
        _lastDragY = ny;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        e.Pointer.Capture(null);

        if (Math.Abs(_dragVelX) > 120 || Math.Abs(_dragVelY) > 120)
        {
            _startThrowPending = true;
            _throwVelX = Math.Clamp(_dragVelX, -900, 900);
            _throwVelY = Math.Clamp(_dragVelY, -900, 900);
        }
        else
        {
            _sound.Play("land");
        }

        _settings.Left = _controller.X;
        _settings.Top = _controller.Y;
        try { SettingsStore.Save(_settings); } catch { }
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_appliedClickThrough) return;
        int delta = (int)Math.Round(e.Delta.Y * 120.0);
        if (delta != 0) _localScrollDelta += delta;
    }

    private async void OnFileDrop(object? sender, DragEventArgs e)
    {
        try
        {
            var files = e.Data.GetFiles();
            if (files is null) return;
            var paths = files.Select(f => f.Path.LocalPath).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
            if (paths.Length == 0) return;

            var clip = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clip is not null)
                await clip.SetTextAsync(string.Join(Environment.NewLine, paths));
            _sound.Play("cookie_eat");
            _host.ActivateAgentApp("codex");
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Warn($"File drop handling failed: {ex.Message}");
        }
    }

    public void RenderOneFrame()
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = _lastTickSec > 0 ? Math.Clamp(now - _lastTickSec, 0.004, 0.05) : 0.016;
        _lastTickSec = now;

        double scale = CurrentDpiScale;
        UpdateCanvasSize();
        int sidePx = Math.Clamp((int)Math.Round(Width * scale), 120, 720);
        if (_bitmap is null || _bitmapSidePx != sidePx)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(
                new PixelSize(sidePx, sidePx),
                new Vector(96 * scale, 96 * scale),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);
            _bitmapSidePx = sidePx;
            _canvasImage.Source = _bitmap;
        }

        // Resolve active screen bounds around current pet position
        var screen = Screens.ScreenFromPoint(new PixelPoint((int)_controller.X, (int)_controller.Y))
                     ?? Screens.Primary;
        var wa = screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1040);

        // Global pointer + input polling
        double ptrX = _controller.X;
        double ptrY = _controller.Y;
        if (_host.TryGetGlobalCursorPosition(out var rawPtrX, out var rawPtrY))
        {
            double cursorScale = OperatingSystem.IsMacOS() ? scale : 1.0;
            ptrX = rawPtrX * cursorScale;
            ptrY = rawPtrY * cursorScale;
        }

        bool followMode = _settings.BeanCursorModeEnabled && _settings.BeanFollowCursorEnabled && _host.SupportsCursorFollow;
        int press = 0;
        bool grab = false;
        int scroll = _localScrollDelta;
        _localScrollDelta = 0;
        int volKey = 0;

        if (followMode)
        {
            var gIn = _host.PollGlobalInput();
            bool lEdge = gIn.LeftDown && !_prevGlobalLeft;
            bool rEdge = gIn.RightDown && !_prevGlobalRight;
            bool mEdge = gIn.MiddleDown && !_prevGlobalMiddle;
            _prevGlobalLeft = gIn.LeftDown;
            _prevGlobalRight = gIn.RightDown;
            _prevGlobalMiddle = gIn.MiddleDown;
            if (mEdge) press = 3;
            else if (rEdge) press = 2;
            else if (lEdge) press = 1;
            grab = gIn.LeftDown && _settings.BeanCookieDragEnabled;
            scroll += gIn.WheelDelta;
            if (gIn.VolumeKeyPressed) volKey = 1;
        }

        // Active foreground window top-edge tracking (Mode 1 only)
        bool hasFg = false;
        ForegroundWindowRect fgRect = default;
        if (!followMode && _settings.WindowEdgePerchEnabled && _host.SupportsWindowPerch)
        {
            var ownHandle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (_host.TryGetForegroundWindowTopEdge(ownHandle, out fgRect))
            {
                double fgScale = OperatingSystem.IsMacOS() ? scale : 1.0;
                fgRect = new ForegroundWindowRect(
                    fgRect.Handle,
                    fgRect.Left * fgScale,
                    fgRect.Top * fgScale,
                    fgRect.Right * fgScale,
                    fgRect.Bottom * fgScale);
                hasFg = true;
            }
        }

        var pomoSnap = _pomodoro.Current;
        float unit = ComputeUnit(sidePx);

        var input = new BeanFrameInput
        {
            Time = now,
            Dt = dt,
            PointerX = ptrX,
            PointerY = ptrY,
            AreaWidth = wa.Width,
            AreaHeight = wa.Height,
            Unit = unit,
            FollowCursor = followMode,
            WorkLeft = wa.X,
            WorkTop = wa.Y,
            WorkRight = wa.Right,
            WorkBottom = wa.Bottom,
            ExposedEdges = ComputeExposedEdges(screen),
            GazeEnabled = _settings.GazeEnabled,
            GazeHoldSeconds = _settings.GazeHoldSeconds,
            AutoIdleActions = _settings.AutoIdleActions,
            IdleActionIntervalSeconds = _settings.IdleActionIntervalSeconds,
            AutoRoam = _settings.AutoRoam,
            RoamSpeed = _settings.RoamSpeed,
            ChaseFastCursor = _settings.ChaseFastCursor,
            EdgeActionsEnabled = _settings.EdgeActionsEnabled,
            WindowEdgePerchEnabled = _settings.WindowEdgePerchEnabled && _host.SupportsWindowPerch,
            HasForegroundWindow = hasFg,
            ForegroundWindowHandle = fgRect.Handle,
            FgLeft = fgRect.Left,
            FgTop = fgRect.Top,
            FgRight = fgRect.Right,
            FgBottom = fgRect.Bottom,
            Accessory = _settings.BeanAccessory,
            PomodoroBadgeText = pomoSnap.IsActive ? pomoSnap.RemainingText : null,
            PomodoroIsBreak = pomoSnap.Phase == PomodoroPhase.Break,
            MusicPlaying = _musicPlaying,
            AnimationSpeed = _settings.AnimationSpeed,
            ReducedMotion = _settings.ReducedMotion,
            Press = press,
            Scroll = scroll,
            Volume = volKey,
            Grab = grab,
            Reset = _needsReset,
            IsHovered = _isHovered,
            HoverEnter = _hoverEnterPending,
            DirectHeadPat = _directHeadPatPending,
            DirectBellyPoke = _directBellyPokePending,
            DirectClickOnPet = _directClickPending,
            IsBeingDragged = _isDragging,
            DragPosX = _lastDragX,
            DragPosY = _lastDragY,
            DragVelX = _dragVelX,
            StartThrow = _startThrowPending,
            ThrowVelX = _throwVelX,
            ThrowVelY = _throwVelY,
            DemoAction = _pendingDemoAction ?? "",
            AiState = _aiState
        };

        _needsReset = false;
        _hoverEnterPending = false;
        _directHeadPatPending = false;
        _directBellyPokePending = false;
        _directClickPending = false;
        _startThrowPending = false;
        _pendingDemoAction = null;

        _controller.Step(input);
        EmitAudioEvents(now);

        // Position overlay window centered around controller's feet anchor (drawY = sidePx * 0.78)
        int winX = (int)Math.Round(_controller.X - sidePx * 0.5);
        int winY = (int)Math.Round(_controller.Y - sidePx * 0.78);
        if (Position.X != winX || Position.Y != winY)
        {
            Position = new PixelPoint(winX, winY);
            PetMoved?.Invoke(_controller.X, _controller.Y, Width, scale);
        }

        // Update optional floating cursor toy buddy
        if (_cursorToyWindow is not null && followMode)
            _cursorToyWindow.FollowCursor(ptrX, ptrY, scale);

        // Render frame directly into WriteableBitmap via SkiaSharp (zero copy)
        using (var fb = _bitmap.Lock())
        {
            var info = new SKImageInfo(sidePx, sidePx, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, fb.Address, fb.RowBytes);
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            if (_settings.BeanCursorModeEnabled)
            {
                IBeanRenderer renderer = _settings.BeanModelStyle == BeanGuguModel.StyleParametric
                    ? _beanModel
                    : _clayModel;
                renderer.DrawDirect(
                    fb.Address,
                    sidePx,
                    canvas,
                    sidePx * 0.5f,
                    sidePx * 0.78f,
                    unit,
                    _settings.BeanSkin,
                    _controller.Posture,
                    now);
            }
            else
            {
                RenderClassic2DFrame(canvas, sidePx, dt, ptrX, ptrY);
            }
            canvas.Flush();
        }

        _canvasImage.InvalidateVisual();
    }

    private void RenderClassic2DFrame(SKCanvas canvas, int sidePx, double dt, double ptrX, double ptrY)
    {
        _spriteFrameElapsedMs += dt * 1000.0 * Math.Clamp(_settings.AnimationSpeed, 0.25, 3.0);
        var frame = _spriteSeq.Frames[_spriteFrameIdx % _spriteSeq.Frames.Count];
        if (frame.DurationMs > 0 && _spriteFrameElapsedMs >= frame.DurationMs)
        {
            _spriteFrameElapsedMs = 0;
            _spriteFrameIdx++;
            if (_spriteFrameIdx >= _spriteSeq.Frames.Count)
                _spriteFrameIdx = _spriteSeq.LoopStartIndex;
            frame = _spriteSeq.Frames[_spriteFrameIdx % _spriteSeq.Frames.Count];
        }

        // Low-priority 16-direction gaze when idle
        if (_spriteState == "idle" && _settings.GazeEnabled && !_isDragging)
            frame = AnimationCatalog.LookFrame(ptrX, ptrY, _controller.X, _controller.Y - sidePx * 0.25);

        float h = sidePx * 0.86f;
        float w = h * (AnimationCatalog.CellWidth / (float)AnimationCatalog.CellHeight);
        var dst = SKRect.Create((sidePx - w) * 0.5f, (sidePx - h) * 0.55f, w, h);
        _spriteRenderer.DrawFrame(canvas, frame, dst);
    }

    private void EmitAudioEvents(double now)
    {
        string st = _controller.State;
        if (st != _prevControllerState)
        {
            switch (st)
            {
                case "roll": _sound.Play("roll"); break;
                case "dizzyFall": _sound.Play("dizzy"); break;
                case "dragCookie": _sound.Play("drag_cookie"); break;
                case "pet":
                case "purrSpin": _sound.Play("head_pat"); break;
                case "call": _sound.Play("guga_call"); break;
                case "pout": _sound.Play("angry_pout"); break;
                case "stretch": _sound.Play("stretch_yawn"); break;
                case "guitar": _sound.Play("music_guitar"); break;
                case "drums": _sound.Play("music_drums"); break;
            }
            _prevControllerState = st;
        }

        if (_controller.HitEvent > 0)
        {
            _sound.Play(_controller.HitEvent == 3 ? "click_both" : _controller.HitEvent == 2 ? "click_tap" : "click_pat");
        }
        if (_controller.VoiceEvent) _sound.Play("guga_call");
        if (_controller.JumpEvent) _sound.Play("jump");
        if (_controller.LandEvent) _sound.Play("land");

        if (st is "sleep" or "sleep-side" or "sleep-prone" or "sleep-supine" && now - _lastSleepSnoreSec >= 12.0)
        {
            _lastSleepSnoreSec = now;
            _sound.Play("sleep_snore");
        }
    }

    private IReadOnlyList<DisplayEdge> ComputeExposedEdges(Screen? screen)
    {
        if (screen is null)
            return new[] { DisplayEdge.Left, DisplayEdge.Right, DisplayEdge.Top, DisplayEdge.Bottom };

        var all = Screens.All;
        var b = screen.Bounds;
        var exposed = new List<DisplayEdge>(4);
        bool Touches(int a, int c) => Math.Abs(a - c) <= 2;
        bool Overlaps(int a0, int a1, int b0, int b1) => Math.Max(a0, b0) < Math.Min(a1, b1);

        if (!all.Any(o => o != screen && Touches(o.Bounds.Right, b.X) && Overlaps(o.Bounds.Y, o.Bounds.Bottom, b.Y, b.Bottom)))
            exposed.Add(DisplayEdge.Left);
        if (!all.Any(o => o != screen && Touches(o.Bounds.X, b.Right) && Overlaps(o.Bounds.Y, o.Bounds.Bottom, b.Y, b.Bottom)))
            exposed.Add(DisplayEdge.Right);
        if (!all.Any(o => o != screen && Touches(o.Bounds.Bottom, b.Y) && Overlaps(o.Bounds.X, o.Bounds.Right, b.X, b.Right)))
            exposed.Add(DisplayEdge.Top);
        if (!all.Any(o => o != screen && Touches(o.Bounds.Y, b.Bottom) && Overlaps(o.Bounds.X, o.Bounds.Right, b.X, b.Right)))
            exposed.Add(DisplayEdge.Bottom);
        return exposed;
    }

    /// <summary>
    /// Cross-platform floating mini transparent cursor toy buddy (Cookie / Laser Dot / Fish)
    /// that follows beside the pointer on macOS/Linux where OS global cursor replacement is restricted.
    /// </summary>
    private sealed class CursorToyBuddyWindow : Window
    {
        private const int Side = 36;
        private readonly IPlatformHost _host;
        private readonly Image _img;
        private readonly WriteableBitmap _wb;
        private int _toyType;

        public CursorToyBuddyWindow(IPlatformHost host, int toyType)
        {
            _host = host;
            _toyType = toyType;
            Width = Side;
            Height = Side;
            SystemDecorations = SystemDecorations.None;
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            CanResize = false;
            ShowActivated = false;

            _wb = new WriteableBitmap(new PixelSize(Side, Side), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _img = new Image { Source = _wb, Width = Side, Height = Side };
            Content = _img;

            Opened += (_, _) =>
            {
                var h = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (h != IntPtr.Zero)
                    _host.ConfigureOverlayWindow(h, clickThrough: true, hideFromCapture: false, stayOnTop: true);
                Redraw();
            };
            Closed += (_, _) => _wb.Dispose();
        }

        public void SetToyType(int toyType)
        {
            if (_toyType == toyType) return;
            _toyType = toyType;
            Redraw();
        }

        public void FollowCursor(double ptrX, double ptrY, double scale)
        {
            int px = (int)Math.Round(ptrX + 18 * scale);
            int py = (int)Math.Round(ptrY + 14 * scale);
            if (Position.X != px || Position.Y != py)
                Position = new PixelPoint(px, py);
        }

        private void Redraw()
        {
            using (var fb = _wb.Lock())
            {
                using var surface = SKSurface.Create(new SKImageInfo(Side, Side, SKColorType.Bgra8888, SKAlphaType.Premul), fb.Address, fb.RowBytes);
                var c = surface.Canvas;
                c.Clear(SKColors.Transparent);

                if (_toyType == 1) // Cookie
                {
                    using var fill = new SKPaint { Color = new SKColor(232, 168, 86), IsAntialias = true };
                    using var rim = new SKPaint { Color = new SKColor(136, 82, 34), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f };
                    using var chip = new SKPaint { Color = new SKColor(72, 40, 22), IsAntialias = true };
                    c.DrawCircle(18, 18, 12, fill);
                    c.DrawCircle(18, 18, 12, rim);
                    c.DrawCircle(14, 15, 2.2f, chip);
                    c.DrawCircle(22, 16, 2.0f, chip);
                    c.DrawCircle(17, 22, 2.3f, chip);
                }
                else if (_toyType == 2) // Laser Dot
                {
                    using var glow = new SKPaint { Color = new SKColor(255, 64, 64, 120), IsAntialias = true };
                    using var core = new SKPaint { Color = new SKColor(255, 42, 42, 255), IsAntialias = true };
                    using var hi = new SKPaint { Color = SKColors.White, IsAntialias = true };
                    c.DrawCircle(18, 18, 11, glow);
                    c.DrawCircle(18, 18, 6, core);
                    c.DrawCircle(16.5f, 16.5f, 2, hi);
                }
                else if (_toyType == 3) // Fish
                {
                    using var body = new SKPaint { Color = new SKColor(82, 188, 232), IsAntialias = true };
                    using var rim = new SKPaint { Color = new SKColor(42, 98, 130), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f };
                    using var eye = new SKPaint { Color = new SKColor(32, 38, 48), IsAntialias = true };
                    using var tail = new SKPath();
                    tail.MoveTo(24, 18);
                    tail.LineTo(32, 11);
                    tail.LineTo(32, 25);
                    tail.Close();
                    c.DrawPath(tail, body);
                    c.DrawPath(tail, rim);
                    var r = SKRect.Create(6, 11, 20, 14);
                    c.DrawOval(r, body);
                    c.DrawOval(r, rim);
                    c.DrawCircle(12, 16.5f, 2f, eye);
                }
                c.Flush();
            }
            _img.InvalidateVisual();
        }
    }
}
