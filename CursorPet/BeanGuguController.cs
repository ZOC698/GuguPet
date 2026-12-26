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
    public int Press; // 0=none, 1=left, 2=right, 3=middle/both
    public int Scroll;
    public int Volume; // !=0 when volume key pressed
    public bool Grab; // left-dragging
    public bool Busy; // system wait cursor
    public bool Reset;
    public string DemoAction;
    public string AiState; // idle / running / waiting / review / failed
}

internal sealed class BeanGuguController
{
    public double X { get; private set; }
    public double Y { get; private set; }
    public string State { get; private set; } = "idle";
    public int HitEvent { get; private set; } // 1=L, 2=R, 3=both on impact frame
    public bool VoiceEvent { get; private set; }
    public BeanPosture Posture { get; private set; } = BeanPosture.Standing();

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

    // Pointer history for shake & petting detection
    private double _lastPtrX, _lastPtrY;
    private bool _hasLastPtr;
    private double _lastMoveDx;
    private int _shakeFlips;
    private double _shakeEnergy;
    private double _shakeWindow;
    private double _petScore;
    private double _petCooldown;
    private double _lastSlapCooldown;
    private bool _hitFired;
    private bool _pendingVolumeCall;
    private string _lastAiState = "idle";
    private double _aiCelebrateTimer;

    public void Step(BeanFrameInput input)
    {
        double dt = BeanEase.Clamp(input.Dt, 0.001, 0.05);
        double unit = Math.Max(0.4, input.Unit);
        HitEvent = 0;
        VoiceEvent = false;

        if (input.Reset || !_hasLastPtr)
        {
            X = BeanEase.Clamp(input.PointerX - 48 * unit, 60, Math.Max(60, input.AreaWidth - 60));
            Y = BeanEase.Clamp(input.PointerY + 26 * unit, 60, Math.Max(60, input.AreaHeight - 60));
            _vx = _vy = 0;
            _lastPtrX = input.PointerX;
            _lastPtrY = input.PointerY;
            _hasLastPtr = true;
            _idleSeconds = 0;
            _shakeFlips = 0;
            _shakeEnergy = 0;
            _petScore = 0;
            State = "idle";
            _stateElapsed = 0;
        }

        double ptrDx = input.PointerX - _lastPtrX;
        double ptrDy = input.PointerY - _lastPtrY;
        double ptrDist = Math.Sqrt(ptrDx * ptrDx + ptrDy * ptrDy);
        double ptrSpeed = ptrDist / dt;
        _lastPtrX = input.PointerX;
        _lastPtrY = input.PointerY;

        if (ptrDist > 1.5 || input.Press != 0 || input.Scroll != 0 || input.Grab || input.Volume != 0)
            _idleSeconds = 0;
        else
            _idleSeconds += dt;

        if (_lastSlapCooldown > 0) _lastSlapCooldown -= dt;
        if (_petCooldown > 0) _petCooldown -= dt;
        if (_sleepPeekTimer > 0) _sleepPeekTimer -= dt;
        if (_aiCelebrateTimer > 0) _aiCelebrateTimer -= dt;

        // Detect AI review transition for a brief celebratory sparkle
        if (!string.Equals(input.AiState, _lastAiState, StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(input.AiState, "review", StringComparison.OrdinalIgnoreCase))
                _aiCelebrateTimer = 2.4;
            _lastAiState = input.AiState ?? "idle";
        }

        // Track horizontal mouse shake reversals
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
            _shakeWindow -= dt;
            if (_shakeWindow <= 0)
            {
                _shakeFlips = 0;
                _shakeEnergy = 0;
            }
        }
        else
        {
            _shakeEnergy *= Math.Exp(-6.0 * dt);
        }

        // Detect gentle head petting (cursor hovering over Gugu's head & gently rubbing)
        double headScreenX = X;
        double headScreenY = Y - 36 * unit;
        double distToHead = Math.Sqrt(
            (input.PointerX - headScreenX) * (input.PointerX - headScreenX) +
            (input.PointerY - headScreenY) * (input.PointerY - headScreenY));
        bool overHead = distToHead < 34 * unit;
        if (overHead && ptrSpeed > 30 * unit && ptrSpeed < 680 * unit && !input.Grab && _petCooldown <= 0)
        {
            _petScore = Math.Min(1.5, _petScore + dt * 2.4);
        }
        else
        {
            _petScore = Math.Max(0, _petScore - dt * 1.8);
        }

