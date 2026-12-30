namespace GuguPet.CursorPet;

internal struct BeanFrameInput
{
    public double Time;
    public double Dt;
    public double PointerX;
    public double PointerY;
    public double AreaWidth;
    public double AreaHeight;
    public float Unit;

    // Mode & classic desktop-pet work area (in virtual-screen coordinates matching PointerX/PointerY)
    public bool FollowCursor; // false = Autonomous Desktop Pet (default), true = Cursor Companion
    public double WorkLeft;
    public double WorkTop;
    public double WorkRight;
    public double WorkBottom;
    public IReadOnlyList<DisplayEdge>? ExposedEdges;

    // Classic 2D settings ported to 3D
    public bool GazeEnabled;
    public double GazeHoldSeconds;
    public bool AutoIdleActions;
    public double IdleActionIntervalSeconds;
    public bool AutoRoam;
    public double RoamSpeed;
    public bool ChaseFastCursor;
    public bool EdgeActionsEnabled;
    public bool WindowEdgePerchEnabled;
    public bool HasForegroundWindow;
    public IntPtr ForegroundWindowHandle;
    public double FgLeft, FgTop, FgRight, FgBottom;
    public int Accessory;
    public string? PomodoroBadgeText;
    public bool PomodoroIsBreak;
    public bool MusicPlaying;
    public double AnimationSpeed;
    public bool ReducedMotion;

    // Global cursor-follow inputs
    public int Press; // 0=none, 1=left, 2=right, 3=middle/both
    public int Scroll;
    public int Volume; // !=0 when volume key pressed
    public bool Grab; // global left-dragging (CursorFollow cookie carry)
    public bool Busy; // system wait cursor
    public bool Reset;

    // Direct autonomous pet window interactions
    public bool IsHovered;
    public bool HoverEnter;
    public bool DirectHeadPat;
    public bool DirectBellyPoke;
    public bool DirectClickOnPet;
    public bool IsBeingDragged;
    public double DragPosX;
    public double DragPosY;
    public double DragVelX;
    public bool StartThrow;
    public double ThrowVelX;
    public double ThrowVelY;

    public string DemoAction;
    public string AiState; // idle / running / waiting / review / failed / interrupted
}

internal sealed class BeanGuguController
{
    private enum EdgeStage { None, Approach, Peek, Rest, Return }
    private enum WindowStage { None, Approach, Perched, Peeking }
    private static readonly string[] SleepPoseNames = { "sleep-side", "sleep-prone", "sleep-supine" };

    public double X { get; private set; }
    public double Y { get; private set; }
    public string State { get; private set; } = "idle";
    public int HitEvent { get; private set; } // 1=L, 2=R, 3=both on impact frame
    public bool VoiceEvent { get; private set; }
    public bool JumpEvent { get; private set; }
    public bool LandEvent { get; private set; }
    public BeanPosture Posture { get; private set; } = BeanPosture.Standing();
    public bool IsAutonomousMoving => _roaming || _inertial || _edgeStage == EdgeStage.Approach || _edgeStage == EdgeStage.Return || _windowStage == WindowStage.Approach;
    public IntPtr TrackedWindowHandle => _windowStage != WindowStage.None ? _targetWindowHandle : IntPtr.Zero;

    private readonly Random _random = new();
    private double _vx, _vy;
    private double _yaw;
    private double _targetYaw;
    private double _waddlePhase;
    private double _scarfSwing;
    private double _scarfVel;
    private double _idleSeconds;
    private double _stateElapsed;
    private double _actionDuration;
    private double _blinkTimer = 2.6;
    private double _sleepPeekTimer;

    // Pointer history for shake, petting, gaze & fast-cursor chase
    private double _lastPtrX, _lastPtrY;
    private bool _hasLastPtr;
    private double _lastMoveDx;
    private int _shakeFlips;
    private double _shakeEnergy;
    private double _shakeWindow;
    private double _petScore;
    private double _petCooldown;
    private double _lastSlapCooldown;
    private int _rapidClickCount;
    private double _rapidClickWindow;
    private bool _hitFired;
    private bool _pendingVolumeCall;

    // Autonomous desktop-pet state (ported 1:1 from classic PetWindow!)
    private bool _hasPosition;
    private bool _prevFollowCursor;
    private bool _wasDragged;
    private bool _dragUsesExpressive;
    private double _dragTilt;
    private bool _inertial;
    private double _roamTargetX, _roamTargetY;
    private bool _roaming;
    private double _idleLotteryTimer;
    private EdgeStage _edgeStage;
    private DisplayEdge _edgeSide;
    private string _edgeSleepPose = "sleep-prone";
    private double _edgeStageTimer;
    private double _edgeReturnX, _edgeReturnY;

    // Foreground active window-edge perch & peek state
    private WindowStage _windowStage;
    private WindowStage _windowArriveMode = WindowStage.Perched;
    private IntPtr _targetWindowHandle;
    private double _windowOffsetX, _windowOffsetY;
    private int _windowPeekSide = 1; // -1 = peeking from left edge, +1 = peeking from right edge
    private double _windowTimer;
    private double _windowDuration = 14.0;
    private int _dreamIcon;

    // Gaze hold & fast-cursor chase
    private double _gazeHoldTimer;
    private double _gazeSampleX, _gazeSampleY;
    private bool _hasGazeSample;
    private double _chaseCooldown = 4.0;

    // Music sync
    private bool _musicActive;
    private string _musicAction = "headphones";
    private double _musicSwitchTimer = 24.0;

    // AI lifecycle choreography
    private string _lastAiState = "idle";
    private string _thinkingVariant = "thinking-chin";
    private double _thinkingSwitchTimer = 10.0;
    private double _runningBreakTimer = 140.0;
    private double _aiCelebrateTimer;
    private double _attentionTimer;
    private double _attentionX, _attentionY;

    public void SetPosition(double x, double y)
    {
        X = x;
        Y = y;
        _hasPosition = true;
    }

    public void AcknowledgeProgress(double x, double y)
    {
        _attentionX = x;
        _attentionY = y;
        _attentionTimer = 2.6;
    }

    public void Step(BeanFrameInput input)
    {
        double speedMul = input.AnimationSpeed > 0.1 ? Math.Clamp(input.AnimationSpeed, 0.25, 3.0) : 1.0;
        double rawDt = BeanEase.Clamp(input.Dt, 0.001, 0.05);
        double dt = rawDt * speedMul;
        double unit = Math.Max(0.4, input.Unit);
        HitEvent = 0;
        VoiceEvent = false;
        JumpEvent = false;
        LandEvent = false;

        // Normalize work area fallback if caller didn't supply explicit monitor bounds
        double wL = input.WorkRight > input.WorkLeft + 20 ? input.WorkLeft : 0;
        double wT = input.WorkBottom > input.WorkTop + 20 ? input.WorkTop : 0;
        double wR = input.WorkRight > input.WorkLeft + 20 ? input.WorkRight : Math.Max(300, input.AreaWidth);
        double wB = input.WorkBottom > input.WorkTop + 20 ? input.WorkBottom : Math.Max(300, input.AreaHeight);

        double padX = Math.Clamp(34.0 * unit, 24, (wR - wL) * 0.25);
        double padTop = Math.Clamp(78.0 * unit, 48, (wB - wT) * 0.35);
        double padBot = Math.Clamp(16.0 * unit, 10, (wB - wT) * 0.2);

        // Mode switch handling (Autonomous <-> CursorFollow)
        if (input.FollowCursor != _prevFollowCursor)
        {
            _prevFollowCursor = input.FollowCursor;
            _roaming = false;
            _inertial = false;
            _edgeStage = EdgeStage.None;
            _vx = _vy = 0;
            _shakeFlips = 0;
            _shakeEnergy = 0;
            _petScore = 0;
            _idleSeconds = 0;
            _idleLotteryTimer = 0;
            if (State is "walk" or "run" or "dragCookie" or "drag" or "sit" or "sleep")
            {
                State = "idle";
                _stateElapsed = 0;
            }
        }

        if (input.Reset || !_hasLastPtr)
        {
            if (!_hasPosition)
            {
                if (input.FollowCursor)
                {
                    X = BeanEase.Clamp(input.PointerX - 48 * unit, wL + padX, Math.Max(wL + padX, wR - padX));
                    Y = BeanEase.Clamp(input.PointerY + 26 * unit, wT + padTop, Math.Max(wT + padTop, wB - padBot));
                }
                else
                {
                    // Classic bottom-right desktop resting spot
                    X = Math.Max(wL + padX, wR - Math.Max(68 * unit, 96));
                    Y = Math.Max(wT + padTop, wB - Math.Max(22 * unit, 36));
                }
                _hasPosition = true;
            }
            _vx = _vy = 0;
            _lastPtrX = input.PointerX;
            _lastPtrY = input.PointerY;
            _hasLastPtr = true;
            _idleSeconds = 0;
            _shakeFlips = 0;
            _shakeEnergy = 0;
            _petScore = 0;
            if (input.Reset && input.FollowCursor)
            {
                State = "idle";
                _stateElapsed = 0;
            }
        }

        double ptrDx = input.PointerX - _lastPtrX;
        double ptrDy = input.PointerY - _lastPtrY;
        double ptrDist = Math.Sqrt(ptrDx * ptrDx + ptrDy * ptrDy);
        double ptrSpeed = ptrDist / rawDt;
        _lastPtrX = input.PointerX;
        _lastPtrY = input.PointerY;

        if (_lastSlapCooldown > 0) _lastSlapCooldown -= rawDt;
        if (_petCooldown > 0) _petCooldown -= rawDt;
        if (_sleepPeekTimer > 0) _sleepPeekTimer -= rawDt;
        if (_aiCelebrateTimer > 0) _aiCelebrateTimer -= rawDt;
        if (_attentionTimer > 0) _attentionTimer -= rawDt;
        if (_chaseCooldown < 10.0) _chaseCooldown += rawDt;

        if (_rapidClickWindow > 0)
        {
            _rapidClickWindow -= rawDt;
            if (_rapidClickWindow <= 0) _rapidClickCount = 0;
        }
        bool countedClick = input.FollowCursor ? input.Press != 0 : input.DirectClickOnPet;
        if (countedClick)
        {
            _rapidClickCount++;
            _rapidClickWindow = 2.0;
        }

        if (input.Volume != 0)
            _pendingVolumeCall = true;

        // Track AI state transitions (classic 2D personality!)
        string curAi = string.IsNullOrWhiteSpace(input.AiState) ? "idle" : input.AiState.ToLowerInvariant();
        if (!string.Equals(curAi, _lastAiState, StringComparison.OrdinalIgnoreCase))
        {
            _lastAiState = curAi;
            if (!input.FollowCursor)
            {
                CancelEdgeAndRoam();
                _inertial = false;
            }
            if (curAi == "running")
            {
                ChooseThinkingVariant();
                _runningBreakTimer = 120 + _random.NextDouble() * 90;
            }
            else if (curAi == "review")
            {
                _aiCelebrateTimer = 2.8;
                if (!input.FollowCursor)
                    EnterAction(ChooseCompletionAction(), 2.6);
            }
            else if (curAi == "waiting" && !input.FollowCursor)
            {
                int r = _random.Next(100);
                EnterAction(r < 42 ? "waiting-sign" : r < 72 ? "waving" : "needs-input", 2.4);
            }
            else if (curAi == "failed" && !input.FollowCursor)
            {
                EnterAction(_random.Next(100) < 45 ? "petrify" : "whimper", 2.8);
            }
        }

        // Update music sync state (classic 2D rule: AI non-idle takes priority!)
        if (input.MusicPlaying != _musicActive)
        {
            _musicActive = input.MusicPlaying;
            if (_musicActive)
            {
                _musicAction = _random.Next(2) == 0 ? "headphones" : "drums";
                _musicSwitchTimer = 20 + _random.NextDouble() * 20;
                if (!input.FollowCursor && curAi == "idle" && !IsTransientPlaying())
                    CancelEdgeAndRoam();
            }
        }
        if (_musicActive && curAi == "idle")
        {
            _musicSwitchTimer -= rawDt;
            if (_musicSwitchTimer <= 0)
            {
                _musicAction = _musicAction == "headphones" ? "drums" : _musicAction == "drums" ? "guitar" : "headphones";
                _musicSwitchTimer = 20 + _random.NextDouble() * 20;
            }
        }

        // Handle explicit demo or classic control-panel action requests
        if (!string.IsNullOrEmpty(input.DemoAction))
        {
            TriggerDemo(input.DemoAction, input, unit, wL, wT, wR, wB, padX, padTop, padBot, input.ExposedEdges);
        }

        // Dispatch into FollowCursor vs Autonomous movement & interaction engine
        if (input.FollowCursor)
            StepCursorFollow(input, rawDt, dt, unit, ptrDx, ptrDy, ptrDist, ptrSpeed);
        else
            StepAutonomous(input, rawDt, dt, unit, curAi, ptrDist, ptrSpeed, wL, wT, wR, wB, padX, padTop, padBot);

        // Periodic natural blink
        _blinkTimer -= rawDt;
        if (_blinkTimer <= -0.14)
            _blinkTimer = 2.5 + (Math.Sin(input.Time * 3.7) * 0.5 + 0.5) * 2.4;

        // Build final 3D BeanPosture
        double speed = Math.Sqrt(_vx * _vx + _vy * _vy);
        double normalizedSpeed = speed / Math.Max(1.0, 180.0 * unit);
        if (normalizedSpeed > 0.08 && !input.IsBeingDragged)
            _waddlePhase += dt * (2.6 + normalizedSpeed * 2.2);
        else
            _waddlePhase = BeanEase.Mix(_waddlePhase, Math.Round(_waddlePhase), BeanEase.Follow(8.0, dt));

        double scarfTarget = BeanEase.Clamp(-_vx / (260.0 * unit), -1.1, 1.1);
        _scarfVel += (scarfTarget - _scarfSwing) * 48.0 * dt;
        _scarfVel *= Math.Exp(-7.5 * dt);
        _scarfSwing = BeanEase.Clamp(_scarfSwing + _scarfVel * dt, -1.2, 1.2);

        Posture = ComposePosture(input, dt, unit, curAi, normalizedSpeed);
    }

