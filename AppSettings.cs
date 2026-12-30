namespace GuguPet;

public sealed class AppSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double PetWidth { get; set; } = 180;
    public double Opacity { get; set; } = 1;
    public double AnimationSpeed { get; set; } = 1;
    public bool GazeEnabled { get; set; } = true;
    public double GazeHoldSeconds { get; set; } = 1.5;
    public bool StayOnTop { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public bool AutoIdleActions { get; set; } = true;
    public double IdleActionIntervalSeconds { get; set; } = 45;
    public bool AutoRoam { get; set; } = true;
    public double RoamSpeed { get; set; } = 72;
    public bool ChaseFastCursor { get; set; }
    public bool EdgeActionsEnabled { get; set; } = true;
    public bool WindowEdgePerchEnabled { get; set; } = true;
    public bool MusicSyncEnabled { get; set; }
    public bool CodexSyncEnabled { get; set; } = true;
    public bool AntigravitySyncEnabled { get; set; } = true;
    public bool ActivityBubbleEnabled { get; set; } = true;
    public double BubbleDisplaySeconds { get; set; } = 10;
    public bool StartWithWindows { get; set; }
    public bool StartWithCodex { get; set; }
    public bool AutoUpdateEnabled { get; set; }
    public bool StartupAnimationEnabled { get; set; } = true;
    public bool ShowControlPanelOnLaunch { get; set; }
    public string Language { get; set; } = "auto";
    public bool BeanCursorModeEnabled { get; set; } = true;
    public bool BeanFollowCursorEnabled { get; set; }
    public int BeanModelStyle { get; set; }
    public int BeanSkin { get; set; }
    public int BeanSize { get; set; } = 1;
    public bool SoundEnabled { get; set; } = true;
    public bool VoicePackEnabled { get; set; }
    public int BeanSoundVolume { get; set; } = 35;
    public bool SoundInteractionEnabled { get; set; } = true;
    public bool SoundAiAlertsEnabled { get; set; } = true;
    public bool SoundRestMusicEnabled { get; set; } = true;
    public bool BeanCookieDragEnabled { get; set; } = true;
    public bool BeanHideFromCapture { get; set; }
    public int BeanCursorToy { get; set; }
    public int BeanAccessory { get; set; }
    public int PomodoroFocusMinutes { get; set; } = 25;
    public int PomodoroBreakMinutes { get; set; } = 5;
}
