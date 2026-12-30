using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GuguPet.Platform;

namespace GuguPet.Desktop.Platform;

/// <summary>
/// Pure-C# Linux platform bridge:
///   - X11: libX11 + libXext (XShape input-region click-through, XQueryPointer global cursor/buttons,
///     _NET_ACTIVE_WINDOW foreground window edge bounds)
///   - Wayland: automatic detection with graceful fallback to Autonomous Mode (Mode 1)
///   - Audio: auto-probed PipeWire (pw-play) / PulseAudio (paplay) / ALSA (aplay)
///   - Music: MPRIS via playerctl (when installed)
///   - Autostart: ~/.config/autostart/gugupet.desktop
/// </summary>
internal sealed class LinuxPlatformHost : IPlatformHost
{
    private const string X11Lib = "libX11.so.6";
    private const string XextLib = "libXext.so.6";

    private const int ShapeInput = 2;
    private const int ShapeSet = 0;
    private const int ShapeBounding = 0;
    private const uint Button1Mask = 1u << 8;
    private const uint Button2Mask = 1u << 9;
    private const uint Button3Mask = 1u << 10;

    private readonly object _xGate = new();
    private readonly bool _isWayland;
    private readonly bool _hasX11;
    private IntPtr _display;
    private IntPtr _rootWindow;
    private IntPtr _atomNetActiveWindow;

    private System.Threading.Timer? _musicTimer;
    private Action<MusicSessionSnapshot>? _musicCallback;
    private MusicSessionSnapshot _lastMusic = MusicSessionSnapshot.Empty;

    public string OsLabel => $"Linux ({RuntimeInformation.ProcessArchitecture})";
    public string DisplayServer => _isWayland
        ? (_hasX11 ? "Wayland (XWayland)" : "Wayland")
        : (_hasX11 ? "X11" : "Headless");

    public bool SupportsCursorFollow => _hasX11 && !_isWayland;
    public bool SupportsWindowPerch => _hasX11 && !_isWayland;
    public bool SupportsHideFromCapture => false;
    public bool SupportsGlobalInputHook => _hasX11 && !_isWayland;
    public bool HasAccessibilityPermission => true;

    public string? PlatformLimitationNotice => _isWayland
        ? "Wayland session detected: Autonomous Mode (Mode 1) works out of the box, while global Cursor-Follow and active-window edge perch require an X11 session due to Wayland security isolation."
        : null;