    // === Mode A: Classic Autonomous Desktop Pet (Default!) ===
    private void StepAutonomous(
        BeanFrameInput input, double rawDt, double dt, double unit, string curAi,
        double ptrDist, double ptrSpeed,
        double wL, double wT, double wR, double wB, double padX, double padTop, double padBot)
    {
        // 1. Direct grab & drag on 3D Gugu (classic hood-lift sway!)
        if (input.IsBeingDragged)
        {
            if (!_wasDragged)
            {
                _wasDragged = true;
                CancelEdgeAndRoam();
                _inertial = false;
                _dragUsesExpressive = _random.Next(2) == 0;
                State = "drag";
                _stateElapsed = 0;
                _actionDuration = 0;
            }
            X = input.DragPosX;
            Y = input.DragPosY;
            _vx = input.DragVelX;
            _vy = 0;
            double tiltTarget = BeanEase.Clamp(-input.DragVelX / (520.0 * unit), -0.45, 0.45);
            _dragTilt = BeanEase.Mix(_dragTilt, tiltTarget, BeanEase.Follow(14.0, rawDt));
            _targetYaw = BeanEase.Clamp(input.DragVelX / (900.0 * unit), -0.35, 0.35);
            _yaw += BeanEase.DeltaAngle(_targetYaw - _yaw) * BeanEase.Follow(10.0, rawDt);
            _stateElapsed += dt;
            return;
        }
        else if (_wasDragged)
        {
            _wasDragged = false;
            _dragTilt = 0;
            if (input.StartThrow)
            {
                double throwSpd = Math.Sqrt(input.ThrowVelX * input.ThrowVelX + input.ThrowVelY * input.ThrowVelY);
                double cap = 1200.0 * unit;
                double sc = throwSpd > cap ? cap / throwSpd : 1.0;
                _vx = input.ThrowVelX * sc;
                _vy = input.ThrowVelY * sc;
                _inertial = true;
                JumpEvent = true;
                State = "run";
                _stateElapsed = 0;
                _actionDuration = 0;
            }
            else
            {
                X = BeanEase.Clamp(X, wL + padX, Math.Max(wL + padX, wR - padX));
                Y = BeanEase.Clamp(Y, wT + padTop, Math.Max(wT + padTop, wB - padBot));
                _vx = _vy = 0;
                LandEvent = true;
                State = "idle";
                _stateElapsed = 0;
                _idleLotteryTimer = 0;
            }
        }

        // 2. Direct pet interactions (rapid click pout, head pat, belly poke, hover hop, wheel roll, volume call)
        if (_rapidClickCount >= 5)
        {
            CancelEdgeAndRoam();
            _inertial = false;
            EnterAction("pout", 2.4);
            _rapidClickCount = 0;
            _rapidClickWindow = 0;
        }
        else if (input.DirectHeadPat)
        {
            CancelEdgeAndRoam();
            _inertial = false;
            EnterAction("head-pat", 1.85);
        }
        else if (input.DirectBellyPoke)
        {
            CancelEdgeAndRoam();
            _inertial = false;
            EnterAction("belly-poke", 1.85);
        }
        else if (input.HoverEnter && curAi == "idle" && !IsTransientPlaying() && !_inertial)
        {
            CancelEdgeAndRoam();
            EnterAction("jumping", 0.72);
        }
        else if (input.Scroll != 0 && input.IsHovered && State is not "roll" and not "dizzyFall")
        {
            CancelEdgeAndRoam();
            EnterAction("roll", 0.64);
        }
        else if (_pendingVolumeCall && State is not "roll" and not "dizzyFall")
        {
            _pendingVolumeCall = false;
            EnterAction("call", 0.98);
            VoiceEvent = true;
        }

        // 3. Advance timed transient actions
        _stateElapsed += dt;
        if (_actionDuration > 0 && _stateElapsed >= _actionDuration)
        {
            if (State == "jumping") LandEvent = true;
            State = "idle";
            _stateElapsed = 0;
            _actionDuration = 0;
            _idleLotteryTimer = 0;
            if (_pendingVolumeCall)
            {
                _pendingVolumeCall = false;
                EnterAction("call", 0.98);
                VoiceEvent = true;
            }
        }
        if (State is "swatL" or "swatR" or "swatBoth" && !_hitFired && _stateElapsed >= 0.16)
        {
            _hitFired = true;
            HitEvent = State == "swatL" ? 1 : State == "swatR" ? 2 : 3;
        }

        // 4. Advance throw inertia glide
        if (_inertial)
        {
            double nextX = X + _vx * rawDt;
            double nextY = Y + _vy * rawDt;
            double clampedX = BeanEase.Clamp(nextX, wL + padX, Math.Max(wL + padX, wR - padX));
            double clampedY = BeanEase.Clamp(nextY, wT + padTop, Math.Max(wT + padTop, wB - padBot));
            if (Math.Abs(clampedX - nextX) > 0.05) _vx = -_vx * 0.35;
            if (Math.Abs(clampedY - nextY) > 0.05) _vy = -_vy * 0.35;
            X = clampedX;
            Y = clampedY;
            double fric = Math.Exp(-4.2 * rawDt);
            _vx *= fric;
            _vy *= fric;
            if (Math.Sqrt(_vx * _vx + _vy * _vy) < 25.0)
            {
                _inertial = false;
                _vx = _vy = 0;
                LandEvent = true;
                State = "idle";
                _stateElapsed = 0;
                _idleLotteryTimer = 0;
            }
        }
        // 5. Advance autonomous roaming or edge approach/return
        else if (_roaming)
        {
            double rdx = _roamTargetX - X;
            double rdy = _roamTargetY - Y;
            double dist = Math.Sqrt(rdx * rdx + rdy * rdy);
            double roamSpd = Math.Clamp(input.RoamSpeed > 5 ? input.RoamSpeed : 72.0, 30.0, 220.0) * (State == "run" ? 1.55 : 1.0);
            double step = roamSpd * rawDt;
            if (dist <= Math.Max(2.0, step))
            {
                X = _roamTargetX;
                Y = _roamTargetY;
                _vx = _vy = 0;
                _roaming = false;
                if (_edgeStage == EdgeStage.Approach)
                {
                    _edgeStage = EdgeStage.Peek;
                    _edgeStageTimer = 0;
                    _dreamIcon = _random.Next(2);
                    State = "edge-peek";
                    _stateElapsed = 0;
                    _actionDuration = 0;
                }
                else if (_edgeStage == EdgeStage.Return)
                {
                    _edgeStage = EdgeStage.None;
                    State = "idle";
                    _stateElapsed = 0;
                    _idleLotteryTimer = 0;
                }
                else if (_windowStage == WindowStage.Approach)
                {
                    _windowStage = _windowArriveMode;
                    _windowTimer = 0;
                    _windowDuration = _windowStage == WindowStage.Perched
                        ? 12.0 + _random.NextDouble() * 8.0
                        : 8.0 + _random.NextDouble() * 5.0;
                    State = _windowStage == WindowStage.Perched ? "window-perch" : "window-peek";
                    _stateElapsed = 0;
                    _actionDuration = 0;
                }
                else
                {
                    State = "idle";
                    _stateElapsed = 0;
                    _idleLotteryTimer = 0;
                }
            }
            else
            {
                _vx = (rdx / dist) * roamSpd;
                _vy = (rdy / dist) * roamSpd;
                X = BeanEase.Clamp(X + _vx * rawDt, wL + padX, Math.Max(wL + padX, wR - padX));
                Y = BeanEase.Clamp(Y + _vy * rawDt, wT + padTop, Math.Max(wT + padTop, wB - padBot));
            }
        }
        // 6. Advance screen-edge peek -> sleep -> return stages
        else if (_edgeStage is EdgeStage.Peek or EdgeStage.Rest)
        {
            _edgeStageTimer += rawDt;
            if (_edgeStage == EdgeStage.Peek && _edgeStageTimer >= 2.6)
            {
                _edgeStage = EdgeStage.Rest;
                _edgeStageTimer = 0;
                State = _edgeSleepPose;
                _stateElapsed = 0;
                _actionDuration = 0;
            }
            else if (_edgeStage == EdgeStage.Rest && _edgeStageTimer >= 4.6)
            {
                _edgeStage = EdgeStage.Return;
                _edgeStageTimer = 0;
                StartRoamingTo(_edgeReturnX, _edgeReturnY, wL, wT, wR, wB, padX, padTop, padBot, running: false);
            }
        }
        // 6b. Advance foreground window-edge perch / peek with live window motion tracking
        else if (_windowStage is WindowStage.Perched or WindowStage.Peeking)
        {
            _windowTimer += rawDt;
            bool windowStillValid = input.HasForegroundWindow &&
                                    input.ForegroundWindowHandle == _targetWindowHandle &&
                                    _targetWindowHandle != IntPtr.Zero;
            if (!windowStillValid || _windowTimer >= _windowDuration)
            {
                _windowStage = WindowStage.None;
                _targetWindowHandle = IntPtr.Zero;
                State = "idle";
                _stateElapsed = 0;
                _idleLotteryTimer = 0;
            }
            else
            {
                double desiredX = BeanEase.Clamp(input.FgLeft + _windowOffsetX, wL + padX, Math.Max(wL + padX, wR - padX));
                double desiredY = BeanEase.Clamp(input.FgTop + _windowOffsetY, wT + padTop, Math.Max(wT + padTop, wB - padBot));
                double k = BeanEase.Follow(18.0, rawDt);
                X = BeanEase.Mix(X, desiredX, k);
                Y = BeanEase.Mix(Y, desiredY, k);
                _vx = _vy = 0;
            }
        }
        else
        {
            _vx *= Math.Exp(-12.0 * rawDt);
            _vy *= Math.Exp(-12.0 * rawDt);
        }

        // 7. AI running thinking rotation & long-task break (drink / stretch / sit-think)
        if (curAi == "running" && !IsTransientPlaying() && !_roaming && !_inertial)
        {
            _thinkingSwitchTimer -= rawDt;
            if (_thinkingSwitchTimer <= 0)
                ChooseThinkingVariant();

            _runningBreakTimer -= rawDt;
            if (_runningBreakTimer <= 0)
            {
                int roll = _random.Next(100);
                string brk = roll < 45 ? "sit-think" : roll < 75 ? "drink" : "stretch";
                _runningBreakTimer = 100 + _random.NextDouble() * 120;
                EnterAction(brk, 3.2);
            }
        }

        // 8. Classic Fast Cursor Chase (default OFF; triggers when cursor whips > 1250 px/s!)
        bool calmIdle = curAi == "idle" && !_musicActive && !IsTransientPlaying() &&
                        !_roaming && !_inertial && _edgeStage == EdgeStage.None && _windowStage == WindowStage.None;
        if (calmIdle && input.ChaseFastCursor && ptrSpeed > 1250.0 && _chaseCooldown >= 4.0)
        {
            double tx = BeanEase.Clamp(input.PointerX, wL + padX, Math.Max(wL + padX, wR - padX));
            double ty = BeanEase.Clamp(input.PointerY + 24 * unit, wT + padTop, Math.Max(wT + padTop, wB - padBot));
            double d = Math.Sqrt((tx - X) * (tx - X) + (ty - Y) * (ty - Y));
            if (d >= 100.0)
            {
                _chaseCooldown = 0;
                StartRoamingTo(tx, ty, wL, wT, wR, wB, padX, padTop, padBot, running: true);
                calmIdle = false;
            }
        }

        // 9. Autonomous Idle Lottery (equiprobable pool + optional foreground window-edge perch/peek!)
        if (calmIdle && (input.AutoRoam || input.AutoIdleActions || input.WindowEdgePerchEnabled))
        {
            _idleLotteryTimer += rawDt;
            double interval = Math.Clamp(input.IdleActionIntervalSeconds > 5 ? input.IdleActionIntervalSeconds : 45.0, 15.0, 300.0);
            if (_idleLotteryTimer >= interval)
            {
                _idleLotteryTimer = 0;
                bool canWinPerch = input.WindowEdgePerchEnabled && input.HasForegroundWindow;
                int count = (input.AutoRoam ? 1 : 0) + (input.AutoIdleActions ? 5 : 0) + (canWinPerch ? 1 : 0);
                int pick = _random.Next(Math.Max(1, count));
                if (input.AutoRoam && pick-- == 0)
                {
                    StartRandomRoam(wL, wT, wR, wB, padX, padTop, padBot);
                }
                else if (canWinPerch && pick-- == 0)
                {
                    StartWindowPerchOrPeek(input, unit, wL, wT, wR, wB, padX, padTop, padBot, preferPeek: _random.Next(100) < 42, fallbackEdge: false);
                }
                else if (input.AutoIdleActions)
                {
                    if (pick == 0) EnterAction("guitar", 5.2);
                    else if (pick == 1) EnterAction(_random.Next(100) < 45 ? "cookie-toss" : "cookie", 3.6);
                    else if (pick == 2)
                    {
                        _dreamIcon = _random.Next(2);
                        if (input.EdgeActionsEnabled)
                            StartEdgeAction(wL, wT, wR, wB, padX, padTop, padBot, input.ExposedEdges);
                        else
                            EnterAction(SleepPoseNames[_random.Next(SleepPoseNames.Length)], 5.5);
                    }
                    else if (pick == 3) EnterAction("headphones", 5.2);
                    else EnterAction("drums", 5.2);
                }
            }
        }

        // 10. Gaze hold tracker (only turns toward cursor while cursor recently moved, relaxes after GazeHoldSeconds)
        if (!_hasGazeSample)
        {
            _gazeSampleX = input.PointerX;
            _gazeSampleY = input.PointerY;
            _hasGazeSample = true;
        }
        else
        {
            double gdx = input.PointerX - _gazeSampleX;
            double gdy = input.PointerY - _gazeSampleY;
            if (gdx * gdx + gdy * gdy >= 16.0)
            {
                _gazeSampleX = input.PointerX;
                _gazeSampleY = input.PointerY;
                _gazeHoldTimer = Math.Clamp(input.GazeHoldSeconds > 0.1 ? input.GazeHoldSeconds : 1.5, 0.4, 4.0);
            }
            else if (_gazeHoldTimer > 0)
            {
                _gazeHoldTimer -= rawDt;
            }
        }

        // 11. Smooth 3D body yaw (turn toward movement when walking, gentle turn toward gaze/attention when idle)
        double spd = Math.Sqrt(_vx * _vx + _vy * _vy);
        if (spd > 20.0)
        {
            _targetYaw = Math.Atan2(_vx, Math.Max(18.0, _vy * 0.65 + 42.0));
        }
        else if (_attentionTimer > 0 && curAi == "running")
        {
            _targetYaw = BeanEase.Clamp((_attentionX - X) / (180 * unit), -0.62, 0.62);
        }
        else if (input.GazeEnabled && calmIdle && (_gazeHoldTimer > 0 || IsCursorNearFeet(input.PointerX, input.PointerY, unit)))
        {
            _targetYaw = BeanEase.Clamp((input.PointerX - X) / (260 * unit), -0.45, 0.45);
        }
        else if (_edgeStage == EdgeStage.Peek)
        {
            _targetYaw = _edgeSide == DisplayEdge.Left ? 0.42 : _edgeSide == DisplayEdge.Right ? -0.42 : 0.0;
        }
        else
        {
            _targetYaw = 0.0;
        }
        _yaw += BeanEase.DeltaAngle(_targetYaw - _yaw) * BeanEase.Follow(spd > 24.0 ? 10.5 : 5.5, rawDt);
        _ = ptrDist;
    }