        if (input.Volume != 0)
            _pendingVolumeCall = true;

        // Handle explicit demo actions from Control Panel
        if (!string.IsNullOrEmpty(input.DemoAction))
        {
            TriggerDemo(input.DemoAction);
        }

        // Priority action triggers
        bool inLockedAction = State is "roll" or "dizzyFall" or "purrSpin" or "call" or "wake";
        bool inSwat = State is "swatL" or "swatR" or "swatBoth";

        if (!inLockedAction && _shakeFlips >= 5 && _shakeEnergy > 1450 * unit)
        {
            EnterAction("dizzyFall", 1.75);
            _shakeFlips = 0;
            _shakeEnergy = 0;
        }
        else if (!inLockedAction && _shakeFlips >= 4 && _shakeEnergy > 520 * unit && ptrSpeed < 2200 * unit)
        {
            EnterAction("purrSpin", 1.25);
            _shakeFlips = 0;
            _shakeEnergy = 0;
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
            if (State != "dragCookie")
            {
                State = "dragCookie";
                _stateElapsed = 0;
            }
        }
        else if (State == "dragCookie" && !input.Grab)
        {
            State = "idle";
            _stateElapsed = 0;
        }
        else if (_petScore > 0.55 && !inLockedAction && !inSwat && State != "dragCookie")
        {
            if (State != "pet")
            {
                State = "pet";
                _stateElapsed = 0;
            }
        }
        else if (State == "pet" && _petScore < 0.15)
        {
            State = "idle";
            _stateElapsed = 0;
            _petCooldown = 0.5;
        }

        // Advance locked/timed actions
        _stateElapsed += dt;
        if (inLockedAction || inSwat)
        {
            if (inSwat && !_hitFired && _stateElapsed >= 0.16)
            {
                _hitFired = true;
                HitEvent = State == "swatL" ? 1 : State == "swatR" ? 2 : 3;
            }
            if (_stateElapsed >= _actionDuration)
            {
                State = "idle";
                _stateElapsed = 0;
                if (_pendingVolumeCall)
                {
                    _pendingVolumeCall = false;
                    EnterAction("call", 0.95);
                    VoiceEvent = true;
                }
            }
        }

        // Sleep wake / peek logic
        if (State == "sleep")
        {
            if (ptrDist > 16 * unit || input.Press != 0 || input.Scroll != 0 || input.Grab || input.Volume != 0)
            {
                EnterAction("wake", 0.65);
            }
            else if (ptrDist > 2.5 * unit)
            {
                _sleepPeekTimer = 0.85;
            }
        }

        // Pursuit physics (follow mouse to a comfortable offset beside pointer)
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
            _vx = BeanEase.Mix(_vx, dirX * desiredSpeed, BeanEase.Follow(followRate, dt));
            _vy = BeanEase.Mix(_vy, dirY * desiredSpeed, BeanEase.Follow(followRate, dt));

