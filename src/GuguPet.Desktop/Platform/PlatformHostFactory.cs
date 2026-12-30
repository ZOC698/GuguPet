using GuguPet.Platform;

namespace GuguPet.Desktop.Platform;

internal static class PlatformHostFactory
{
    public static IPlatformHost Create()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsPlatformHost();
        if (OperatingSystem.IsMacOS())
            return new MacOsPlatformHost();
        if (OperatingSystem.IsLinux())
            return new LinuxPlatformHost();
        return new FallbackPlatformHost();
    }

    public static string RunPlatformProbe(IPlatformHost host)
    {
        if (host is MacOsPlatformHost mac) return mac.RunNativeProbe();
        if (host is LinuxPlatformHost lin) return lin.RunNativeProbe();
        if (host is WindowsPlatformHost win) return win.RunNativeProbe();
        return $"FallbackHost ({host.OsLabel})";
    }
}

internal sealed class FallbackPlatformHost : IPlatformHost
{
    public string OsLabel => "Unknown";
    public string DisplayServer => "Unknown";
    public bool SupportsCursorFollow => false;
    public bool SupportsWindowPerch => false;
    public bool SupportsHideFromCapture => false;
    public bool SupportsGlobalInputHook => false;
    public bool HasAccessibilityPermission => false;
    public string? PlatformLimitationNotice => "Unsupported OS host; running in basic autonomous mode.";

    public void OpenAccessibilitySettings() { }
    public void ConfigureOverlayWindow(IntPtr nativeHandle, bool clickThrough, bool hideFromCapture, bool stayOnTop) { }
    public bool TryGetGlobalCursorPosition(out double x, out double y) { x = 0; y = 0; return false; }
    public GlobalInputSample PollGlobalInput() => default;
    public bool TryGetForegroundWindowTopEdge(IntPtr ownWindowHandle, out ForegroundWindowRect rect) { rect = default; return false; }
    public void StartMusicSync(Action<MusicSessionSnapshot> onChanged) { }
    public void StopMusicSync() { }
    public void SendMediaCommand(MediaCommand command) { }
    public bool GetAutoStartEnabled() => false;
    public void SetAutoStartEnabled(bool enabled) { }
    public void OpenPathOrUrl(string target) { }
    public void ActivateAgentApp(string source) { }
    public IAudioBackend CreateAudioBackend() => new NullAudioBackend();
    public void Dispose() { }
}