    // === Mode B: Cursor Companion Mode (Click-Through Pursuit!) ===
    private void StepCursorFollow(
        BeanFrameInput input, double rawDt, double dt, double unit,
        double ptrDx, double ptrDy, double ptrDist, double ptrSpeed)
    {
        if (ptrDist > 1.5 || input.Press != 0 || input.Scroll != 0 || input.Grab || input.Volume != 0)
            _idleSeconds = 0;
        else
            _idleSeconds += rawDt;

        // Horizontal shake reversal detector
        if (Math.Abs(ptrDx) > 4.5 * unit)
        {
            if (_lastMoveDx != 0 && Math.Sign(ptrDx) != Math.Sign(_lastMoveDx))
            {
                _shakeFlips++;
                _shakeWindow = 0.42;
            }
            _shakeEnergy = Math.Min(6000, _shakeEnergy + ptrDist * 1.4);
            _lastMoveDx = ptrDx;
        }
        if (_shakeWindow > 0)
        {
            _shakeWindow -= rawDt;
            if (_shakeWindow <= 0) { _shakeFlips = 0; _shakeEnergy = 0; }
        }
        else
        {
            _shakeEnergy *= Math.Exp(-6.0 * rawDt);
        }

        // Gentle head petting over head
        double headScreenX = X;
        double headScreenY = Y - 36 * unit;
        double distToHead = Math.Sqrt(
            (input.PointerX - headScreenX) * (input.PointerX - headScreenX) +
            (input.PointerY - headScreenY) * (input.PointerY - headScreenY));
        bool overHead = distToHead < 34 * unit;
        if (overHead && ptrSpeed > 30 * unit && ptrSpeed < 680 * unit && !input.Grab && _petCooldown <= 0)
            _petScore = Math.Min(1.5, _petScore + rawDt * 2.4);
        else
            _petScore = Math.Max(0, _petScore - rawDt * 1.8);

        bool inLockedAction = IsLockedCursorAction(State);
        bool inSwat = State is "swatL" or "swatR" or "swatBoth";

        if (!inLockedAction && _shakeFlips >= 5 && _shakeEnergy > 1450 * unit)
        {
            EnterAction("dizzyFall", 1.75);
            _shakeFlips = 0; _shakeEnergy = 0;
        }
        else if (!inLockedAction && _rapidClickCount >= 5 && !input.Grab)
        {
            EnterAction("pout", 2.35);
            _rapidClickCount = 0; _rapidClickWindow = 0;
        }
        else if (!inLockedAction && _shakeFlips >= 4 && _shakeEnergy > 520 * unit && ptrSpeed < 2200 * unit)
        {
            EnterAction("purrSpin", 1.25);
            _shakeFlips = 0; _shakeEnergy = 0;
        }
        else if (input.Scroll != 0 && State is not "roll" and not "dizzyFall")
        {
            EnterAction("roll", 0.62);
        }
        else if (input.Press != 0 && !inLockedAction && !inSwat && _lastSlapCooldown <= 0)
        {
            EnterAction(input.Press == 1 ? "swatL" : input.Press == 2 ? "swatR" : "swatBoth", 0.40);
            _lastSlapCooldown = 0.18;
        }
        else if (_pendingVolumeCall && State is not "dizzyFall" and not "roll")
        {
            _pendingVolumeCall = false;
            EnterAction("call", 0.95);
            VoiceEvent = true;
        }
        else if (input.Grab && !inLockedAction)
        {
            if (State != "dragCookie") { State = "dragCookie"; _stateElapsed = 0; _actionDuration = 0; }
        }
        else if (State == "dragCookie" && !input.Grab)
        {
            State = "idle"; _stateElapsed = 0;
        }
        else if (_petScore > 0.55 && !inLockedAction && !inSwat && State != "dragCookie")
        {
            if (State != "pet") { State = "pet"; _stateElapsed = 0; _actionDuration = 0; }
        }
        else if (State == "pet" && _petScore < 0.15)
        {
            State = "idle"; _stateElapsed = 0; _petCooldown = 0.5;
        }

        _stateElapsed += dt;
        if (inLockedAction || inSwat)
        {
            if (inSwat && !_hitFired && _stateElapsed >= 0.16)
            {
                _hitFired = true;
                HitEvent = State == "swatL" ? 1 : State == "swatR" ? 2 : 3;
            }
            if (_actionDuration > 0 && _stateElapsed >= _actionDuration)
            {
                State = "idle";
                _stateElapsed = 0;
                _actionDuration = 0;
                if (_pendingVolumeCall)
                {
                    _pendingVolumeCall = false;
                    EnterAction("call", 0.95);
                    VoiceEvent = true;
                }
            }
        }

        if (State == "sleep")
        {
            if (ptrDist > 16 * unit || input.Press != 0 || input.Scroll != 0 || input.Grab || input.Volume != 0)
                EnterAction("wake", 0.65);
            else if (ptrDist > 2.5 * unit)
                _sleepPeekTimer = 0.85;
        }

        double dx = input.PointerX - X;
        double dy = input.PointerY - Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double restRadius = (State == "dragCookie" ? 38.0 : 48.0) * unit;

        bool canMove = State is "idle" or "walk" or "run" or "sit" or "dragCookie" or "swatL" or "swatR" or "swatBoth" or "roll";
        if (canMove && dist > restRadius && State != "pet")
        {
            double outside = dist - restRadius;
            double maxSpeed = (outside > 160 * unit ? 460.0 : outside > 65 * unit ? 290.0 : 155.0) * unit;
            double desiredSpeed = Math.Min(maxSpeed, outside * 4.4);
            if (State == "roll") desiredSpeed = Math.Max(desiredSpeed, 210.0 * unit);

            double dirX = dx / dist;
            double dirY = dy / dist;
            double followRate = outside > 120 * unit ? 10.5 : 7.2;
            _vx = BeanEase.Mix(_vx, dirX * desiredSpeed, BeanEase.Follow(followRate, rawDt));
            _vy = BeanEase.Mix(_vy, dirY * desiredSpeed, BeanEase.Follow(followRate, rawDt));

            if (State is "idle" or "sit")
                State = desiredSpeed > 235 * unit ? "run" : "walk";
            else if (State is "walk" or "run")
                State = desiredSpeed > 250 * unit ? "run" : "walk";
        }
        else
        {
            _vx *= Math.Exp(-12.0 * rawDt);
            _vy *= Math.Exp(-12.0 * rawDt);
            if (State is "walk" or "run" && Math.Sqrt(_vx * _vx + _vy * _vy) < 18 * unit)
            {
                State = "idle";
                _stateElapsed = 0;
            }
        }

        X = BeanEase.Clamp(X + _vx * rawDt, 36 * unit, Math.Max(36 * unit, input.AreaWidth - 36 * unit));
        Y = BeanEase.Clamp(Y + _vy * rawDt, 50 * unit, Math.Max(50 * unit, input.AreaHeight - 24 * unit));

        if (State == "idle" && _idleSeconds > 4.2 && !input.Busy)
        {
            State = "sit"; _stateElapsed = 0;
        }
        else if (State == "sit" && _idleSeconds > 15.0 && !input.Busy)
        {
            State = "sleep"; _stateElapsed = 0;
        }

        double speed = Math.Sqrt(_vx * _vx + _vy * _vy);
        if (speed > 26 * unit)
            _targetYaw = Math.Atan2(_vx, Math.Max(14 * unit, _vy * 0.9 + 38 * unit));
        else if (State is "idle" or "sit" or "swatL" or "swatR" or "swatBoth" or "pet" or "call"
                       or "laugh" or "squeeze" or "deadpan" or "pout" or "whimper")
            _targetYaw = BeanEase.Clamp(dx / (140 * unit), -0.68, 0.68);

        _yaw += BeanEase.DeltaAngle(_targetYaw - _yaw) * BeanEase.Follow(speed > 30 * unit ? 11.0 : 6.0, rawDt);
        _ = ptrDy;
    }

