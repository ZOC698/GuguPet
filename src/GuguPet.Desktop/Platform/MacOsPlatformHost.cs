using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using GuguPet.Platform;

namespace GuguPet.Desktop.Platform;

/// <summary>
/// Pure-C# macOS native platform bridge using libobjc / AppKit / CoreGraphics /
/// ApplicationServices + /usr/bin/afplay (zero external native dylibs required).
/// Every native call is wrapped in try/catch so missing permissions or OS quirks
/// degrade gracefully without crashing the companion.
/// </summary>
internal sealed class MacOsPlatformHost : IPlatformHost
{
    private const string ObjCLib = "/usr/lib/libobjc.A.dylib";
    private const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string AppServicesLib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

    // NSWindowCollectionBehavior flags
    private const ulong CollectionCanJoinAllSpaces = 1UL << 0;
    private const ulong CollectionStationary = 1UL << 4;
    private const ulong CollectionFullScreenAuxiliary = 1UL << 8;

    private const long NsFloatingWindowLevel = 3;
    private const long NsNormalWindowLevel = 0;
    private const ulong NsWindowSharingNone = 0;
    private const ulong NsWindowSharingReadOnly = 1;

    private const uint CgEventSourceCombinedSessionState = 1;

    // CGEventTap constants (optional scroll-wheel global capture when Accessibility is granted)
    private const int CgSessionEventTap = 1;
    private const int CgHeadInsertEventTap = 0;
    private const int CgEventTapOptionListenOnly = 1;
    private const ulong CgEventMaskScrollWheel = 1UL << 22;
    private const int CgScrollWheelDeltaAxis1 = 11;

    private readonly object _gate = new();
    private int _accumulatedWheel;
    private Thread? _eventTapThread;
    private IntPtr _tapRunLoop;
    private bool _tapStarted;
    private bool _disposed;
    private GCHandle _tapCallbackHandle;

    private System.Threading.Timer? _musicTimer;
    private Action<MusicSessionSnapshot>? _musicCallback;
    private MusicSessionSnapshot _lastMusic = MusicSessionSnapshot.Empty;

    // Cached foreground window poll (avoid spawning osascript/CG overhead every 16ms)
    private DateTimeOffset _lastFgQuery = DateTimeOffset.MinValue;
    private bool _cachedFgValid;
    private ForegroundWindowRect _cachedFgRect;

    public string OsLabel => $"macOS ({RuntimeInformation.ProcessArchitecture})";
    public string DisplayServer => "Quartz / AppKit";
    public bool SupportsCursorFollow => true;
    public bool SupportsWindowPerch => true;
    public bool SupportsHideFromCapture => true;
    public bool SupportsGlobalInputHook => true;

    public bool HasAccessibilityPermission
    {
        get
        {
            try { return AXIsProcessTrusted(); }
            catch { return false; }
        }
    }

    public string? PlatformLimitationNotice => HasAccessibilityPermission
        ? null
        : "Grant Accessibility permission in System Settings to enable global scroll-roll & cursor-follow across all apps. Autonomous mode works out of the box.";

    public string RunNativeProbe()
    {
        bool ax = HasAccessibilityPermission;
        bool cursorOk = TryGetGlobalCursorPosition(out var cx, out var cy);
        bool objcOk = sel_registerName("setIgnoresMouseEvents:") != IntPtr.Zero;
        using var audio = CreateAudioBackend();
        return $"macOS Native Probe OK (objc={objcOk}, ax={ax}, cursor={cursorOk} [{cx:0},{cy:0}], audio={audio.BackendName}:{audio.IsAvailable})";
    }

    public void OpenAccessibilitySettings()
    {
        OpenPathOrUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility");
    }