    public LinuxPlatformHost()
    {
        var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "";
        var waylandDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? "";
        _isWayland = sessionType.Equals("wayland", StringComparison.OrdinalIgnoreCase) ||
                     !string.IsNullOrWhiteSpace(waylandDisplay);

        try
        {
            var dispEnv = Environment.GetEnvironmentVariable("DISPLAY");
            if (!string.IsNullOrWhiteSpace(dispEnv))
            {
                _display = XOpenDisplay(IntPtr.Zero);
                if (_display != IntPtr.Zero)
                {
                    _rootWindow = XDefaultRootWindow(_display);
                    _atomNetActiveWindow = XInternAtom(_display, "_NET_ACTIVE_WINDOW", false);
                    _hasX11 = true;
                }
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Warn($"Linux X11 initialization skipped: {ex.Message}");
            _display = IntPtr.Zero;
            _hasX11 = false;
        }
    }

    public string RunNativeProbe()
    {
        bool xCursor = TryGetGlobalCursorPosition(out var cx, out var cy);
        using var audio = CreateAudioBackend();
        return $"Linux Native Probe OK (displayServer={DisplayServer}, x11={_hasX11}, cursor={xCursor} [{cx:0},{cy:0}], audio={audio.BackendName}:{audio.IsAvailable})";
    }

    public void OpenAccessibilitySettings() { }

    public void ConfigureOverlayWindow(IntPtr nativeHandle, bool clickThrough, bool hideFromCapture, bool stayOnTop)
    {
        if (!_hasX11 || _display == IntPtr.Zero || nativeHandle == IntPtr.Zero) return;
        lock (_xGate)
        {
            try
            {
                if (clickThrough)
                {
                    // Set empty input shape -> full click-through on X11!
                    XShapeCombineRectangles(_display, nativeHandle, ShapeInput, 0, 0, IntPtr.Zero, 0, ShapeSet, 0);
                }
                else
                {
                    // Restore normal input shape matching window bounds
                    XShapeCombineMask(_display, nativeHandle, ShapeInput, 0, 0, IntPtr.Zero, ShapeSet);
                }
                XFlush(_display);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Warn($"Linux XShape click-through toggle failed: {ex.Message}");
            }
        }
    }

    public bool TryGetGlobalCursorPosition(out double x, out double y)
    {
        x = 0;
        y = 0;
        if (!_hasX11 || _display == IntPtr.Zero) return false;
        lock (_xGate)
        {
            try
            {
                if (XQueryPointer(_display, _rootWindow, out _, out _, out int rx, out int ry, out _, out _, out _))
                {
                    x = rx;
                    y = ry;
                    return true;
                }
            }
            catch { }
        }
        return false;
    }

    public GlobalInputSample PollGlobalInput()
    {
        if (!_hasX11 || _display == IntPtr.Zero) return default;
        lock (_xGate)
        {
            try
            {
                if (XQueryPointer(_display, _rootWindow, out _, out _, out _, out _, out _, out _, out uint mask))
                {
                    bool left = (mask & Button1Mask) != 0;
                    bool middle = (mask & Button2Mask) != 0;
                    bool right = (mask & Button3Mask) != 0;
                    return new GlobalInputSample(left, right, middle, 0, false);
                }
            }
            catch { }
        }
        return default;
    }

    public bool TryGetForegroundWindowTopEdge(IntPtr ownWindowHandle, out ForegroundWindowRect rect)
    {
        rect = default;
        if (!_hasX11 || _display == IntPtr.Zero || _atomNetActiveWindow == IntPtr.Zero) return false;
        lock (_xGate)
        {
            try
            {
                int status = XGetWindowProperty(
                    _display, _rootWindow, _atomNetActiveWindow,
                    0, 1, false, IntPtr.Zero,
                    out _, out int actualFormat, out ulong nitems, out _, out IntPtr prop);
                if (status != 0 || prop == IntPtr.Zero) return false;
                try
                {
                    if (nitems == 0 || actualFormat != 32) return false;
                    IntPtr activeWin = Marshal.ReadIntPtr(prop);
                    if (activeWin == IntPtr.Zero || activeWin == ownWindowHandle || activeWin == _rootWindow)
                        return false;

                    if (XGetGeometry(_display, activeWin, out _, out _, out _, out uint w, out uint h, out _, out _) == 0)
                        return false;
                    if (w < 260 || h < 160) return false;

                    if (!XTranslateCoordinates(_display, activeWin, _rootWindow, 0, 0, out int absX, out int absY, out _))
                        return false;

                    rect = new ForegroundWindowRect(activeWin, absX, absY, absX + w, absY + h);
                    return true;
                }
                finally { XFree(prop); }
            }
            catch
            {
                return false;
            }
        }
    }

    public void StartMusicSync(Action<MusicSessionSnapshot> onChanged)
    {
        _musicCallback = onChanged;
        _musicTimer?.Dispose();
        if (FindExecutable("playerctl") is null) return;
        _musicTimer = new System.Threading.Timer(_ => PollMusic(), null, 500, 3500);
    }

    public void StopMusicSync()
    {
        _musicTimer?.Dispose();
        _musicTimer = null;
        _musicCallback = null;
    }

    private void PollMusic()
    {
        try
        {
            var raw = RunCapture("playerctl", new[] { "metadata", "--format", "{{playerName}}|{{status}}|{{title}}|{{artist}}" }, 600);
            MusicSessionSnapshot next = MusicSessionSnapshot.Empty;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parts = raw.Trim().Split('|');
                if (parts.Length >= 4)
                {
                    bool playing = parts[1].Equals("Playing", StringComparison.OrdinalIgnoreCase);
                    next = new MusicSessionSnapshot(true, playing, parts[2], parts[3], parts[0]);
                }
            }
            if (next != _lastMusic)
            {
                _lastMusic = next;
                _musicCallback?.Invoke(next);
            }
        }
        catch { }
    }

    public void SendMediaCommand(MediaCommand command)
    {
        var verb = command switch
        {
            MediaCommand.Previous => "previous",
            MediaCommand.Next => "next",
            _ => "play-pause"
        };
        try { RunCapture("playerctl", new[] { verb }, 600); } catch { }
    }