    private static bool IsLockedCursorAction(string s) => s is
        "roll" or "dizzyFall" or "purrSpin" or "call" or "wake" or
        "laugh" or "squeeze" or "deadpan" or "pout" or "whimper" or
        "guitar" or "headphones" or "drums" or "cookie" or "cookie-toss" or "drink" or "stretch" or "sit-think" or
        "celebrate-cheer" or "celebrate-clap" or "celebrate-dance" or "celebrate-confetti" or "celebrate-fireworks" or
        "petrify" or "waiting-sign" or "waving" or "jumping" or
        "needs-input" or "head-pat" or "belly-poke" or "sleep-side" or "sleep-prone" or "sleep-supine";

    private bool IsTransientPlaying() => _actionDuration > 0 || State is "drag" or "edge-peek" or "window-perch" or "window-peek";

    private bool IsCursorNearFeet(double ptrX, double ptrY, double unit) =>
        Math.Abs(ptrX - X) <= 52 * unit && ptrY >= Y - 24 * unit && ptrY <= Y + 48 * unit;

    private void CancelEdgeAndRoam()
    {
        _roaming = false;
        _edgeStage = EdgeStage.None;
        _edgeStageTimer = 0;
        _windowStage = WindowStage.None;
        _targetWindowHandle = IntPtr.Zero;
        _windowTimer = 0;
        if (State is "walk" or "run" or "edge-peek" or "window-perch" or "window-peek" or "sleep-side" or "sleep-prone" or "sleep-supine")
        {
            State = "idle";
            _stateElapsed = 0;
            _actionDuration = 0;
        }
    }

