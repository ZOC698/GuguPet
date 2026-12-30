using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GuguPet.Platform;

namespace GuguPet.Desktop.Platform;

internal sealed class WindowsPlatformHost : IPlatformHost
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExNoActivate = 0x08000000L;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint WdaNone = 0x00000000;
    private const uint WdaExcludeFromCapture = 0x00000011;
    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaCloaked = 14;

    private const int VkLButton = 0x01;
    private const int VkRButton = 0x02;
    private const int VkMButton = 0x04;
    private const int VkVolumeMute = 0xAD;
    private const int VkVolumeDown = 0xAE;
    private const int VkVolumeUp = 0xAF;
    private const uint KeyEventfKeyUp = 0x0002;
    private const byte VkMediaNextTrack = 0xB0;
    private const byte VkMediaPrevTrack = 0xB1;
    private const byte VkMediaPlayPause = 0xB3;

    private bool _prevVolPressed;

    public string OsLabel => "Windows";
    public string DisplayServer => "Win32/DWM";
    public bool SupportsCursorFollow => true;
    public bool SupportsWindowPerch => true;
    public bool SupportsHideFromCapture => true;
    public bool SupportsGlobalInputHook => true;
    public bool HasAccessibilityPermission => true;
    public string? PlatformLimitationNotice => null;

    public void OpenAccessibilitySettings() { }

    public string RunNativeProbe()
    {
        bool okCursor = TryGetGlobalCursorPosition(out var cx, out var cy);
        using var audio = CreateAudioBackend();
        return $"Win32 OK (cursor={okCursor} [{cx:0},{cy:0}], audio={audio.BackendName})";
    }

    public void ConfigureOverlayWindow(IntPtr nativeHandle, bool clickThrough, bool hideFromCapture, bool stayOnTop)
    {
        if (nativeHandle == IntPtr.Zero) return;
        try
        {
            long ex = GetWindowLongPtr(nativeHandle, GwlExStyle).ToInt64();
            ex |= WsExToolWindow;
            if (clickThrough)
                ex |= WsExTransparent | WsExNoActivate;
            else
                ex &= ~(WsExTransparent | WsExNoActivate);

            SetWindowLongPtr(nativeHandle, GwlExStyle, new IntPtr(ex));
            SetWindowPos(
                nativeHandle,
                stayOnTop ? new IntPtr(-1) : new IntPtr(-2),
                0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoActivate | SwpFrameChanged | (stayOnTop ? 0 : SwpNoZOrder));

            SetWindowDisplayAffinity(nativeHandle, hideFromCapture ? WdaExcludeFromCapture : WdaNone);
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Warn($"Windows ConfigureOverlayWindow failed: {ex.Message}");
        }
    }

    public bool TryGetGlobalCursorPosition(out double x, out double y)
    {
        if (GetCursorPos(out var pt))
        {
            x = pt.X;
            y = pt.Y;
            return true;
        }
        x = 0;
        y = 0;
        return false;
    }

    public GlobalInputSample PollGlobalInput()
    {
        bool left = (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
        bool right = (GetAsyncKeyState(VkRButton) & 0x8000) != 0;
        bool middle = (GetAsyncKeyState(VkMButton) & 0x8000) != 0;
        bool volNow = (GetAsyncKeyState(VkVolumeUp) & 0x8000) != 0 ||
                      (GetAsyncKeyState(VkVolumeDown) & 0x8000) != 0 ||
                      (GetAsyncKeyState(VkVolumeMute) & 0x8000) != 0;
        bool volEdge = volNow && !_prevVolPressed;
        _prevVolPressed = volNow;
        return new GlobalInputSample(left, right, middle, 0, volEdge);
    }

    public bool TryGetForegroundWindowTopEdge(IntPtr ownWindowHandle, out ForegroundWindowRect rect)
    {
        rect = default;
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == ownWindowHandle || !IsWindowVisible(fg) || IsIconic(fg))
                return false;

            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == (uint)Environment.ProcessId) return false;

            var sb = new StringBuilder(128);
            GetClassName(fg, sb, sb.Capacity);
            var cls = sb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "TaskListThumbnailWnd")
                return false;

            int cloaked = 0;
            if (DwmGetWindowAttribute(fg, DwmwaCloaked, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                return false;

            if (DwmGetWindowAttributeRect(fg, DwmwaExtendedFrameBounds, out RECT r, Marshal.SizeOf<RECT>()) != 0)
            {
                if (!GetWindowRect(fg, out r)) return false;
            }

            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w < 260 || h < 160) return false;

            rect = new ForegroundWindowRect(fg, r.Left, r.Top, r.Right, r.Bottom);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartMusicSync(Action<MusicSessionSnapshot> onChanged)
    {
        // Avalonia Windows edition keeps lightweight zero-WinRT dependency; native media keys still work.
        onChanged(MusicSessionSnapshot.Empty);
    }

    public void StopMusicSync() { }

    public void SendMediaCommand(MediaCommand command)
    {
        byte vk = command switch
        {
            MediaCommand.Previous => VkMediaPrevTrack,
            MediaCommand.Next => VkMediaNextTrack,
            _ => VkMediaPlayPause
        };
        try
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, KeyEventfKeyUp, UIntPtr.Zero);
        }
        catch { }
    }

    public bool GetAutoStartEnabled()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("reg.exe", @"query HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v GuguPetDesktop")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            p?.WaitForExit(1500);
            return p is not null && p.ExitCode == 0;
        }
        catch { return false; }
    }

    public void SetAutoStartEnabled(bool enabled)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            var args = enabled
                ? $@"add HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v GuguPetDesktop /t REG_SZ /d ""\""{exe}\"""" /f"
                : @"delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v GuguPetDesktop /f";
            using var p = Process.Start(new ProcessStartInfo("reg.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
            p?.WaitForExit(1500);
        }
        catch (Exception ex) { DiagnosticLogger.Warn($"Windows SetAutoStartEnabled failed: {ex.Message}"); }
    }

    public void OpenPathOrUrl(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) { DiagnosticLogger.Warn($"OpenPathOrUrl failed: {ex.Message}"); }
    }

    public void ActivateAgentApp(string source)
    {
        string[] procNames = source.ToLowerInvariant() switch
        {
            "antigravity" => new[] { "Antigravity" },
            "dsh" => new[] { "dsh", "node" },
            _ => new[] { "ChatGPT", "Codex" }
        };
        foreach (var name in procNames)
        {
            try
            {
                var proc = Process.GetProcessesByName(name).FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
                if (proc is not null)
                {
                    if (IsIconic(proc.MainWindowHandle)) ShowWindow(proc.MainWindowHandle, 9);
                    SetForegroundWindow(proc.MainWindowHandle);
                    return;
                }
            }
            catch { }
        }
    }

    public IAudioBackend CreateAudioBackend() => new WinMmAudioBackend();

    public void Dispose() { }

    private sealed class WinMmAudioBackend : IAudioBackend
    {
        private const uint SndSync = 0x0000;
        private const uint SndAsync = 0x0001;
        private const uint SndNoDefault = 0x0002;
        private const uint SndMemory = 0x0004;

        private readonly object _gate = new();
        private GCHandle _pinned;
        private bool _disposed;

        public string BackendName => "WinMM (PlaySound)";
        public bool IsAvailable => true;

        public void PlayWav(byte[] wavBytes)
        {
            if (wavBytes is null || wavBytes.Length < 44) return;
            lock (_gate)
            {
                if (_disposed) return;
                PlaySound(IntPtr.Zero, IntPtr.Zero, SndSync);
                if (_pinned.IsAllocated) _pinned.Free();
                _pinned = GCHandle.Alloc(wavBytes, GCHandleType.Pinned);
                PlaySound(_pinned.AddrOfPinnedObject(), IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                PlaySound(IntPtr.Zero, IntPtr.Zero, SndSync);
                if (_pinned.IsAllocated) _pinned.Free();
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                PlaySound(IntPtr.Zero, IntPtr.Zero, SndSync);
                if (_pinned.IsAllocated) _pinned.Free();
            }
        }

        [DllImport("winmm.dll", SetLastError = false)]
        private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetWindowAttributeRect(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);
    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : SetWindowLong32(hWnd, nIndex, dwNewLong);
}