    public void ConfigureOverlayWindow(IntPtr nativeHandle, bool clickThrough, bool hideFromCapture, bool stayOnTop)
    {
        if (nativeHandle == IntPtr.Zero) return;
        try
        {
            IntPtr nsWindow = ResolveNsWindow(nativeHandle);
            if (nsWindow == IntPtr.Zero) return;

            objc_msgSend_void_bool(nsWindow, sel_registerName("setIgnoresMouseEvents:"), clickThrough);
            objc_msgSend_void_long(nsWindow, sel_registerName("setLevel:"), stayOnTop ? NsFloatingWindowLevel : NsNormalWindowLevel);
            objc_msgSend_void_ulong(
                nsWindow,
                sel_registerName("setCollectionBehavior:"),
                CollectionCanJoinAllSpaces | CollectionStationary | CollectionFullScreenAuxiliary);
            objc_msgSend_void_ulong(
                nsWindow,
                sel_registerName("setSharingType:"),
                hideFromCapture ? NsWindowSharingNone : NsWindowSharingReadOnly);
            objc_msgSend_void_bool(nsWindow, sel_registerName("setHasShadow:"), false);
            objc_msgSend_void_bool(nsWindow, sel_registerName("setOpaque:"), false);

            if (clickThrough)
                EnsureEventTapStarted();
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Warn($"macOS ConfigureOverlayWindow failed: {ex.Message}");
        }
    }

    private static IntPtr ResolveNsWindow(IntPtr handle)
    {
        // Avalonia's TryGetPlatformHandle() on macOS may return NSWindow* or NSView*.
        IntPtr selWindow = sel_registerName("window");
        if (objc_msgSend_bool_ptr(handle, sel_registerName("respondsToSelector:"), selWindow))
        {
            IntPtr win = objc_msgSend_ptr(handle, selWindow);
            if (win != IntPtr.Zero) return win;
        }
        return handle;
    }

    public bool TryGetGlobalCursorPosition(out double x, out double y)
    {
        try
        {
            IntPtr ev = CGEventCreate(IntPtr.Zero);
            if (ev != IntPtr.Zero)
            {
                try
                {
                    var pt = CGEventGetLocation(ev);
                    x = pt.X;
                    y = pt.Y;
                    return true;
                }
                finally { CFRelease(ev); }
            }
        }
        catch { }
        x = 0;
        y = 0;
        return false;
    }

    public GlobalInputSample PollGlobalInput()
    {
        bool left = false, right = false, middle = false;
        try
        {
            left = CGEventSourceButtonState(CgEventSourceCombinedSessionState, 0);
            right = CGEventSourceButtonState(CgEventSourceCombinedSessionState, 1);
            middle = CGEventSourceButtonState(CgEventSourceCombinedSessionState, 2);
        }
        catch { }

        int wheel = Interlocked.Exchange(ref _accumulatedWheel, 0);
        return new GlobalInputSample(left, right, middle, wheel, false);
    }

    private void EnsureEventTapStarted()
    {
        lock (_gate)
        {
            if (_tapStarted || _disposed || !HasAccessibilityPermission) return;
            _tapStarted = true;
        }

        _eventTapThread = new Thread(RunEventTapLoop)
        {
            IsBackground = true,
            Name = "GuguPet.MacEventTap"
        };
        _eventTapThread.Start();
    }

    private void RunEventTapLoop()
    {
        try
        {
            CGEventTapCallBack cb = OnEventTapCallback;
            _tapCallbackHandle = GCHandle.Alloc(cb);
            IntPtr tap = CGEventTapCreate(
                CgSessionEventTap,
                CgHeadInsertEventTap,
                CgEventTapOptionListenOnly,
                CgEventMaskScrollWheel,
                cb,
                IntPtr.Zero);
            if (tap == IntPtr.Zero)
            {
                DiagnosticLogger.Info("macOS CGEventTap unavailable (will continue without global scroll capture).");
                return;
            }

            IntPtr source = CFMachPortCreateRunLoopSource(IntPtr.Zero, tap, 0);
            if (source == IntPtr.Zero)
            {
                CFRelease(tap);
                return;
            }

            _tapRunLoop = CFRunLoopGetCurrent();
            IntPtr mode = GetDefaultRunLoopMode();
            CFRunLoopAddSource(_tapRunLoop, source, mode);
            CGEventTapEnable(tap, true);
            CFRunLoopRun();

            CFRelease(source);
            CFRelease(tap);
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Warn($"macOS CGEventTap loop ended: {ex.Message}");
        }
        finally
        {
            if (_tapCallbackHandle.IsAllocated) _tapCallbackHandle.Free();
        }
    }

    private IntPtr OnEventTapCallback(IntPtr proxy, uint type, IntPtr cgEvent, IntPtr userInfo)
    {
        try
        {
            if (cgEvent != IntPtr.Zero)
            {
                long delta = CGEventGetIntegerValueField(cgEvent, CgScrollWheelDeltaAxis1);
                if (delta != 0)
                    Interlocked.Add(ref _accumulatedWheel, (int)Math.Clamp(delta * 30, -360, 360));
            }
        }
        catch { }
        return cgEvent;
    }