            if (State is "idle" or "sit")
                State = desiredSpeed > 235 * unit ? "run" : "walk";
            else if (State is "walk" or "run")
                State = desiredSpeed > 250 * unit ? "run" : "walk";
        }
        else
        {
            _vx *= Math.Exp(-12.0 * dt);
            _vy *= Math.Exp(-12.0 * dt);
            if (State is "walk" or "run" && Math.Sqrt(_vx * _vx + _vy * _vy) < 18 * unit)
            {
                State = "idle";
                _stateElapsed = 0;
            }
        }

        X = BeanEase.Clamp(X + _vx * dt, 36 * unit, Math.Max(36 * unit, input.AreaWidth - 36 * unit));
        Y = BeanEase.Clamp(Y + _vy * dt, 50 * unit, Math.Max(50 * unit, input.AreaHeight - 24 * unit));

        // Idle progression: idle -> sit -> sleep
        if (State == "idle" && _idleSeconds > 4.2 && !input.Busy)
        {
            State = "sit";
            _stateElapsed = 0;
        }
        else if (State == "sit" && _idleSeconds > 15.0 && !input.Busy)
        {
            State = "sleep";
            _stateElapsed = 0;
        }
        else if (State == "sit" && ptrDist > 10 * unit && dist < restRadius * 1.15)
        {
            // Keep sitting when gently moving cursor nearby so Gugu just turns head to watch!
        }

        // Heading yaw: face travel direction when moving, softly turn 3/4 toward cursor when calm
        double speed = Math.Sqrt(_vx * _vx + _vy * _vy);
        if (speed > 26 * unit)
        {
            // Model space: +X is screen right when yaw = +pi/2, +Z is viewer when yaw = 0
            // Map screen (vx, vy) to 3D yaw so Gugu turns smoothly toward movement while keeping face readable
            _targetYaw = Math.Atan2(_vx, Math.Max(14 * unit, _vy * 0.9 + 38 * unit));
        }
        else if (State is "idle" or "sit" or "swatL" or "swatR" or "swatBoth" or "pet" or "call")
        {
            _targetYaw = BeanEase.Clamp(dx / (140 * unit), -0.68, 0.68);
        }

        double yawDelta = BeanEase.DeltaAngle(_targetYaw - _yaw);
        _yaw += yawDelta * BeanEase.Follow(speed > 30 * unit ? 11.0 : 6.0, dt);

        // Waddle stride phase & scarf spring physics
        double normalizedSpeed = speed / Math.Max(1.0, 180.0 * unit);
        if (normalizedSpeed > 0.08)
            _waddlePhase += dt * (2.6 + normalizedSpeed * 2.2);
        else
            _waddlePhase = BeanEase.Mix(_waddlePhase, Math.Round(_waddlePhase), BeanEase.Follow(8.0, dt));

        double scarfTarget = BeanEase.Clamp(-_vx / (260.0 * unit), -1.1, 1.1);
        _scarfVel += (scarfTarget - _scarfSwing) * 48.0 * dt;
        _scarfVel *= Math.Exp(-7.5 * dt);
        _scarfSwing = BeanEase.Clamp(_scarfSwing + _scarfVel * dt, -1.2, 1.2);

        // Periodic natural blink
        _blinkTimer -= dt;
        if (_blinkTimer <= -0.14)
            _blinkTimer = 2.5 + (Math.Sin(input.Time * 3.7) * 0.5 + 0.5) * 2.4;

        // Build final 3D BeanPosture
        Posture = ComposePosture(input, dt, unit, dx, dy, normalizedSpeed);
    }

    private void TriggerDemo(string demo)
    {
        switch (demo)
        {
            case "swatL": EnterAction("swatL", 0.44); break;
            case "swatR": EnterAction("swatR", 0.44); break;
            case "swatBoth": EnterAction("swatBoth", 0.48); break;
            case "roll": EnterAction("roll", 0.65); break;
            case "call": EnterAction("call", 1.0); VoiceEvent = true; break;
            case "purrSpin": EnterAction("purrSpin", 1.35); break;
            case "dizzyFall": EnterAction("dizzyFall", 1.85); break;
            case "sleep":
                State = "sleep";
                _idleSeconds = 20;
                _stateElapsed = 0;
                break;
            case "wake": EnterAction("wake", 0.72); break;
            case "pet":
                State = "pet";
                _petScore = 1.2;
                _stateElapsed = 0;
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

    private BeanPosture ComposePosture(BeanFrameInput input, double dt, double unit, double dx, double dy, double normSpeed)
    {
        var p = BeanPosture.Standing(_yaw);
        p.Phase = input.Time;
        p.ScarfSwing = _scarfSwing;
        p.ScarfLift = BeanEase.Clamp01(normSpeed * 0.65);

        // Subtle idle breathing
        double breath = Math.Sin(input.Time * 2.7);
        p.Squish = 1.0 + breath * 0.022;
        p.TailWag = Math.Sin(input.Time * 3.2) * 0.25;

        // Eye blink
        if (_blinkTimer < 0)
            p.EyeOpen = 0.08;

        // 3D Head look-at & bean-eye gaze toward cursor
        double lookX = BeanEase.Clamp(dx / (110 * unit) - _yaw * 0.5, -0.42, 0.42);
        double lookY = BeanEase.Clamp((dy + 28 * unit) / (150 * unit), -0.32, 0.26);
        p.Look = new Vec3(lookX, lookY, -lookX * 0.16);
        p.GazeX = BeanEase.Clamp(dx / (95 * unit), -1.0, 1.0);
        p.GazeY = BeanEase.Clamp(-(dy + 24 * unit) / (120 * unit), -1.0, 1.0);

        // AI assistant soft status reflection (non-intrusive!)
        bool aiRunning = string.Equals(input.AiState, "running", StringComparison.OrdinalIgnoreCase);
        bool aiWaiting = string.Equals(input.AiState, "waiting", StringComparison.OrdinalIgnoreCase);
        bool aiFailed = string.Equals(input.AiState, "failed", StringComparison.OrdinalIgnoreCase);
        if (input.Busy || aiRunning)
            p.SpinnerAlpha = 0.92;
        if (aiRunning && State is "idle" or "sit")
            p.Starry = 0.55 + 0.35 * Math.Sin(input.Time * 3.0);
        if (_aiCelebrateTimer > 0 && State is "idle" or "sit")
        {
            p.Starry = 1.0;
            p.HeartsAlpha = BeanEase.Clamp01(_aiCelebrateTimer);
            p.Offset = new Vec3(0, Math.Abs(Math.Sin(input.Time * 9.0)) * 7.5, 0);
            p.FlipperRaiseL = 0.95 + 0.25 * Math.Sin(input.Time * 11.0);
            p.FlipperRaiseR = 0.95 - 0.25 * Math.Sin(input.Time * 11.0);
        }
        else if (aiWaiting && State is "idle" or "sit")
        {
            p.FlipperRaiseL = 1.15 + 0.22 * Math.Sin(input.Time * 8.5);
            p.Look = new Vec3(lookX, -0.1, Math.Sin(input.Time * 4.0) * 0.15);
        }
        else if (aiFailed && State is "idle" or "sit")
        {
            p.Squeeze = 0.9;
            p.Look = new Vec3(lookX, 0.18, 0.12);
        }

        // State-specific 3D choreography
        switch (State)
        {
            case "walk":
            case "run":
            {
                bool running = State == "run";
                double cyc = _waddlePhase * BeanEase.Tau;
                double s = Math.Sin(cyc);
                double c = Math.Cos(cyc);
                double stride = running ? 6.8 : 4.8;
                double lift = running ? 4.8 : 3.2;

                p.Roll = s * (running ? 0.16 : 0.13);
                p.Pitch = running ? 0.16 : 0.08;
                p.Offset = new Vec3(0, Math.Abs(s) * (running ? 3.8 : 2.2), 0);
                p.Squish = 1.0 + Math.Cos(cyc * 2.0) * (running ? 0.065 : 0.038);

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
            case "sit":
            {
                double settle = BeanEase.Smooth(_stateElapsed / 0.35);
                p.Squish = BeanEase.Mix(p.Squish, 0.90 + breath * 0.02, settle);
                p.FootOffsetL = new Vec3(0.8 * settle, 0.8 * settle, 2.6 * settle);
                p.FootOffsetR = new Vec3(-0.8 * settle, 0.8 * settle, 2.6 * settle);
                p.FootPitchL = -0.35 * settle;
                p.FootPitchR = -0.35 * settle;
                p.FlipperRaiseL = 0.08;
                p.FlipperRaiseR = 0.08;
                p.FlipperSwingL = 0.22 * settle;
                p.FlipperSwingR = 0.22 * settle;
                break;
            }
            case "sleep":
            {
                double settle = BeanEase.Smooth(_stateElapsed / 0.55);
                p.Pitch = 0.28 * settle;
                p.Roll = 0.22 * settle;
                p.Squish = 0.86 + Math.Sin(input.Time * 1.45) * 0.03;
                p.Look = new Vec3(0.12 * settle, 0.22 * settle, 0.16 * settle);
                p.FlipperRaiseL = 0.05;
                p.FlipperRaiseR = 0.05;
                p.FlipperSwingL = 0.32;
                p.FlipperSwingR = 0.32;
                p.EyeOpen = _sleepPeekTimer > 0 ? 0.42 : 0.05;
                p.SnoozeAlpha = _sleepPeekTimer > 0 ? 0.2 : settle;
                p.Blush = 0.45;
                break;
            }
            case "wake":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double stretch = Math.Sin(u * Math.PI);
                p.Squish = 1.0 + stretch * 0.20;
                p.Pitch = -0.14 * stretch;
                p.FlipperRaiseL = 0.16 + stretch * 1.25;
                p.FlipperRaiseR = 0.16 + stretch * 1.25;
                p.MouthOpen = stretch * 0.82;
                p.EyeOpen = u < 0.55 ? 0.12 : 1.0;
                p.Happy = stretch * 0.7;
                break;
            }
            case "swatL":
            case "swatR":
            case "swatBoth":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                // 0..0.38 windup, 0.38..0.62 strike, 0.62..1.0 recover
                double windup = BeanEase.Window(u, 0.0, 0.32, 0.44, 0.55);
                double strike = BeanEase.Window(u, 0.34, 0.48, 0.68, 1.0);
                double impact = BeanEase.Window(u, 0.40, 0.48, 0.62, 0.92);
                bool doL = State is "swatL" or "swatBoth";
                bool doR = State is "swatR" or "swatBoth";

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
                if (State == "swatBoth")
                {
                    p.Offset = new Vec3(0, windup * 8.5, 0);
                    p.Happy = 0.75;
                    p.Blush = 0.65;
                }
                else
                {
                    p.Roll = (doL ? -1 : 1) * strike * 0.16;
                }
                break;
            }
            case "dragCookie":
            {
                double pat = Math.Sin(input.Time * 11.5);
                p.CookieAmount = BeanEase.Smooth(_stateElapsed / 0.18);
                p.CookieSpin = input.Time * 1.8;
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
                double spin = BeanEase.Smooth(u) * BeanEase.Tau;
                p.Pitch = spin;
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
                p.Look = new Vec3(lookX * 0.5, -0.26 * env, Math.Sin(u * Math.PI * 3) * 0.08);
                p.MouthOpen = env * (0.68 + 0.28 * bounce);
                p.Squish = 1.0 + env * 0.09;
                p.Offset = new Vec3(0, env * 5.0 * bounce, 0);
                p.FlipperRaiseL = 0.2 + env * 0.95;
                p.FlipperRaiseR = 0.2 + env * 0.95;
                p.CallAlpha = env;
                p.Blush = 0.65;
                break;
            }
            case "pet":
            {
                double wiggle = Math.Sin(input.Time * 7.5);
                p.Squish = 0.91 + Math.Sin(input.Time * 6.0) * 0.03;
                p.Look = new Vec3(lookX * 0.4, -0.18, wiggle * 0.18);
                p.Roll = wiggle * 0.09;
                p.FlipperRaiseL = 0.52 + Math.Abs(wiggle) * 0.28;
                p.FlipperRaiseR = 0.52 + Math.Abs(wiggle) * 0.28;
                p.Happy = 1.0;
                p.Blush = 0.92;
                p.HeartsAlpha = 0.95;
                p.TailWag = wiggle * 1.4;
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
                p.Happy = 1.0;
                p.Blush = 0.95;
                p.HeartsAlpha = env;
                break;
            }
            case "dizzyFall":
            {
                double u = BeanEase.Clamp01(_stateElapsed / Math.Max(0.1, _actionDuration));
                double fall = BeanEase.Window(u, 0.0, 0.22, 0.78, 1.0);
                double kick = Math.Sin(input.Time * 16.0);
                p.Pitch = -1.18 * fall;
                p.Roll = Math.Sin(u * Math.PI * 3.0) * 0.22 * fall;
                p.Pivot = 24.0;
                p.FlipperRaiseL = 0.95 * fall + kick * 0.25;
                p.FlipperRaiseR = 0.95 * fall - kick * 0.25;
                p.FootOffsetL = new Vec3(0, kick * 2.5 * fall, 4.0 * fall);
                p.FootOffsetR = new Vec3(0, -kick * 2.5 * fall, 4.0 * fall);
                p.Dizzy = fall;
                p.StarsAlpha = fall;
                p.MouthOpen = 0.45 * fall;
                break;
            }
        }

        return p;
    }
}
