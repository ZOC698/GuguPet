namespace GuguPet.Platform;

public interface IAudioBackend : IDisposable
{
    string BackendName { get; }
    bool IsAvailable { get; }
    void PlayWav(byte[] wavBytes);
    void Stop();
}

public enum MediaCommand
{
    Previous,
    PlayPause,
    Next
}

public sealed record MusicSessionSnapshot(
    bool IsAvailable,
    bool IsPlaying,
    string Title,
    string Artist,
    string SourceApp)
{
    public static readonly MusicSessionSnapshot Empty = new(false, false, "", "", "");
}

public readonly record struct GlobalInputSample(
    bool LeftDown,
    bool RightDown,
    bool MiddleDown,
    int WheelDelta,
    bool VolumeKeyPressed);

public interface IPlatformHost : IDisposable
{
    string OsLabel { get; }
    string DisplayServer { get; }
    bool SupportsCursorFollow { get; }
    bool SupportsWindowPerch { get; }
    bool SupportsHideFromCapture { get; }
    bool SupportsGlobalInputHook { get; }
    bool HasAccessibilityPermission { get; }
    string? PlatformLimitationNotice { get; }

    void OpenAccessibilitySettings();
    void ConfigureOverlayWindow(IntPtr nativeHandle, bool clickThrough, bool hideFromCapture, bool stayOnTop);
    bool TryGetGlobalCursorPosition(out double x, out double y);
    GlobalInputSample PollGlobalInput();
    bool TryGetForegroundWindowTopEdge(IntPtr ownWindowHandle, out ForegroundWindowRect rect);

    void StartMusicSync(Action<MusicSessionSnapshot> onChanged);
    void StopMusicSync();
    void SendMediaCommand(MediaCommand command);

    bool GetAutoStartEnabled();
    void SetAutoStartEnabled(bool enabled);

    void OpenPathOrUrl(string target);
    void ActivateAgentApp(string source);
    IAudioBackend CreateAudioBackend();
}

public sealed class NullAudioBackend : IAudioBackend
{
    public string BackendName => "Silent";
    public bool IsAvailable => false;
    public void PlayWav(byte[] wavBytes) { }
    public void Stop() { }
    public void Dispose() { }
}