    private static IntPtr GetDefaultRunLoopMode()
    {
        if (NativeLibrary.TryLoad(CoreFoundationLib, out var cf) &&
            NativeLibrary.TryGetExport(cf, "kCFRunLoopDefaultMode", out var sym))
            return Marshal.ReadIntPtr(sym);
        return IntPtr.Zero;
    }

    public bool TryGetForegroundWindowTopEdge(IntPtr ownWindowHandle, out ForegroundWindowRect rect)
    {
        var now = DateTimeOffset.UtcNow;
        if ((now - _lastFgQuery).TotalMilliseconds < 350)
        {
            rect = _cachedFgRect;
            return _cachedFgValid;
        }
        _lastFgQuery = now;
        _cachedFgValid = false;
        rect = default;

        if (!HasAccessibilityPermission) return false;

        try
        {
            // Uses System Events (when Accessibility granted) to read frontmost window position & size safely.
            const string script =
                "tell application \"System Events\" to tell (first application process whose frontmost is true) to " +
                "if (count of windows) > 0 then set {p, s} to {position of window 1, size of window 1} & " +
                "return (item 1 of p as text) & \",\" & (item 2 of p as text) & \",\" & (item 1 of s as text) & \",\" & (item 2 of s as text) & \",\" & (unix id as text)";
            var output = RunProcessCapture("/usr/bin/osascript", new[] { "-e", script }, 300);
            if (!string.IsNullOrWhiteSpace(output))
            {
                var parts = output.Trim().Split(',');
                if (parts.Length >= 5 &&
                    double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                    double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) &&
                    double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var h) &&
                    int.TryParse(parts[4], out var pid) &&
                    pid != Environment.ProcessId &&
                    w >= 260 && h >= 160)
                {
                    _cachedFgRect = new ForegroundWindowRect(new IntPtr(pid), x, y, x + w, y + h);
                    _cachedFgValid = true;
                    rect = _cachedFgRect;
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    public void StartMusicSync(Action<MusicSessionSnapshot> onChanged)
    {
        _musicCallback = onChanged;
        _musicTimer?.Dispose();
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
            const string script =
                "if application \"Spotify\" is running then\n" +
                "  tell application \"Spotify\" to return \"Spotify|\" & (player state as string) & \"|\" & (name of current track as string) & \"|\" & (artist of current track as string)\n" +
                "else if application \"Music\" is running then\n" +
                "  tell application \"Music\" to return \"Apple Music|\" & (player state as string) & \"|\" & (name of current track as string) & \"|\" & (artist of current track as string)\n" +
                "end if";
            var raw = RunProcessCapture("/usr/bin/osascript", new[] { "-e", script }, 700);
            MusicSessionSnapshot next = MusicSessionSnapshot.Empty;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parts = raw.Trim().Split('|');
                if (parts.Length >= 4)
                {
                    bool playing = parts[1].Equals("playing", StringComparison.OrdinalIgnoreCase);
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
            MediaCommand.Previous => "previous track",
            MediaCommand.Next => "next track",
            _ => "playpause"
        };
        var app = _lastMusic.SourceApp == "Apple Music" ? "Music" : "Spotify";
        try
        {
            RunProcessCapture("/usr/bin/osascript", new[] { "-e", $"if application \"{app}\" is running then tell application \"{app}\" to {verb}" }, 700);
        }
        catch { }
    }

    private static string LaunchAgentPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "LaunchAgents", "com.gugupet.agent.plist");

    public bool GetAutoStartEnabled() => File.Exists(LaunchAgentPath);

    public void SetAutoStartEnabled(bool enabled)
    {
        try
        {
            var plist = LaunchAgentPath;
            if (!enabled)
            {
                if (File.Exists(plist)) File.Delete(plist);
                return;
            }
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(plist)!);
            var xml =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                "<plist version=\"1.0\">\n<dict>\n" +
                "  <key>Label</key><string>com.gugupet.agent</string>\n" +
                "  <key>ProgramArguments</key><array><string>" + System.Security.SecurityElement.Escape(exe) + "</string></array>\n" +
                "  <key>RunAtLoad</key><true/>\n" +
                "</dict>\n</plist>\n";
            File.WriteAllText(plist, xml, Encoding.UTF8);
        }
        catch (Exception ex) { DiagnosticLogger.Warn($"macOS SetAutoStartEnabled failed: {ex.Message}"); }
    }