    private void StartRandomRoam(double wL, double wT, double wR, double wB, double padX, double padTop, double padBot)
    {
        double minX = wL + padX, maxX = Math.Max(minX, wR - padX);
        double minY = wT + padTop, maxY = Math.Max(minY, wB - padBot);
        double tx = X, ty = Y;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            tx = minX + _random.NextDouble() * Math.Max(1, maxX - minX);
            ty = minY + _random.NextDouble() * Math.Max(1, maxY - minY);
            if (Math.Sqrt((tx - X) * (tx - X) + (ty - Y) * (ty - Y)) >= 120)
                break;
        }
        StartRoamingTo(tx, ty, wL, wT, wR, wB, padX, padTop, padBot, running: false);
    }

    private void StartRoamingTo(double tx, double ty, double wL, double wT, double wR, double wB, double padX, double padTop, double padBot, bool running)
    {
        _roamTargetX = BeanEase.Clamp(tx, wL + padX, Math.Max(wL + padX, wR - padX));
        _roamTargetY = BeanEase.Clamp(ty, wT + padTop, Math.Max(wT + padTop, wB - padBot));
        _roaming = true;
        State = running ? "run" : "walk";
        _stateElapsed = 0;
        _actionDuration = 0;
    }

    private void StartEdgeAction(double wL, double wT, double wR, double wB, double padX, double padTop, double padBot, IReadOnlyList<DisplayEdge>? exposed)
    {
        var edges = exposed is { Count: > 0 } ? exposed : new[] { DisplayEdge.Left, DisplayEdge.Right, DisplayEdge.Bottom };
        var horiz = edges.Where(e => e is DisplayEdge.Left or DisplayEdge.Right).ToArray();
        if (horiz.Length > 0) _edgeSide = horiz[_random.Next(horiz.Length)];
        else if (edges.Contains(DisplayEdge.Bottom)) _edgeSide = DisplayEdge.Bottom;
        else if (edges.Contains(DisplayEdge.Top)) _edgeSide = DisplayEdge.Top;
        else _edgeSide = _random.Next(2) == 0 ? DisplayEdge.Left : DisplayEdge.Right;

        _edgeSleepPose = SleepPoseNames[_random.Next(SleepPoseNames.Length)];
        _edgeReturnX = BeanEase.Clamp(X, wL + padX + 40, Math.Max(wL + padX + 40, wR - padX - 40));
        _edgeReturnY = BeanEase.Clamp(Y, wT + padTop + 20, Math.Max(wT + padTop + 20, wB - padBot - 20));
        _edgeStage = EdgeStage.Approach;
        _edgeStageTimer = 0;

        double tx = X, ty = Y;
        switch (_edgeSide)
        {
            case DisplayEdge.Left: tx = wL + padX; break;
            case DisplayEdge.Right: tx = wR - padX; break;
            case DisplayEdge.Top: ty = wT + padTop; break;
            case DisplayEdge.Bottom: ty = wB - padBot; break;
        }
        StartRoamingTo(tx, ty, wL, wT, wR, wB, padX, padTop, padBot, running: false);
    }

    private void StartWindowPerchOrPeek(
        in BeanFrameInput input, double unit,
        double wL, double wT, double wR, double wB, double padX, double padTop, double padBot,
        bool preferPeek, bool fallbackEdge)
    {
        if (!input.HasForegroundWindow || input.ForegroundWindowHandle == IntPtr.Zero)
        {
            if (fallbackEdge) StartEdgeAction(wL, wT, wR, wB, padX, padTop, padBot, input.ExposedEdges);
            return;
        }

        double fgW = input.FgRight - input.FgLeft;
        double fgH = input.FgBottom - input.FgTop;
        bool canTopPerch = (input.FgTop - wT) >= 50 * unit && fgW >= 180 * unit;
        bool canLeftPeek = (input.FgLeft - wL) >= 34 * unit && fgH >= 140 * unit;
        bool canRightPeek = (wR - input.FgRight) >= 34 * unit && fgH >= 140 * unit;

        if (!preferPeek && canTopPerch)
        {
            double minOffX = Math.Min(fgW * 0.4, 56 * unit);
            double maxOffX = Math.Max(minOffX + 10, fgW - 120 * unit);
            double offX = minOffX + _random.NextDouble() * Math.Max(1.0, maxOffX - minOffX);
            double tx = BeanEase.Clamp(input.FgLeft + offX, wL + padX, Math.Max(wL + padX, wR - padX));
            double ty = BeanEase.Clamp(input.FgTop + 4 * unit, wT + padTop, Math.Max(wT + padTop, wB - padBot));

            _targetWindowHandle = input.ForegroundWindowHandle;
            _windowOffsetX = tx - input.FgLeft;
            _windowOffsetY = ty - input.FgTop;
            _windowStage = WindowStage.Approach;
            _windowArriveMode = WindowStage.Perched;
            StartRoamingTo(tx, ty, wL, wT, wR, wB, padX, padTop, padBot, running: false);
            return;
        }

        if (canLeftPeek || canRightPeek)
        {
            int side = canLeftPeek && canRightPeek
                ? (_random.Next(2) == 0 ? -1 : 1)
                : (canLeftPeek ? -1 : 1);
            double tx = side < 0
                ? BeanEase.Clamp(input.FgLeft - 14 * unit, wL + padX, Math.Max(wL + padX, wR - padX))
                : BeanEase.Clamp(input.FgRight + 14 * unit, wL + padX, Math.Max(wL + padX, wR - padX));
            double desiredY = input.FgTop + Math.Clamp(fgH * 0.34, 72 * unit, 160 * unit);
            double ty = BeanEase.Clamp(desiredY, wT + padTop, Math.Max(wT + padTop, wB - padBot));

            _targetWindowHandle = input.ForegroundWindowHandle;
            _windowOffsetX = tx - input.FgLeft;
            _windowOffsetY = ty - input.FgTop;
            _windowPeekSide = side;
            _windowStage = WindowStage.Approach;
            _windowArriveMode = WindowStage.Peeking;
            StartRoamingTo(tx, ty, wL, wT, wR, wB, padX, padTop, padBot, running: false);
            return;
        }

        if (canTopPerch)
        {
            StartWindowPerchOrPeek(input, unit, wL, wT, wR, wB, padX, padTop, padBot, preferPeek: false, fallbackEdge: fallbackEdge);
            return;
        }

        if (fallbackEdge)
            StartEdgeAction(wL, wT, wR, wB, padX, padTop, padBot, input.ExposedEdges);
    }

    private void ChooseThinkingVariant()
    {
        int roll = _random.Next(100);
        _thinkingVariant = roll < 50 ? "thinking-chin" : roll < 80 ? "thinking-spiral" : "thinking-star";
        _thinkingSwitchTimer = 8.0 + _random.NextDouble() * 7.0;
    }

    private string ChooseCompletionAction()
    {
        int roll = _random.Next(100);
        return roll switch
        {
            < 24 => "celebrate-confetti",
            < 48 => "celebrate-fireworks",
            < 64 => "celebrate-cheer",
            < 78 => "celebrate-clap",
            < 90 => "celebrate-dance",
            _ => "cookie-toss"
        };
    }

    private void TriggerDemo(
        string demo, in BeanFrameInput input, double unit, double wL, double wT, double wR, double wB,
        double padX, double padTop, double padBot, IReadOnlyList<DisplayEdge>? exposed)
    {
        switch (demo)
        {
            case "clear-transient":
                CancelEdgeAndRoam();
                _inertial = false;
                State = "idle";
                _stateElapsed = 0;
                _actionDuration = 0;
                break;
            case "roam-now":
                CancelEdgeAndRoam();
                _inertial = false;
                StartRandomRoam(wL, wT, wR, wB, padX, padTop, padBot);
                break;
            case "edge-now":
                CancelEdgeAndRoam();
                _inertial = false;
                StartEdgeAction(wL, wT, wR, wB, padX, padTop, padBot, exposed);
                break;
            case "window-perch":
                CancelEdgeAndRoam();
                _inertial = false;
                StartWindowPerchOrPeek(input, unit, wL, wT, wR, wB, padX, padTop, padBot, preferPeek: false, fallbackEdge: true);
                break;
            case "window-peek":
                CancelEdgeAndRoam();
                _inertial = false;
                StartWindowPerchOrPeek(input, unit, wL, wT, wR, wB, padX, padTop, padBot, preferPeek: true, fallbackEdge: true);
                break;
            case "celebrate-confetti": EnterAction("celebrate-confetti", 3.4); break;
            case "celebrate-fireworks": EnterAction("celebrate-fireworks", 3.4); break;
            case "petrify": EnterAction("petrify", 3.2); break;
            case "waiting-sign": EnterAction("waiting-sign", 3.0); break;
            case "cookie-toss": EnterAction("cookie-toss", 2.8); break;
            case "swatL": EnterAction("swatL", 0.44); break;
            case "swatR": EnterAction("swatR", 0.44); break;
            case "swatBoth": EnterAction("swatBoth", 0.48); break;
            case "roll": EnterAction("roll", 0.65); break;
            case "call": EnterAction("call", 1.0); VoiceEvent = true; break;
            case "purrSpin": EnterAction("purrSpin", 1.35); break;
            case "dizzyFall": EnterAction("dizzyFall", 1.85); break;
            case "sleep":
                CancelEdgeAndRoam();
                State = "sleep"; _idleSeconds = 20; _stateElapsed = 0; _actionDuration = 0;
                break;
            case "wake": EnterAction("wake", 0.72); break;
            case "pet":
                State = "pet"; _petScore = 1.2; _stateElapsed = 0; _actionDuration = 2.0;
                break;
            case "laugh": EnterAction("laugh", 2.35); break;
            case "squeeze": EnterAction("squeeze", 2.15); break;
            case "deadpan": EnterAction("deadpan", 2.60); break;
            case "pout": EnterAction("pout", 2.45); break;
            case "whimper": EnterAction("whimper", 2.60); break;
            // All 17 classic 2D transient actions!
            case "waving": EnterAction("waving", 2.2); break;
            case "jumping": EnterAction("jumping", 1.5); break;
            case "celebrate-cheer": EnterAction("celebrate-cheer", 2.6); break;
            case "celebrate-clap": EnterAction("celebrate-clap", 2.6); break;
            case "celebrate-dance": EnterAction("celebrate-dance", 3.2); break;
            case "guitar": EnterAction("guitar", 4.6); break;
            case "headphones": EnterAction("headphones", 4.6); break;
            case "drums": EnterAction("drums", 4.6); break;
            case "cookie": EnterAction("cookie", 3.4); break;
            case "sleep-side": EnterAction("sleep-side", 5.0); break;
            case "sleep-prone": EnterAction("sleep-prone", 5.0); break;
            case "sleep-supine": EnterAction("sleep-supine", 5.0); break;
            case "needs-input": EnterAction("needs-input", 2.6); break;
            case "drink": EnterAction("drink", 3.2); break;
            case "stretch": EnterAction("stretch", 2.6); break;
            case "sit-think": EnterAction("sit-think", 3.4); break;
            case "head-pat": EnterAction("head-pat", 2.0); break;
            case "belly-poke": EnterAction("belly-poke", 2.0); break;
            case "thinking-chin":
            case "thinking-star":
            case "thinking-spiral":
                EnterAction(demo, 3.2);
                break;
        }
    }

    private void EnterAction(string state, double duration)
    {
        State = state;
        _stateElapsed = 0;
        _actionDuration = duration;
        _hitFired = false;
    }

    private BeanPosture ComposePosture(BeanFrameInput input, double dt, double unit, string curAi, double normSpeed)
    {
        var p = BeanPosture.Standing(_yaw);
        double t = input.Time * (input.AnimationSpeed > 0.1 ? Math.Clamp(input.AnimationSpeed, 0.25, 3.0) : 1.0);
        double motionScale = input.ReducedMotion ? 0.35 : 1.0;
        p.Phase = t;
        p.MusicBeat = t;
        p.ScarfSwing = _scarfSwing;
        p.ScarfLift = BeanEase.Clamp01(normSpeed * 0.65);
        p.Accessory = input.Accessory;
        p.PomodoroBadgeText = input.PomodoroBadgeText;
        p.PomodoroIsBreak = input.PomodoroIsBreak;

        double breath = Math.Sin(t * 2.7) * motionScale;
        p.Squish = 1.0 + breath * 0.022;
        p.TailWag = Math.Sin(t * 3.2) * 0.25 * motionScale;

        if (_blinkTimer < 0)
            p.EyeOpen = 0.08;

        // Head look-at (FollowCursor always looks; Autonomous looks when GazeEnabled & within hold window, or at active bubble!)
        double dx = input.PointerX - X;
        double dy = input.PointerY - Y;
        bool lookAtAttention = !input.FollowCursor && _attentionTimer > 0 && curAi == "running";
        bool lookAtCursor = input.FollowCursor ||
                            (input.GazeEnabled && (_gazeHoldTimer > 0 || IsCursorNearFeet(input.PointerX, input.PointerY, unit)));
        if (lookAtAttention)
        {
            double adx = _attentionX - X, ady = _attentionY - Y;
            double lx = BeanEase.Clamp(adx / (130 * unit) - _yaw * 0.5, -0.45, 0.45);
            double ly = BeanEase.Clamp((ady + 24 * unit) / (160 * unit), -0.32, 0.26);
            p.Look = new Vec3(lx, ly, -lx * 0.14);
            p.GazeX = BeanEase.Clamp(adx / (100 * unit), -1, 1);
            p.GazeY = BeanEase.Clamp(-(ady + 24 * unit) / (120 * unit), -1, 1);
        }
        else if (lookAtCursor)
        {
            double lx = BeanEase.Clamp(dx / (115 * unit) - _yaw * 0.5, -0.42, 0.42);
            double ly = BeanEase.Clamp((dy + 28 * unit) / (150 * unit), -0.32, 0.26);
            p.Look = new Vec3(lx, ly, -lx * 0.16);
            p.GazeX = BeanEase.Clamp(dx / (95 * unit), -1, 1);
            p.GazeY = BeanEase.Clamp(-(dy + 24 * unit) / (120 * unit), -1, 1);
        }

        // Determine effective display state (priority: active transient/movement > AI non-idle > MusicSync > idle)
        string effectiveState = State;
        if (effectiveState == "idle")
        {
            if (curAi == "running") effectiveState = _thinkingVariant;
            else if (curAi == "waiting") effectiveState = "ai-waiting";
            else if (curAi == "failed") effectiveState = "ai-failed";
            else if (curAi == "interrupted") effectiveState = "ai-interrupted";
            else if (_aiCelebrateTimer > 0) effectiveState = "ai-celebrate";
            else if (_musicActive) effectiveState = _musicAction;
        }

        if (input.Busy || curAi == "running")
            p.SpinnerAlpha = 0.92;

        // State-specific 3D choreography (Unified Classic 2D + 3D Cursor!)
        switch (effectiveState)
        {
            case "walk":
            case "run":
            {
                bool running = effectiveState == "run";
                double cyc = _waddlePhase * BeanEase.Tau;
                double s = Math.Sin(cyc);
                double c = Math.Cos(cyc);
                double stride = (running ? 6.8 : 4.8) * motionScale;
                double lift = (running ? 4.8 : 3.2) * motionScale;

                p.Roll = s * (running ? 0.16 : 0.13) * motionScale;
                p.Pitch = (running ? 0.16 : 0.08) * motionScale;
                p.Offset = new Vec3(0, Math.Abs(s) * (running ? 3.8 : 2.2) * motionScale, 0);
                p.Squish = 1.0 + Math.Cos(cyc * 2.0) * (running ? 0.065 : 0.038) * motionScale;

                p.FootOffsetL = new Vec3(0, Math.Max(0, s) * lift, s * stride);
                p.FootOffsetR = new Vec3(0, Math.Max(0, -s) * lift, -s * stride);
                p.FootPitchL = Math.Max(0, s) * 0.32;
                p.FootPitchR = Math.Max(0, -s) * 0.32;

                p.FlipperRaiseL = (running ? 0.58 : 0.34) + c * 0.22;
                p.FlipperRaiseR = (running ? 0.58 : 0.34) - c * 0.22;
                p.FlipperSwingL = -s * 0.55;
                p.FlipperSwingR = s * 0.55;
                p.TailWag = s * 1.1;
                if (running) p.Blush = 0.58;
                break;
            }
            case "drag":
            {
                double kick = Math.Sin(t * 14.0) * motionScale;
                p.Roll = _dragTilt + Math.Sin(t * 7.5) * 0.07;
                p.Offset = new Vec3(0, 7.0, 0);
                p.Squish = 1.08;
                p.FlipperRaiseL = 0.95 + kick * 0.22;
                p.FlipperRaiseR = 0.95 - kick * 0.22;
                p.FootOffsetL = new Vec3(0, -2.5 + kick * 2.5, 2.0);
                p.FootOffsetR = new Vec3(0, -2.5 - kick * 2.5, 2.0);
                if (_dragUsesExpressive) p.Squeeze = 1.0; // Legendary >< + ω!
                else { p.Happy = 0.9; p.Blush = 0.72; }
                break;
            }
            case "edge-peek":
            {
                p.Deadpan = 1.0;
                p.Blush = 0.0;
                p.Squish = 0.94;
                p.Look = new Vec3(_edgeSide == DisplayEdge.Left ? 0.25 : -0.25, -0.05, Math.Sin(t * 2.8) * 0.08);
                p.FlipperRaiseL = 0.18;
                p.FlipperRaiseR = 0.18;
                break;
            }
            case "sit":
            {
                double settle = BeanEase.Smooth(_stateElapsed / 0.35);
                p.Squish = BeanEase.Mix(p.Squish, 0.90 + breath * 0.02, settle);
                p.FootOffsetL = new Vec3(0.8 * settle, 0.8 * settle, 2.6 * settle);
                p.FootOffsetR = new Vec3(-0.8 * settle, 0.8 * settle, 2.6 * settle);
                p.FlipperRaiseL = 0.08;
                p.FlipperRaiseR = 0.08;
                p.FlipperSwingL = 0.22 * settle;
                p.FlipperSwingR = 0.22 * settle;
                if (_stateElapsed > 5.5 && curAi == "idle" && _aiCelebrateTimer <= 0)
                {
                    p.Deadpan = 1.0;
                    p.Blush = 0.0;
                }
                break;
            }
            case "sleep":
            case "sleep-prone":
            {
                double settle = BeanEase.Smooth(_stateElapsed / 0.45);
                bool fullProne = effectiveState == "sleep-prone";
                p.Pitch = (fullProne ? 1.12 : 0.28) * settle;
                p.Roll = (fullProne ? 0.06 : 0.22) * settle;
                p.Pivot = fullProne ? 26.0 : 22.0;
                p.Squish = 0.87 + Math.Sin(t * 1.45) * 0.03;
                p.Look = new Vec3(0.10 * settle, 0.18 * settle, 0.12 * settle);
                p.FlipperRaiseL = 0.12;
                p.FlipperRaiseR = 0.12;
                p.FlipperSwingL = 0.35;
                p.FlipperSwingR = 0.35;
                p.EyeOpen = _sleepPeekTimer > 0 ? 0.42 : 0.05;
                p.SnoozeAlpha = _sleepPeekTimer > 0 ? 0.2 : settle;
                p.DreamBubbleAlpha = _sleepPeekTimer > 0 ? 0.0 : BeanEase.Ramp(_stateElapsed, 1.3, 2.1) * settle;
                p.DreamIcon = _dreamIcon;
                p.Blush = 0.45;
                break;
            }
            case "sleep-side":
            {
                double settle = BeanEase.Smooth(_stateElapsed / 0.45);
                p.Roll = 1.14 * settle;
                p.Pitch = 0.18 * settle;
                p.Pivot = 26.0;
                p.Squish = 0.88 + Math.Sin(t * 1.5) * 0.03;
                p.FlipperRaiseL = 0.18;
                p.FlipperRaiseR = 0.28;
                p.EyeOpen = 0.05;
                p.SnoozeAlpha = settle;
                p.DreamBubbleAlpha = BeanEase.Ramp(_stateElapsed, 1.3, 2.1) * settle;
                p.DreamIcon = _dreamIcon;
                p.Blush = 0.48;
                break;
            }
            case "sleep-supine":
            {
                double settle = BeanEase.Smooth(_stateElapsed / 0.45);
                p.Pitch = -1.24 * settle;
                p.Roll = Math.Sin(t * 1.1) * 0.08 * settle;
                p.Pivot = 25.0;
                p.Squish = 0.89 + Math.Sin(t * 1.4) * 0.03;
                p.FlipperRaiseL = 0.42 * settle;
                p.FlipperRaiseR = 0.42 * settle;
                p.FootOffsetL = new Vec3(0, Math.Sin(t * 1.8) * 1.2, 2.5 * settle);
                p.FootOffsetR = new Vec3(0, -Math.Sin(t * 1.8) * 1.2, 2.5 * settle);
                p.EyeOpen = 0.05;
                p.SnoozeAlpha = settle;
                p.DreamBubbleAlpha = BeanEase.Ramp(_stateElapsed, 1.3, 2.1) * settle;
                p.DreamIcon = _dreamIcon;
                p.Blush = 0.50;
                break;
            }
            case "window-perch":
            {
                double swing = Math.Sin(t * 3.8) * motionScale;
                p.Squish = 0.91 + breath * 0.025;
                p.Pitch = 0.08;
                p.FootOffsetL = new Vec3(0.6, -1.5 + Math.Max(0, swing) * 2.2, 4.2 + swing * 1.6);
                p.FootOffsetR = new Vec3(-0.6, -1.5 + Math.Max(0, -swing) * 2.2, 4.2 - swing * 1.6);
                p.FootPitchL = 0.35 + swing * 0.22;
                p.FootPitchR = 0.35 - swing * 0.22;
                p.FlipperRaiseL = 0.14;
                p.FlipperRaiseR = 0.14;
                p.FlipperSwingL = 0.35;
                p.FlipperSwingR = 0.35;
                p.Look = new Vec3(Math.Sin(t * 1.2) * 0.22, 0.18, Math.Sin(t * 1.6) * 0.08);
                p.Happy = 0.85;
                p.Blush = 0.55;
                break;
            }
            case "window-peek":
            {
                double s = _windowPeekSide < 0 ? -1.0 : 1.0;
                double wave = Math.Sin(t * 8.5) * motionScale;
                p.Roll = -s * 0.24;
                p.Yaw = -s * 0.28;
                p.Look = new Vec3(-s * 0.24, -0.05, -s * 0.14);
                p.Squish = 0.95 + breath * 0.02;
                if (s < 0)
                {
                    p.FlipperRaiseL = 0.95 + wave * 0.24;
                    p.FlipperSwingL = 0.35;
                }
                else
                {
                    p.FlipperRaiseR = 0.95 + wave * 0.24;
                    p.FlipperSwingR = 0.35;
                }
                p.Happy = 0.9;
                p.Blush = 0.65;
                break;
            }
            case "celebrate-confetti":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.10, 0.88, 1.0);
                double hop = Math.Abs(Math.Sin(t * 9.5));
                p.Offset = new Vec3(0, hop * 10.0 * motionScale, 0);
                p.Roll = Math.Sin(t * 6.5) * 0.12 * motionScale;
                p.FlipperRaiseL = 1.10 + hop * 0.28;
                p.FlipperRaiseR = 1.10 + hop * 0.28;
                p.Laugh = 1.0;
                p.Blush = 0.95;
                p.ConfettiAlpha = env;
                p.HeartsAlpha = env * 0.55;
                break;
            }
            case "celebrate-fireworks":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.10, 0.88, 1.0);
                double hop = Math.Abs(Math.Sin(t * 8.0));
                p.Offset = new Vec3(0, hop * 8.5 * motionScale, 0);
                p.Look = new Vec3(Math.Sin(t * 3.0) * 0.18, -0.22, 0);
                p.FlipperRaiseL = 1.15 + Math.Sin(t * 10.0) * 0.20;
                p.FlipperRaiseR = 1.15 - Math.Sin(t * 10.0) * 0.20;
                p.Laugh = 1.0;
                p.Blush = 0.92;
                p.FireworksAlpha = env;
                break;
            }
            case "petrify":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.12, 0.86, 1.0);
                double jolt = u < 0.14 ? Math.Sin(u * 90.0) * 0.06 : 0.0;
                p.PetrifyAmount = env;
                p.SmokeAlpha = BeanEase.Window(u, 0.15, 0.28, 0.85, 1.0);
                p.Deadpan = 1.0;
                p.Blush = 0.0;
                p.Squish = 0.96;
                p.Roll = jolt;
                p.Yaw = _yaw * 0.25;
                p.Look = new Vec3(0, 0, 0);
                p.FlipperRaiseL = 0.10;
                p.FlipperRaiseR = 0.10;
                break;
            }
            case "waiting-sign":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.12, 0.88, 1.0);
                double tap = Math.Abs(Math.Sin(t * 6.5));
                p.QuestionSignAlpha = env;
                p.FlipperRaiseL = 0.88 + Math.Sin(t * 6.5) * 0.12;
                p.FlipperSwingL = 0.45;
                p.FlipperRaiseR = 0.22 + tap * 0.26;
                p.FlipperSwingR = 0.40 + tap * 0.25;
                p.Look = new Vec3(0.10, -0.06, Math.Sin(t * 3.0) * 0.12);
                p.Blush = 0.55;
                break;
            }
            case "cookie-toss":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                p.CookieAmount = BeanEase.Window(u, 0.0, 0.08, 0.92, 1.0);
                if (u < 0.62)
                {
                    double arcU = u / 0.62;
                    double arc = 4.0 * arcU * (1.0 - arcU); // smooth parabola 0 -> 1 -> 0
                    p.CookieTossHeight = arc * 64.0;
                    p.CookieSpin = arcU * BeanEase.Tau * 2.5;
                    p.Look = new Vec3(0, -0.34 * arc, 0);
                    p.FlipperRaiseL = 0.35 + (arcU < 0.22 ? 0.85 : arc * 0.45);
                    p.FlipperRaiseR = 0.35 + (arcU < 0.22 ? 0.85 : arc * 0.45);
                    p.Starry = arc > 0.35 ? 1.0 : 0.0;
                    p.MouthOpen = arc * 0.55;
                    p.Blush = 0.78;
                }
                else
                {
                    double munch = Math.Sin(t * 13.0);
                    p.CookieTossHeight = 0;
                    p.CookieSpin = munch * 0.22;
                    p.Squish = 0.94 + Math.Abs(munch) * 0.05;
                    p.FlipperRaiseL = 0.52;
                    p.FlipperRaiseR = 0.52;
                    p.FlipperSwingL = 0.95;
                    p.FlipperSwingR = 0.95;
                    p.Laugh = 1.0;
                    p.HeartsAlpha = 0.85;
                    p.Blush = 0.90;
                }
                break;
            }
            case "wake":
            case "stretch":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double stretch = Math.Sin(u * Math.PI);
                p.Squish = 1.0 + stretch * 0.20;
                p.Pitch = -0.14 * stretch;
                p.FlipperRaiseL = 0.16 + stretch * 1.25;
                p.FlipperRaiseR = 0.16 + stretch * 1.25;
                p.MouthOpen = stretch * 0.78;
                p.EyeOpen = u < 0.55 ? 0.12 : 1.0;
                p.Happy = u >= 0.55 ? stretch * 0.75 : 0;
                break;
            }
            case "guitar":
            {
                double strum = Math.Sin(t * 10.5);
                p.GuitarAlpha = 1.0;
                p.MusicNotesAlpha = 0.95;
                p.Roll = Math.Sin(t * 5.25) * 0.11 * motionScale;
                p.Offset = new Vec3(0, Math.Abs(Math.Sin(t * 5.25)) * 3.0 * motionScale, 0);
                p.FlipperRaiseL = 0.55 + Math.Max(0, strum) * 0.35;
                p.FlipperSwingL = 0.85 + strum * 0.25;
                p.FlipperRaiseR = 0.62;
                p.FlipperSwingR = 0.65;
                p.Laugh = 1.0;
                p.Blush = 0.85;
                p.TailWag = strum * 0.9;
                break;
            }
            case "headphones":
            {
                double groove = Math.Sin(t * 7.5);
                p.HeadphonesAlpha = 1.0;
                p.MusicNotesAlpha = 0.95;
                p.Roll = groove * 0.12 * motionScale;
                p.Look = new Vec3(groove * 0.18, Math.Abs(groove) * 0.10 - 0.05, groove * 0.16);
                p.Squish = 0.96 + Math.Abs(groove) * 0.05 * motionScale;
                p.FlipperRaiseL = 0.32 + Math.Max(0, groove) * 0.32;
                p.FlipperRaiseR = 0.32 + Math.Max(0, -groove) * 0.32;
                p.Happy = 1.0;
                p.Blush = 0.72;
                p.TailWag = groove * 1.1;
                break;
            }
            case "drums":
            {
                double hit = Math.Sin(t * 14.0);
                p.DrumsAlpha = 1.0;
                p.MusicNotesAlpha = 0.95;
                p.Roll = Math.Sin(t * 7.0) * 0.10 * motionScale;
                p.Squish = 0.95 + Math.Abs(hit) * 0.05 * motionScale;
                p.FlipperRaiseL = 0.55 + Math.Max(0, hit) * 0.55;
                p.FlipperRaiseR = 0.55 + Math.Max(0, -hit) * 0.55;
                p.FlipperSwingL = 0.85 + hit * 0.35;
                p.FlipperSwingR = 0.85 - hit * 0.35;
                p.Laugh = 1.0;
                p.Blush = 0.88;
                break;
            }
            case "cookie":
            {
                double munch = Math.Sin(t * 11.0);
                p.CookieAmount = 1.0;
                p.CookieSpin = Math.Sin(t * 4.0) * 0.25;
                p.Squish = 0.95 + Math.Abs(munch) * 0.04;
                p.FlipperRaiseL = 0.52;
                p.FlipperRaiseR = 0.52;
                p.FlipperSwingL = 0.95;
                p.FlipperSwingR = 0.95;
                p.Happy = 1.0;
                p.MouthOpen = munch > 0.2 ? 0.55 : 0.0;
                p.Blush = 0.85;
                p.HeartsAlpha = 0.75;
                break;
            }
            case "drink":
            {
                double sip = Math.Sin(t * 5.0) * 0.5 + 0.5;
                p.DrinkAlpha = 1.0;
                p.Pitch = -0.10 * sip;
                p.Look = new Vec3(0, -0.18 * sip, 0);
                p.FlipperRaiseL = 0.65;
                p.FlipperRaiseR = 0.65;
                p.FlipperSwingL = 0.90;
                p.FlipperSwingR = 0.90;
                p.Happy = sip > 0.45 ? 1.0 : 0;
                p.Blush = 0.65;
                break;
            }
            case "sit-think":
            case "thinking-chin":
            {
                p.Squish = 0.91 + breath * 0.02;
                p.Look = new Vec3(Math.Sin(t * 1.4) * 0.22, -0.12, 0.14);
                p.FlipperRaiseL = 0.72;
                p.FlipperSwingL = 0.85;
                p.FlipperRaiseR = 0.14;
                p.Starry = curAi == "running" ? 0.7 : 0.0;
                break;
            }
            case "thinking-star":
            {
                double bob = Math.Abs(Math.Sin(t * 5.5));
                p.Offset = new Vec3(0, bob * 4.5 * motionScale, 0);
                p.Look = new Vec3(Math.Sin(t * 2.2) * 0.25, -0.18, 0);
                p.FlipperRaiseL = 0.78 + bob * 0.30;
                p.FlipperRaiseR = 0.78 + bob * 0.30;
                p.Starry = 1.0;
                p.Blush = 0.68;
                break;
            }
            case "thinking-spiral":
            {
                p.Roll = Math.Sin(t * 4.2) * 0.14 * motionScale;
                p.Look = new Vec3(Math.Sin(t * 2.8) * 0.24, 0.08, Math.Cos(t * 3.0) * 0.15);
                p.FlipperRaiseL = 0.45;
                p.FlipperRaiseR = 0.45;
                p.Squeeze = 0.6;
                break;
            }
            case "waving":
            case "needs-input":
            {
                double wave = Math.Sin(t * 11.0);
                p.FlipperRaiseL = 1.15 + wave * 0.25;
                p.FlipperSwingL = 0.25 + wave * 0.25;
                p.FlipperRaiseR = 0.22;
                p.Roll = -0.06 + wave * 0.05;
                if (effectiveState == "waving") { p.Laugh = 0.95; p.Blush = 0.8; }
                else { p.Deadpan = 0.0; p.MouthOpen = 0.45; p.Blush = 0.55; }
                break;
            }
            case "jumping":
            {
                double hop = Math.Abs(Math.Sin(t * 9.0));
                p.Offset = new Vec3(0, hop * 11.0 * motionScale, 0);
                p.Squish = 0.92 + hop * 0.16;
                p.FlipperRaiseL = 0.4 + hop * 0.85;
                p.FlipperRaiseR = 0.4 + hop * 0.85;
                p.Happy = 1.0;
                p.Blush = 0.78;
                break;
            }
            case "celebrate-cheer":
            case "ai-celebrate":
            {
                double hop = Math.Abs(Math.Sin(t * 9.5));
                p.Offset = new Vec3(0, hop * 9.5 * motionScale, 0);
                p.FlipperRaiseL = 1.05 + hop * 0.25;
                p.FlipperRaiseR = 1.05 + hop * 0.25;
                p.Laugh = 1.0;
                p.Blush = 0.95;
                p.HeartsAlpha = 0.95;
                break;
            }
            case "celebrate-clap":
            {
                double clap = Math.Sin(t * 14.0) * 0.5 + 0.5;
                p.FlipperRaiseL = 0.55;
                p.FlipperRaiseR = 0.55;
                p.FlipperSwingL = 0.65 + clap * 0.55;
                p.FlipperSwingR = 0.65 + clap * 0.55;
                p.Squish = 0.95 + clap * 0.07;
                p.Laugh = 1.0;
                p.Blush = 0.90;
                p.HeartsAlpha = 0.85;
                break;
            }
            case "celebrate-dance":
            {
                double dance = Math.Sin(t * 8.5);
                p.Yaw = _yaw + dance * 0.45;
                p.Roll = dance * 0.20 * motionScale;
                p.Offset = new Vec3(0, Math.Abs(dance) * 6.5 * motionScale, 0);
                p.FlipperRaiseL = 0.65 + Math.Max(0, dance) * 0.55;
                p.FlipperRaiseR = 0.65 + Math.Max(0, -dance) * 0.55;
                p.FootOffsetL = new Vec3(0, Math.Max(0, dance) * 4.0, 0);
                p.FootOffsetR = new Vec3(0, Math.Max(0, -dance) * 4.0, 0);
                p.Laugh = 1.0;
                p.Blush = 0.95;
                p.HeartsAlpha = 0.95;
                p.MusicNotesAlpha = 0.85;
                break;
            }
            case "head-pat":
            case "pet":
            {
                double wiggle = Math.Sin(t * 7.5);
                p.Squish = 0.90 + Math.Sin(t * 6.0) * 0.03;
                p.Look = new Vec3(p.Look.X * 0.4, -0.18, wiggle * 0.18);
                p.Roll = wiggle * 0.09;
                p.FlipperRaiseL = 0.52 + Math.Abs(wiggle) * 0.28;
                p.FlipperRaiseR = 0.52 + Math.Abs(wiggle) * 0.28;
                p.Laugh = 1.0;
                p.Happy = 1.0;
                p.Blush = 0.95;
                p.HeartsAlpha = 0.95;
                p.TailWag = wiggle * 1.4;
                break;
            }
            case "belly-poke":
            {
                double wig = Math.Sin(t * 14.0);
                p.Squish = 0.88 + Math.Abs(wig) * 0.06;
                p.Roll = wig * 0.11;
                p.FlipperRaiseL = 0.45;
                p.FlipperRaiseR = 0.45;
                p.FlipperSwingL = 0.95;
                p.FlipperSwingR = 0.95;
                p.Squeeze = 1.0;
                p.Blush = 0.90;
                break;
            }
            case "ai-waiting":
            case "ai-interrupted":
            {
                p.Deadpan = 1.0;
                p.Blush = 0.0;
                p.FlipperRaiseL = effectiveState == "ai-waiting" ? 1.05 + Math.Sin(t * 8.0) * 0.20 : 0.14;
                break;
            }
            case "ai-failed":
            {
                p.Whimper = 1.0;
                p.TearAlpha = 0.92;
                p.Look = new Vec3(p.Look.X * 0.5, 0.15, 0.10);
                break;
            }
            case "swatL":
            case "swatR":
            case "swatBoth":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double windup = BeanEase.Window(u, 0.0, 0.32, 0.44, 0.55);
                double strike = BeanEase.Window(u, 0.34, 0.48, 0.68, 1.0);
                double impact = BeanEase.Window(u, 0.40, 0.48, 0.62, 0.92);
                bool doL = effectiveState is "swatL" or "swatBoth";
                bool doR = effectiveState is "swatR" or "swatBoth";

                if (doL)
                {
                    p.FlipperRaiseL = 0.20 + windup * 1.15 + strike * 0.35;
                    p.FlipperSwingL = -windup * 0.35 + strike * 1.18;
                    p.SlapL = impact;
                }
                if (doR)
                {
                    p.FlipperRaiseR = 0.20 + windup * 1.15 + strike * 0.35;
                    p.FlipperSwingR = -windup * 0.35 + strike * 1.18;
                    p.SlapR = impact;
                }
                p.Squish = 1.0 + windup * 0.09 - strike * 0.10;
                p.Pitch = -windup * 0.12 + strike * 0.18;
                if (effectiveState == "swatBoth")
                {
                    p.Offset = new Vec3(0, windup * 8.5, 0);
                    p.Laugh = 0.9;
                    p.Happy = 0.9;
                    p.Blush = 0.72;
                }
                else
                {
                    p.Roll = (doL ? -1 : 1) * strike * 0.16;
                    if (impact > 0.25) p.Squeeze = 0.95;
                }
                break;
            }
            case "dragCookie":
            {
                double pat = Math.Sin(t * 11.5);
                p.CookieAmount = BeanEase.Smooth(_stateElapsed / 0.18);
                p.CookieSpin = t * 1.8;
                p.Pitch = 0.14;
                p.Squish = 0.93 + Math.Abs(pat) * 0.04;
                p.FlipperRaiseL = 0.42 + Math.Max(0, pat) * 0.28;
                p.FlipperRaiseR = 0.42 + Math.Max(0, -pat) * 0.28;
                p.FlipperSwingL = 0.92 + pat * 0.22;
                p.FlipperSwingR = 0.92 - pat * 0.22;
                p.Happy = normSpeed > 1.3 ? 0.0 : 0.82;
                p.Squeeze = normSpeed > 1.3 ? 0.92 : 0.0;
                p.Blush = 0.72;
                break;
            }
            case "roll":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                p.Pitch = BeanEase.Smooth(u) * BeanEase.Tau;
                p.Pivot = 28.0;
                p.Offset = new Vec3(0, Math.Sin(u * Math.PI) * 14.0, 0);
                p.Squish = 0.88;
                p.FlipperRaiseL = 0.10;
                p.FlipperRaiseR = 0.10;
                p.FlipperSwingL = 0.55;
                p.FlipperSwingR = 0.55;
                p.Squeeze = 0.95;
                p.ScarfLift = 0.9;
                break;
            }
            case "call":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.16, 0.74, 1.0);
                double bounce = Math.Sin(u * Math.PI * 2.0) * 0.5 + 0.5;
                p.Look = new Vec3(p.Look.X * 0.5, -0.26 * env, Math.Sin(u * Math.PI * 3) * 0.08);
                p.MouthOpen = env * (0.68 + 0.28 * bounce);
                p.Squish = 1.0 + env * 0.09;
                p.Offset = new Vec3(0, env * 5.0 * bounce, 0);
                p.FlipperRaiseL = 0.2 + env * 0.95;
                p.FlipperRaiseR = 0.2 + env * 0.95;
                p.CallAlpha = env;
                p.Blush = 0.65;
                break;
            }
            case "purrSpin":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.15, 0.80, 1.0);
                p.Yaw = _yaw + BeanEase.Smooth(u) * BeanEase.Tau;
                p.Offset = new Vec3(0, Math.Abs(Math.Sin(u * Math.PI * 3.0)) * 9.5 * env, 0);
                p.FlipperRaiseL = 0.95 * env + 0.2;
                p.FlipperRaiseR = 0.95 * env + 0.2;
                p.ScarfSwing = Math.Sin(u * BeanEase.Tau * 2) * 1.1;
                p.ScarfLift = 0.85 * env;
                p.Laugh = 1.0;
                p.Happy = 1.0;
                p.Blush = 0.95;
                p.HeartsAlpha = env;
                break;
            }
            case "dizzyFall":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double fall = BeanEase.Window(u, 0.0, 0.22, 0.78, 1.0);
                double kick = Math.Sin(t * 16.0);
                p.Pitch = -1.18 * fall;
                p.Roll = Math.Sin(u * Math.PI * 3.0) * 0.22 * fall;
                p.Pivot = 24.0;
                p.FlipperRaiseL = 0.95 * fall + kick * 0.25;
                p.FlipperRaiseR = 0.95 * fall - kick * 0.25;
                p.FootOffsetL = new Vec3(0, kick * 2.5 * fall, 4.0 * fall);
                p.FootOffsetR = new Vec3(0, -kick * 2.5 * fall, 4.0 * fall);
                if (u > 0.78) { p.Whimper = 1.0; p.TearAlpha = 0.85; }
                else { p.Dizzy = fall; p.StarsAlpha = fall; p.MouthOpen = 0.45 * fall; }
                break;
            }
            case "laugh":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.12, 0.85, 1.0);
                double bounce = Math.Abs(Math.Sin(t * 8.5));
                p.Laugh = 1.0;
                p.Happy = 1.0;
                p.Blush = 0.95;
                p.HeartsAlpha = env * 0.92;
                p.Offset = new Vec3(0, bounce * 6.5 * env, 0);
                p.Squish = 1.0 + Math.Sin(t * 17.0) * 0.045 * env;
                p.Roll = Math.Sin(t * 7.0) * 0.09 * env;
                p.FlipperRaiseL = 0.35 + env * (0.72 + bounce * 0.25);
                p.FlipperRaiseR = 0.35 + env * (0.72 + bounce * 0.25);
                p.TailWag = Math.Sin(t * 12.0) * 1.2;
                break;
            }
            case "squeeze":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.12, 0.86, 1.0);
                double wig = Math.Sin(t * 13.0);
                p.Squeeze = 1.0;
                p.Blush = 0.72;
                p.Squish = 0.92 + Math.Abs(wig) * 0.06;
                p.Roll = wig * 0.12 * env;
                p.Offset = new Vec3(0, Math.Abs(wig) * 4.0 * env, 0);
                p.FlipperRaiseL = 0.35 + env * 0.65;
                p.FlipperRaiseR = 0.35 + env * 0.65;
                p.FlipperSwingL = 0.55 * env;
                p.FlipperSwingR = 0.55 * env;
                break;
            }
            case "deadpan":
            {
                double settle = BeanEase.Smooth(_stateElapsed / 0.25);
                p.Deadpan = 1.0;
                p.Blush = 0.0;
                p.Squish = 0.94;
                p.Yaw = _yaw * 0.25;
                p.FlipperRaiseL = 0.10;
                p.FlipperRaiseR = 0.10;
                p.FootOffsetL = new Vec3(0.4 * settle, 0, 1.4 * settle);
                p.FootOffsetR = new Vec3(-0.4 * settle, 0, 1.4 * settle);
                break;
            }
            case "pout":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.12, 0.86, 1.0);
                double stomp = Math.Sin(t * 14.0);
                p.Pout = 1.0;
                p.Blush = 1.0;
                p.AngerAlpha = env;
                p.Squish = 0.92 + Math.Abs(stomp) * 0.07;
                p.Roll = stomp * 0.10 * env;
                p.Look = new Vec3(p.Look.X * 0.4, 0.08 * env, -stomp * 0.08);
                p.FlipperRaiseL = 0.55 + env * 0.42;
                p.FlipperRaiseR = 0.55 + env * 0.42;
                p.FootOffsetL = new Vec3(0, Math.Max(0, stomp) * 3.8 * env, 0);
                p.FootOffsetR = new Vec3(0, Math.Max(0, -stomp) * 3.8 * env, 0);
                break;
            }
            case "whimper":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double env = BeanEase.Window(u, 0.0, 0.14, 0.86, 1.0);
                double shiver = Math.Sin(t * 24.0);
                p.Whimper = 1.0;
                p.TearAlpha = env;
                p.Blush = 0.85;
                p.Squish = 0.90 + Math.Sin(t * 5.0) * 0.025;
                p.Roll = shiver * 0.035 * env;
                p.Pitch = 0.10 * env;
                p.Look = new Vec3(p.Look.X * 0.35, 0.14 * env, 0.10 * env);
                p.FlipperRaiseL = 0.25 + env * 0.38;
                p.FlipperRaiseR = 0.25 + env * 0.38;
                p.FlipperSwingL = 0.72 * env;
                p.FlipperSwingR = 0.72 * env;
                break;
            }
        }

        _ = dt;
        return p;
    }
}
