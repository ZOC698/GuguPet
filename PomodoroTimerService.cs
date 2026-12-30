using System.Threading;

namespace GuguPet;

public enum PomodoroPhase
{
    Idle,
    Focus,
    Break
}

public sealed record PomodoroSnapshot(
    PomodoroPhase Phase,
    bool IsRunning,
    bool IsPaused,
    TimeSpan Remaining,
    TimeSpan Total,
    int FocusMinutes,
    int BreakMinutes,
    int CompletedSessions)
{
    public bool IsActive => Phase != PomodoroPhase.Idle;
    public double Progress => Total.TotalSeconds > 0
        ? Math.Clamp(1.0 - Remaining.TotalSeconds / Total.TotalSeconds, 0.0, 1.0)
        : 0.0;
    public string RemainingText
    {
        get
        {
            var clamped = Remaining < TimeSpan.Zero ? TimeSpan.Zero : Remaining;
            int totalSec = (int)Math.Ceiling(clamped.TotalSeconds);
            return $"{totalSec / 60:00}:{totalSec % 60:00}";
        }
    }
}

/// <summary>
/// Lightweight, deterministic Pomodoro focus/break timer with testable clock injection.
/// </summary>
public sealed class PomodoroTimerService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly System.Threading.Timer? _timer;
    private readonly object _gate = new();

    private PomodoroPhase _phase = PomodoroPhase.Idle;
    private bool _isRunning;
    private bool _isPaused;
    private int _focusMinutes = 25;
    private int _breakMinutes = 5;
    private int _completedSessions;
    private TimeSpan _total = TimeSpan.FromMinutes(25);
    private TimeSpan _remaining = TimeSpan.FromMinutes(25);
    private DateTimeOffset _endTime;
    private bool _disposed;

    public event Action<PomodoroSnapshot>? Changed;
    public event Action<PomodoroPhase, int>? PhaseCompleted;

    public PomodoroTimerService(int focusMinutes = 25, int breakMinutes = 5, bool enableBackgroundTimer = true)
        : this(focusMinutes, breakMinutes, () => DateTimeOffset.UtcNow, enableBackgroundTimer)
    {
    }

    internal PomodoroTimerService(
        int focusMinutes,
        int breakMinutes,
        Func<DateTimeOffset> clock,
        bool enableBackgroundTimer)
    {
        _clock = clock;
        _focusMinutes = Math.Clamp(focusMinutes, 1, 120);
        _breakMinutes = Math.Clamp(breakMinutes, 1, 60);
        _total = TimeSpan.FromMinutes(_focusMinutes);
        _remaining = _total;
        if (enableBackgroundTimer)
            _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250));
    }

    public PomodoroSnapshot Current
    {
        get { lock (_gate) return BuildSnapshotLocked(); }
    }

    public void Configure(int focusMinutes, int breakMinutes)
    {
        PomodoroSnapshot snap;
        lock (_gate)
        {
            _focusMinutes = Math.Clamp(focusMinutes, 1, 120);
            _breakMinutes = Math.Clamp(breakMinutes, 1, 60);
            if (_phase == PomodoroPhase.Idle)
            {
                _total = TimeSpan.FromMinutes(_focusMinutes);
                _remaining = _total;
            }
            snap = BuildSnapshotLocked();
        }
        Changed?.Invoke(snap);
    }

    public void StartFocus()
    {
        PomodoroSnapshot snap;
        lock (_gate)
        {
            _phase = PomodoroPhase.Focus;
            _total = TimeSpan.FromMinutes(_focusMinutes);
            _remaining = _total;
            _endTime = _clock() + _remaining;
            _isRunning = true;
            _isPaused = false;
            snap = BuildSnapshotLocked();
        }
        Changed?.Invoke(snap);
    }

    public void StartBreak()
    {
        PomodoroSnapshot snap;
        lock (_gate)
        {
            _phase = PomodoroPhase.Break;
            _total = TimeSpan.FromMinutes(_breakMinutes);
            _remaining = _total;
            _endTime = _clock() + _remaining;
            _isRunning = true;
            _isPaused = false;
            snap = BuildSnapshotLocked();
        }
        Changed?.Invoke(snap);
    }

    public void TogglePause()
    {
        PomodoroSnapshot? snap = null;
        lock (_gate)
        {
            if (_phase == PomodoroPhase.Idle) return;
            var now = _clock();
            if (_isRunning)
            {
                _remaining = _endTime > now ? _endTime - now : TimeSpan.Zero;
                _isRunning = false;
                _isPaused = true;
            }
            else if (_isPaused)
            {
                _endTime = now + _remaining;
                _isRunning = true;
                _isPaused = false;
            }
            snap = BuildSnapshotLocked();
        }
        if (snap is not null) Changed?.Invoke(snap);
    }

    public void ToggleQuick()
    {
        bool idle;
        lock (_gate) idle = _phase == PomodoroPhase.Idle;
        if (idle) StartFocus();
        else TogglePause();
    }

    public void Reset()
    {
        PomodoroSnapshot snap;
        lock (_gate)
        {
            _phase = PomodoroPhase.Idle;
            _isRunning = false;
            _isPaused = false;
            _total = TimeSpan.FromMinutes(_focusMinutes);
            _remaining = _total;
            snap = BuildSnapshotLocked();
        }
        Changed?.Invoke(snap);
    }

    public void Tick()
    {
        PomodoroSnapshot? changedSnap = null;
        PomodoroPhase? completedPhase = null;
        int completedCount = 0;

        lock (_gate)
        {
            if (_disposed || !_isRunning || _phase == PomodoroPhase.Idle) return;
            var now = _clock();
            var rem = _endTime - now;
            if (rem <= TimeSpan.Zero)
            {
                completedPhase = _phase;
                if (_phase == PomodoroPhase.Focus)
                {
                    _completedSessions++;
                    completedCount = _completedSessions;
                    // Automatically transition into the scheduled break timer.
                    _phase = PomodoroPhase.Break;
                    _total = TimeSpan.FromMinutes(_breakMinutes);
                    _remaining = _total;
                    _endTime = now + _remaining;
                    _isRunning = true;
                    _isPaused = false;
                }
                else
                {
                    completedCount = _completedSessions;
                    _phase = PomodoroPhase.Idle;
                    _isRunning = false;
                    _isPaused = false;
                    _total = TimeSpan.FromMinutes(_focusMinutes);
                    _remaining = _total;
                }
                changedSnap = BuildSnapshotLocked();
            }
            else
            {
                int prevSec = (int)Math.Ceiling(_remaining.TotalSeconds);
                int nextSec = (int)Math.Ceiling(rem.TotalSeconds);
                _remaining = rem;
                if (nextSec != prevSec)
                    changedSnap = BuildSnapshotLocked();
            }
        }

        if (changedSnap is not null) Changed?.Invoke(changedSnap);
        if (completedPhase.HasValue) PhaseCompleted?.Invoke(completedPhase.Value, completedCount);
    }

    private PomodoroSnapshot BuildSnapshotLocked() =>
        new(_phase, _isRunning, _isPaused, _remaining, _total, _focusMinutes, _breakMinutes, _completedSessions);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _timer?.Dispose();
    }
}