    public void OpenPathOrUrl(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        try { Process.Start("/usr/bin/open", target); }
        catch (Exception ex) { DiagnosticLogger.Warn($"macOS open failed: {ex.Message}"); }
    }

    public void ActivateAgentApp(string source)
    {
        var appName = source.ToLowerInvariant() switch
        {
            "antigravity" => "Antigravity",
            "dsh" => "DSH",
            _ => "Codex"
        };
        try { Process.Start("/usr/bin/open", $"-a \"{appName}\""); }
        catch { }
    }

    public IAudioBackend CreateAudioBackend() => new MacOsAfplayAudioBackend();

    public void Dispose()
    {
        _disposed = true;
        StopMusicSync();
        try
        {
            if (_tapRunLoop != IntPtr.Zero)
                CFRunLoopStop(_tapRunLoop);
        }
        catch { }
    }

    private static string? RunProcessCapture(string fileName, string[] args, int timeoutMs)
    {
        var psi = new ProcessStartInfo(fileName)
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

    private sealed class MacOsAfplayAudioBackend : IAudioBackend
    {
        private readonly object _gate = new();
        private readonly string _tempDir;
        private Process? _activeProc;
        private int _seq;
        private bool _disposed;

        public string BackendName => "macOS CoreAudio (afplay)";
        public bool IsAvailable => File.Exists("/usr/bin/afplay");

        public MacOsAfplayAudioBackend()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"gugupet-audio-{Environment.ProcessId}");
            try { Directory.CreateDirectory(_tempDir); } catch { }
        }

        public void PlayWav(byte[] wavBytes)
        {
            if (!IsAvailable || wavBytes.Length < 44) return;
            lock (_gate)
            {
                if (_disposed) return;
                KillActiveLocked();
                var file = Path.Combine(_tempDir, $"clip-{(_seq++ & 3)}.wav");
                File.WriteAllBytes(file, wavBytes);
                _activeProc = Process.Start(new ProcessStartInfo("/usr/bin/afplay", file)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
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

    [StructLayout(LayoutKind.Sequential)] private struct CGPoint { public double X, Y; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr CGEventTapCallBack(IntPtr proxy, uint type, IntPtr cgEvent, IntPtr userInfo);

    [DllImport(ObjCLib)] private static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")] private static extern IntPtr objc_msgSend_ptr(IntPtr receiver, IntPtr selector);
    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")] [return: MarshalAs(UnmanagedType.I1)] private static extern bool objc_msgSend_bool_ptr(IntPtr receiver, IntPtr selector, IntPtr arg);
    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")] private static extern void objc_msgSend_void_bool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool arg);
    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")] private static extern void objc_msgSend_void_long(IntPtr receiver, IntPtr selector, long arg);
    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")] private static extern void objc_msgSend_void_ulong(IntPtr receiver, IntPtr selector, ulong arg);

    [DllImport(AppServicesLib)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool AXIsProcessTrusted();

    [DllImport(CoreGraphicsLib)] private static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(CoreGraphicsLib)] private static extern CGPoint CGEventGetLocation(IntPtr cgEvent);
    [DllImport(CoreGraphicsLib)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool CGEventSourceButtonState(uint stateID, uint button);
    [DllImport(CoreGraphicsLib)] private static extern IntPtr CGEventTapCreate(int tap, int place, int options, ulong eventsOfInterest, CGEventTapCallBack callback, IntPtr userInfo);
    [DllImport(CoreGraphicsLib)] private static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);
    [DllImport(CoreGraphicsLib)] private static extern long CGEventGetIntegerValueField(IntPtr cgEvent, int field);

    [DllImport(CoreFoundationLib)] private static extern void CFRelease(IntPtr cf);
    [DllImport(CoreFoundationLib)] private static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, long order);
    [DllImport(CoreFoundationLib)] private static extern IntPtr CFRunLoopGetCurrent();
    [DllImport(CoreFoundationLib)] private static extern void CFRunLoopAddSource(IntPtr rl, IntPtr source, IntPtr mode);
    [DllImport(CoreFoundationLib)] private static extern void CFRunLoopRun();
    [DllImport(CoreFoundationLib)] private static extern void CFRunLoopStop(IntPtr rl);
}