    private static string DesktopEntryPath
    {
        get
        {
            var cfg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrWhiteSpace(cfg))
                cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            return Path.Combine(cfg, "autostart", "gugupet.desktop");
        }
    }

    public bool GetAutoStartEnabled() => File.Exists(DesktopEntryPath);

    public void SetAutoStartEnabled(bool enabled)
    {
        try
        {
            var path = DesktopEntryPath;
            if (!enabled)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
            var exe = !string.IsNullOrWhiteSpace(appImage) ? appImage : Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var content =
                "[Desktop Entry]\n" +
                "Type=Application\n" +
                "Name=GuguPet\n" +
                "Comment=Gugu desktop companion\n" +
                $"Exec=\"{exe}\"\n" +
                "Terminal=false\n" +
                "X-GNOME-Autostart-enabled=true\n";
            File.WriteAllText(path, content, Encoding.UTF8);
        }
        catch (Exception ex) { DiagnosticLogger.Warn($"Linux SetAutoStartEnabled failed: {ex.Message}"); }
    }

    public void OpenPathOrUrl(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        try { Process.Start("xdg-open", target); }
        catch (Exception ex) { DiagnosticLogger.Warn($"Linux xdg-open failed: {ex.Message}"); }
    }

    public void ActivateAgentApp(string source)
    {
        var hint = source.ToLowerInvariant() switch
        {
            "antigravity" => "antigravity",
            "dsh" => "dsh",
            _ => "codex"
        };
        try { RunCapture("wmctrl", new[] { "-a", hint }, 500); } catch { }
    }

    public IAudioBackend CreateAudioBackend() => new LinuxCliAudioBackend();

    public void Dispose()
    {
        StopMusicSync();
        lock (_xGate)
        {
            if (_display != IntPtr.Zero)
            {
                try { XCloseDisplay(_display); } catch { }
                _display = IntPtr.Zero;
            }
        }
    }

    internal static string? FindExecutable(string name)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var full = Path.Combine(dir, name);
            if (File.Exists(full)) return full;
        }
        return null;
    }

    private static string? RunCapture(string cmd, string[] args, int timeoutMs)
    {
        var exe = FindExecutable(cmd);
        if (exe is null) return null;
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi);
        if (proc is null) return null;
        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(true); } catch { }
            return null;
        }
        return proc.ExitCode == 0 ? proc.StandardOutput.ReadToEnd() : null;
    }

    private sealed class LinuxCliAudioBackend : IAudioBackend
    {
        private readonly object _gate = new();
        private readonly string? _playerPath;
        private readonly string _playerName;
        private readonly string _tempDir;
        private Process? _activeProc;
        private int _seq;
        private bool _disposed;

        public string BackendName => _playerPath is not null ? $"Linux ({_playerName})" : "Linux (No audio CLI found)";
        public bool IsAvailable => _playerPath is not null;

        public LinuxCliAudioBackend()
        {
            foreach (var candidate in new[] { "pw-play", "paplay", "aplay" })
            {
                var found = FindExecutable(candidate);
                if (found is not null)
                {
                    _playerPath = found;
                    _playerName = candidate;
                    break;
                }
            }
            _playerName ??= "none";
            _tempDir = Path.Combine(Path.GetTempPath(), $"gugupet-audio-{Environment.ProcessId}");
            try { Directory.CreateDirectory(_tempDir); } catch { }
        }

        public void PlayWav(byte[] wavBytes)
        {
            if (_playerPath is null || wavBytes.Length < 44) return;
            lock (_gate)
            {
                if (_disposed) return;
                KillActiveLocked();
                var file = Path.Combine(_tempDir, $"clip-{(_seq++ & 3)}.wav");
                File.WriteAllBytes(file, wavBytes);
                var psi = new ProcessStartInfo(_playerPath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                if (_playerName == "aplay") psi.ArgumentList.Add("-q");
                psi.ArgumentList.Add(file);
                _activeProc = Process.Start(psi);
            }
        }

        public void Stop()
        {
            lock (_gate) KillActiveLocked();
        }

        private void KillActiveLocked()
        {
            if (_activeProc is null) return;
            try { if (!_activeProc.HasExited) _activeProc.Kill(true); } catch { }
            try { _activeProc.Dispose(); } catch { }
            _activeProc = null;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                KillActiveLocked();
            }
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }
    }

    [DllImport(X11Lib)] private static extern IntPtr XOpenDisplay(IntPtr displayName);
    [DllImport(X11Lib)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(X11Lib)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
    [DllImport(X11Lib)] private static extern int XFlush(IntPtr display);
    [DllImport(X11Lib)] private static extern int XFree(IntPtr data);
    [DllImport(X11Lib)] private static extern IntPtr XInternAtom(IntPtr display, [MarshalAs(UnmanagedType.LPUTF8Str)] string atomName, bool onlyIfExists);
    [DllImport(X11Lib)] private static extern bool XQueryPointer(
        IntPtr display, IntPtr w,
        out IntPtr rootReturn, out IntPtr childReturn,
        out int rootX, out int rootY,
        out int winX, out int winY,
        out uint maskReturn);
    [DllImport(X11Lib)] private static extern int XGetWindowProperty(
        IntPtr display, IntPtr w, IntPtr property,
        long longOffset, long longLength, bool delete, IntPtr reqType,
        out IntPtr actualType, out int actualFormat, out ulong nitems, out ulong bytesAfter, out IntPtr propReturn);
    [DllImport(X11Lib)] private static extern int XGetGeometry(
        IntPtr display, IntPtr drawable, out IntPtr root,
        out int x, out int y, out uint width, out uint height, out uint borderWidth, out uint depth);
    [DllImport(X11Lib)] private static extern bool XTranslateCoordinates(
        IntPtr display, IntPtr srcW, IntPtr destW, int srcX, int srcY,
        out int destX, out int destY, out IntPtr childReturn);

    [DllImport(XextLib)] private static extern void XShapeCombineRectangles(
        IntPtr display, IntPtr dest, int destKind, int xOff, int yOff,
        IntPtr rectangles, int nRects, int op, int ordering);
    [DllImport(XextLib)] private static extern void XShapeCombineMask(
        IntPtr display, IntPtr dest, int destKind, int xOff, int yOff,
        IntPtr srcPixmap, int op);
}
