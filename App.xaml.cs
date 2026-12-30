using System.IO;
using System.Collections.Specialized;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace GuguPet;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstance;
    private PetWindow? _petWindow;
    private ControlWindow? _controlWindow;
    private StatusBubbleWindow? _statusBubble;
    private StatusBubbleWindow? _dshStatusBubble;
    private StatusBubbleWindow? _antigravityStatusBubble;
    private BridgeStateWatcher? _bridge;
    private CodexActivityWatcher? _codexActivity;
    private DshActivityWatcher? _dshActivity;
    private AntigravityActivityWatcher? _antigravityActivity;
    private MusicPlaybackService? _music;
    private GuguSoundService? _sounds;
    private PomodoroTimerService? _pomodoro;
    private string _lastMergedAiState = "idle";
    private CodexActivityState? _lastCodexActivity;
    private CodexActivityState? _lastDshActivity;
    private CodexActivityState? _lastAntigravityActivity;
    private int _antigravityGeneration;
    private TrayIconManager? _tray;
    private GuguPet.CursorPet.BeanGuguOverlayForm? _beanOverlay;
    private StartupPeepholeWindow? _startupPeephole;
    private AppSettings _settings = new();
    private bool _demoCapture;
    private DispatcherTimer? _demoTimer;
    private DispatcherTimer? _updateTimer;
    private CancellationTokenSource? _updateCancellation;
    private bool _updateCheckRunning;
    private bool _updateInstallPending;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var qaArg = e.Args.FirstOrDefault(arg =>
            arg.StartsWith("--render-bean-qa=", StringComparison.OrdinalIgnoreCase));
        if (qaArg is not null)
        {
            GuguPet.CursorPet.BeanGuguOverlayForm.RenderQaContactSheet(qaArg.Split('=', 2)[1], GuguPet.CursorPet.BeanGuguModel.StyleParametric);
            Shutdown(0);
            return;
        }
        var clayQaArg = e.Args.FirstOrDefault(arg =>
            arg.StartsWith("--render-clay-qa=", StringComparison.OrdinalIgnoreCase));
        if (clayQaArg is not null)
        {
            GuguPet.CursorPet.BeanGuguOverlayForm.RenderQaContactSheet(clayQaArg.Split('=', 2)[1], GuguPet.CursorPet.BeanGuguModel.StyleClay);
            Shutdown(0);
            return;
        }
        var exprQaArg = e.Args.FirstOrDefault(arg =>
            arg.StartsWith("--render-expr-qa=", StringComparison.OrdinalIgnoreCase));
        if (exprQaArg is not null)
        {
            GuguPet.CursorPet.BeanGuguOverlayForm.RenderExpressionQaSheet(exprQaArg.Split('=', 2)[1], GuguPet.CursorPet.BeanGuguModel.StyleClay);
            Shutdown(0);
            return;
        }
        var beanExprQaArg = e.Args.FirstOrDefault(arg =>
            arg.StartsWith("--render-bean-expr-qa=", StringComparison.OrdinalIgnoreCase));
        if (beanExprQaArg is not null)
        {
            GuguPet.CursorPet.BeanGuguOverlayForm.RenderExpressionQaSheet(beanExprQaArg.Split('=', 2)[1], GuguPet.CursorPet.BeanGuguModel.StyleParametric);
            Shutdown(0);
            return;
        }
        var classic3dQaArg = e.Args.FirstOrDefault(arg =>
            arg.StartsWith("--render-classic-3d-qa=", StringComparison.OrdinalIgnoreCase));
        if (classic3dQaArg is not null)
        {
            GuguPet.CursorPet.BeanGuguOverlayForm.RenderClassic3DActionsQaSheet(classic3dQaArg.Split('=', 2)[1], GuguPet.CursorPet.BeanGuguModel.StyleClay);
            Shutdown(0);
            return;
        }
        var tier2QaArg = e.Args.FirstOrDefault(arg =>
            arg.StartsWith("--render-tier2-qa=", StringComparison.OrdinalIgnoreCase));
        if (tier2QaArg is not null)
        {
            GuguPet.CursorPet.BeanGuguOverlayForm.RenderTier2QaSheet(tier2QaArg.Split('=', 2)[1], GuguPet.CursorPet.BeanGuguModel.StyleClay);
            Shutdown(0);
            return;
        }
        _demoCapture = e.Args.Contains("--demo-capture", StringComparer.OrdinalIgnoreCase);
        var mutexName = _demoCapture
            ? @"Local\GuguPet.DemoCapture"
            : @"Local\GuguPet.SingleInstance";
        _singleInstance = new Mutex(true, mutexName, out var createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Directory.CreateDirectory(AppPaths.DataDirectory);
        _settings = _demoCapture ? new AppSettings() : SettingsStore.Load();
        LocalizationService.Initialize(_settings.Language);
        _sounds = new GuguSoundService();
        _sounds.ApplySettings(_settings);
        _pomodoro = new PomodoroTimerService(_settings.PomodoroFocusMinutes, _settings.PomodoroBreakMinutes);
        _settings.StartWithWindows = StartupManager.IsEnabled();
        SynchronizeCodexStartupIntegration();
        var bubblePreview = e.Args.FirstOrDefault(arg =>
            arg.StartsWith("--preview-bubble=", StringComparison.OrdinalIgnoreCase));

        _petWindow = new PetWindow();
        ApplyPetSettings(_settings);
        if (_demoCapture)
            _petWindow.ConfigureDemoCapture();
        _statusBubble = new StatusBubbleWindow(_petWindow, preferRight: true)
        {
            ActivityBubbleEnabled = _settings.ActivityBubbleEnabled,
            DisplaySeconds = _settings.BubbleDisplaySeconds
        };
        _dshStatusBubble = new StatusBubbleWindow(_petWindow, preferRight: false, source: "dsh")
        {
            ActivityBubbleEnabled = _settings.ActivityBubbleEnabled,
            DisplaySeconds = _settings.BubbleDisplaySeconds
        };
        _antigravityStatusBubble = new StatusBubbleWindow(_petWindow, preferRight: true, source: "antigravity")
        {
            ActivityBubbleEnabled = _settings.ActivityBubbleEnabled,
            DisplaySeconds = _settings.BubbleDisplaySeconds
        };
        var bubbles = new[] { _statusBubble, _dshStatusBubble, _antigravityStatusBubble };
        foreach (var bubble in bubbles)
        {
            bubble.SetPeers(bubbles);
            bubble.SetExternalAnchor(() => _settings.BeanCursorModeEnabled ? _beanOverlay?.GetWpfAnchor() : null);
        }
        SyncBubbleSuppression();
        _music = new MusicPlaybackService(state => Dispatcher.BeginInvoke(() =>
        {
            bool playing = _settings.MusicSyncEnabled && state.IsPlaying;
            if (_sounds is not null) _sounds.SystemMusicPlaying = playing;
            _controlWindow?.UpdateMusicState(state);
            _petWindow?.SetMusicPlayback(playing);
            _beanOverlay?.SetMusicPlayback(playing);
        }));
        _controlWindow = new ControlWindow(_petWindow, bubbles, _music, _settings);
        _controlWindow.UpdateSoundPackStatus(_sounds.Summary, _sounds.VoicePackEnabled);
        _controlWindow.SoundSettingsChanged += (_, _) => SyncSoundSettings();
        _controlWindow.SoundPreviewRequested += (_, _) =>
        {
            if (_sounds is null) return;
            var played = _sounds.PlayPreview();
            _controlWindow.UpdateSoundPackStatus(_sounds.Summary, _sounds.VoicePackEnabled, played ? _sounds.LastPlayedClipName : null);
        };
        _controlWindow.ReloadSoundsRequested += (_, _) =>
        {
            if (_sounds is null) return;
            var summary = _sounds.Reload();
            var played = _sounds.PlayPreview();
            _controlWindow.UpdateSoundPackStatus(summary, _sounds.VoicePackEnabled, played ? _sounds.LastPlayedClipName : null);
        };
        _controlWindow.UpdatePomodoro(_pomodoro.Current);
        _controlWindow.PomodoroStartFocusRequested += (_, _) => _pomodoro?.StartFocus();
        _controlWindow.PomodoroStartBreakRequested += (_, _) => _pomodoro?.StartBreak();
        _controlWindow.PomodoroPauseRequested += (_, _) => _pomodoro?.TogglePause();
        _controlWindow.PomodoroResetRequested += (_, _) => _pomodoro?.Reset();
        _controlWindow.PomodoroDurationChanged += (_, d) => _pomodoro?.Configure(d.FocusMinutes, d.BreakMinutes);
        _pomodoro.Changed += snap => Dispatcher.BeginInvoke(() =>
        {
            _controlWindow?.UpdatePomodoro(snap);
            _tray?.UpdatePomodoroStatus(snap);
            _beanOverlay?.SetPomodoroDisplay(snap.IsActive ? snap.RemainingText : null, snap.Phase == PomodoroPhase.Break);
        });
        _pomodoro.PhaseCompleted += (completedPhase, totalCount) => Dispatcher.BeginInvoke(() =>
        {
            _sounds?.Play("pomodoro_done");
            if (completedPhase == PomodoroPhase.Focus)
            {
                if (_settings.BeanCursorModeEnabled) _beanOverlay?.TriggerDemoAction("celebrate-fireworks");
                else _petWindow?.PlayTransient("celebrate-cheer", autoClear: true);
                _statusBubble?.ShowNotice(
                    LocalizationService.T("番茄钟完成！"),
                    LocalizationService.F("已完成第 {0} 个专注周期，进入 {1} 分钟休息～", totalCount, _pomodoro?.Current.BreakMinutes ?? 5));
            }
            else
            {
                if (_settings.BeanCursorModeEnabled) _beanOverlay?.TriggerDemoAction("waving");
                else _petWindow?.PlayTransient("waving", autoClear: true);
                _statusBubble?.ShowNotice(
                    LocalizationService.T("休息时间结束"),
                    LocalizationService.T("精力恢复好啦，随时可以开始下一轮专注！"));
            }
        });
        _petWindow.ActionSoundRequested += soundKey =>
        {
            if (!_settings.BeanCursorModeEnabled && _petWindow.IsVisible && _sounds is not null)
            {
                if (soundKey == "sleep_breath" && !_sounds.HasEvent("sleep_breath"))
                    soundKey = "sleep_snore";
                _sounds.Play(soundKey);
            }
        };
        _petWindow.OpenControlsRequested += (_, _) => _controlWindow.ShowAndActivate();
        _petWindow.NewCodexTaskRequested += (_, _) =>
        {
            CodexWindowActivator.ActivateOrLaunch();
            _statusBubble.ShowNotice(
                LocalizationService.T("新建 Codex 任务"),
                LocalizationService.T("Codex 已打开，请在侧边栏选择“新建任务”。"));
        };
        _petWindow.OpenDshRequested += (_, _) =>
        {
            if (!DshWindowActivator.ActivateOrLaunch())
                _dshStatusBubble.ShowNotice(
                    LocalizationService.T("未找到 DSH 启动入口"),
                    LocalizationService.T("请先创建桌面快捷方式“咕嘎 DSH”，或把 DSH 放在咕嘎目录中。"));
        };
        _petWindow.OpenAntigravityRequested += (_, _) =>
        {
            if (!AntigravityWindowActivator.ActivateOrLaunch())
                _antigravityStatusBubble.ShowNotice(
                    LocalizationService.T("未找到 Antigravity 启动入口"),
                    LocalizationService.T("请先安装 Antigravity，或检查其安装位置。"));
        };
        _petWindow.FilesDropped += PrepareFilesForCodex;
        _petWindow.SettingsChanged += (_, _) => QueueSave();
        _statusBubble.ActivityRequested += source => ActivityWindowActivator.Activate(source);
        _dshStatusBubble.ActivityRequested += source => ActivityWindowActivator.Activate(source);
        _antigravityStatusBubble.ActivityRequested += source => ActivityWindowActivator.Activate(source);
        _controlWindow.ExitRequested += (_, _) => ExitApplication();
        _controlWindow.SettingsChanged += (_, _) => QueueSave();
        _controlWindow.StartupChanged += (_, enabled) => SetStartup(enabled);
        _controlWindow.CodexStartupChanged += (_, enabled) => SetCodexStartup(enabled);
        _controlWindow.AutoUpdateChanged += (_, enabled) => SetAutoUpdate(enabled);
        _controlWindow.CheckUpdateRequested += async (_, _) => await CheckForUpdatesAsync(manual: true);
        _controlWindow.PreviewStartupRequested += (_, _) => PlayStartupAnimation(initialLaunch: false, showControlAfter: false);
        _controlWindow.MusicSyncChanged += async (_, enabled) =>
        {
            _settings.MusicSyncEnabled = enabled;
            if (!enabled)
            {
                if (_sounds is not null) _sounds.SystemMusicPlaying = false;
                _petWindow.SetMusicPlayback(false);
                _beanOverlay?.SetMusicPlayback(false);
            }
            await _music.SetEnabledAsync(enabled);
            QueueSave();
        };
        _controlWindow.AntigravitySyncChanged += (_, enabled) =>
        {
            _settings.AntigravitySyncEnabled = enabled;
            ConfigureAntigravity();
            QueueSave();
        };

        _controlWindow.BeanCursorModeChanged += (_, enabled) => SetBeanCursorMode(enabled);
        _controlWindow.BeanFollowCursorChanged += (_, enabled) => SetBeanFollowCursor(enabled);
        _controlWindow.BeanSettingsChanged += (_, _) => SyncBeanOverlaySettings();
        _controlWindow.BeanDemoActionRequested += (_, action) =>
        {
            if (!_settings.BeanCursorModeEnabled) SetBeanCursorMode(true);
            _beanOverlay?.TriggerDemoAction(action);
        };
        _controlWindow.PetActionRequested += (_, action) =>
        {
            if (_settings.BeanCursorModeEnabled)
                _beanOverlay?.TriggerDemoAction(action);
        };
        _controlWindow.PetStateRequested += (_, state) =>
        {
            if (_settings.BeanCursorModeEnabled)
                _beanOverlay?.SetAiState(state);
        };
        _beanOverlay = new GuguPet.CursorPet.BeanGuguOverlayForm(_sounds);
        _beanOverlay.SetInitialSavedPosition(_settings.Left, _settings.Top);
        _beanOverlay.ToggleControlPanelRequested += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_controlWindow is null) return;
            if (_controlWindow.IsVisible) _controlWindow.Hide();
            else _controlWindow.ShowAndActivate();
        });
        _beanOverlay.NewCodexTaskRequested += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            CodexWindowActivator.ActivateOrLaunch();
            _statusBubble?.ShowNotice(
                LocalizationService.T("新建 Codex 任务"),
                LocalizationService.T("Codex 已打开，请在侧边栏选择“新建任务”。"));
        });
        _beanOverlay.OpenDshRequested += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!DshWindowActivator.ActivateOrLaunch())
                _dshStatusBubble?.ShowNotice(
                    LocalizationService.T("未找到 DSH 启动入口"),
                    LocalizationService.T("请先创建桌面快捷方式“咕嘎 DSH”，或把 DSH 放在咕嘎目录中。"));
        });
        _beanOverlay.OpenAntigravityRequested += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!AntigravityWindowActivator.ActivateOrLaunch())
                _antigravityStatusBubble?.ShowNotice(
                    LocalizationService.T("未找到 Antigravity 启动入口"),
                    LocalizationService.T("请先安装 Antigravity，或检查其安装位置。"));
        });
        _beanOverlay.PomodoroToggleRequested += (_, _) => Dispatcher.BeginInvoke(() => _pomodoro?.ToggleQuick());
        _beanOverlay.FilesDropped += files => Dispatcher.BeginInvoke(() => PrepareFilesForCodex(files));
        _beanOverlay.FollowCursorToggledRequested += (_, enabled) => Dispatcher.BeginInvoke(() => SetBeanFollowCursor(enabled));
        _beanOverlay.AnchorMoved += (_, _) => Dispatcher.BeginInvoke(RefreshAllBubbles);
        _beanOverlay.PositionChanged += (_, _) => Dispatcher.BeginInvoke(QueueSave);
        SyncBeanOverlaySettings();

        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveSettings();
        };

        _tray = new TrayIconManager(
            () => Dispatcher.Invoke(_controlWindow.ShowAndActivate),
            () => Dispatcher.Invoke(() =>
            {
                if (_settings.BeanCursorModeEnabled) _beanOverlay?.TriggerDemoAction("cookie");
                else _petWindow.PlayTransient("cookie", autoClear: true);
            }),
            () => Dispatcher.Invoke(() => _pomodoro?.ToggleQuick()),
            enabled => Dispatcher.Invoke(() => SetBeanCursorMode(enabled)),
            enabled => Dispatcher.Invoke(() => SetBeanFollowCursor(enabled)),
            enabled => Dispatcher.Invoke(() =>
            {
                _petWindow.AutoRoam = enabled;
                _controlWindow.SetAutoRoam(enabled);
                SyncBeanOverlaySettings();
                QueueSave();
            }),
            enabled => Dispatcher.Invoke(() => SetStartup(enabled)),
            () => Dispatcher.Invoke(ExitApplication),
            _settings.BeanCursorModeEnabled,
            _settings.BeanFollowCursorEnabled,
            _settings.AutoRoam,
            _settings.StartWithWindows);

        if (!_demoCapture)
        {
            _bridge = new BridgeStateWatcher(AppPaths.BridgeStatePath, state =>
            {
                Dispatcher.Invoke(() =>
                {
                    _petWindow.SetBaseState(state.State);
                    _beanOverlay?.SetAiState(state.State);
                    _controlWindow.UpdateBridgeStatus(state);
                });
            });
        }

        if (bubblePreview is null && !_demoCapture)
        {
            _codexActivity = new CodexActivityWatcher(AppPaths.CodexSessionsDirectory, state =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _lastCodexActivity = state;
                    if (_petWindow.IsVisible || _beanOverlay?.IsActive == true)
                        _statusBubble.UpdateActivity(state);
                    PublishMergedActivity();
                });
            });
            _dshActivity = new DshActivityWatcher(state =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _lastDshActivity = state;
                    if (_petWindow.IsVisible || _beanOverlay?.IsActive == true)
                        _dshStatusBubble.UpdateActivity(state);
                    PublishMergedActivity();
                });
            });
            ConfigureAntigravity();
        }

        var showControlAfterStartup = !_demoCapture &&
                                      (_settings.ShowControlPanelOnLaunch ||
                                       e.Args.Contains("--show-control", StringComparer.OrdinalIgnoreCase));
        if (_demoCapture)
        {
            ShowMainWindows(showControl: false, playWave: false);
            StartDemoCaptureSequence();
        }
        else if (_settings.StartupAnimationEnabled &&
            !e.Args.Contains("--skip-startup-animation", StringComparer.OrdinalIgnoreCase))
            PlayStartupAnimation(initialLaunch: true, showControlAfter: showControlAfterStartup);
        else
            ShowMainWindows(showControlAfterStartup, playWave: true);

        if (bubblePreview is not null)
            ScheduleBubblePreview(bubblePreview.Split('=', 2)[1]);

        if (!_demoCapture)
            _ = _music.SetEnabledAsync(_settings.MusicSyncEnabled);

        if (!_demoCapture)
            ConfigureAutoUpdate();
    }

    private void PublishMergedActivity()
    {
        if (_petWindow is null || _controlWindow is null || _statusBubble is null || _dshStatusBubble is null) return;
        var state = ActivityStateMerger.Merge(_lastCodexActivity, _lastDshActivity, _lastAntigravityActivity);
        _controlWindow.UpdateCodexStatus(state);
        if (!_controlWindow.CodexSyncEnabled) return;

        if (!string.Equals(state.State, _lastMergedAiState, StringComparison.OrdinalIgnoreCase))
        {
            _lastMergedAiState = state.State;
            if (!_demoCapture)
            {
                switch (state.State.ToLowerInvariant())
                {
                    case "review": _sounds?.Play("task_complete"); break;
                    case "waiting": _sounds?.Play("task_waiting"); break;
                    case "interrupted": _sounds?.Play("task_interrupted"); break;
                    case "failed": _sounds?.Play("task_failed"); break;
                }
            }
        }
        _petWindow.SetBaseState(state.State);
        _beanOverlay?.SetAiState(state.State);
        if (state.State == "running")
        {
            var activeBubble = state.Source.ToLowerInvariant() switch
            {
                "dsh" => _dshStatusBubble,
                "antigravity" => _antigravityStatusBubble,
                _ => _statusBubble
            };
            if (activeBubble is null || !activeBubble.IsVisible) return;
            var bx = activeBubble.Left + activeBubble.ActualWidth / 2;
            var by = activeBubble.Top + activeBubble.ActualHeight / 2;
            _petWindow.AcknowledgeProgress(bx, by);
            _beanOverlay?.AcknowledgeProgress(bx, by);
        }
    }

    private void ConfigureAntigravity()
    {
        var generation = ++_antigravityGeneration;
        _antigravityActivity?.Dispose();
        _antigravityActivity = null;
        _lastAntigravityActivity = null;
        _antigravityStatusBubble?.Hide();
        if (_settings.AntigravitySyncEnabled && !_demoCapture)
            _antigravityActivity = new AntigravityActivityWatcher(AppPaths.AntigravityDataDirectory, state =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_settings.AntigravitySyncEnabled || generation != _antigravityGeneration) return;
                    _lastAntigravityActivity = state;
                    if (_petWindow?.IsVisible == true || _beanOverlay?.IsActive == true) _antigravityStatusBubble?.UpdateActivity(state);
                    PublishMergedActivity();
                });
            });
        PublishMergedActivity();
    }

    private void StartDemoCaptureSequence()
    {
        if (_petWindow is null) return;
        var states = new[]
        {
            "waving", "jumping", "thinking-star", "guitar",
            "cookie", "celebrate-cheer", "celebrate-dance", "sleep-prone"
        };
        var index = 0;
        _petWindow.PlayTransient(states[index], autoClear: false);
        _demoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _demoTimer.Tick += (_, _) =>
        {
            if (_petWindow is null) return;
            index = (index + 1) % states.Length;
            _petWindow.PlayTransient(states[index], autoClear: false);
        };
        _demoTimer.Start();
    }

    private void PlayStartupAnimation(bool initialLaunch, bool showControlAfter)
    {
        if (_startupPeephole is not null || _petWindow is null || _controlWindow is null ||
            _statusBubble is null || _dshStatusBubble is null)
            return;

        _statusBubble.Hide();
        _dshStatusBubble.Hide();
        _antigravityStatusBubble?.Hide();
        if (_petWindow.IsVisible) _petWindow.Hide();
        _beanOverlay?.SetActive(false);

        try
        {
            var intro = new StartupPeepholeWindow();
            _startupPeephole = intro;
            intro.Completed += (_, _) =>
            {
                _startupPeephole = null;
                ShowMainWindows(showControlAfter, playWave: initialLaunch);
            };
            intro.Show();
            intro.Activate();
        }
        catch
        {
            _startupPeephole = null;
            ShowMainWindows(showControlAfter, playWave: initialLaunch);
        }
    }

    private void ShowMainWindows(bool showControl, bool playWave)
    {
        if (_petWindow is null || _controlWindow is null || _statusBubble is null || _dshStatusBubble is null) return;
        SyncBubbleSuppression();
        if (_settings.BeanCursorModeEnabled && !_demoCapture)
        {
            if (_petWindow.IsVisible) _petWindow.Hide();
            _statusBubble.Owner = null;
            _dshStatusBubble.Owner = null;
            if (_antigravityStatusBubble is not null) _antigravityStatusBubble.Owner = null;
            SyncBeanOverlaySettings();
            _beanOverlay?.SetActive(true);
            if (_lastCodexActivity is not null) _statusBubble.UpdateActivity(_lastCodexActivity);
            if (_lastDshActivity is not null) _dshStatusBubble.UpdateActivity(_lastDshActivity);
            if (_lastAntigravityActivity is not null) _antigravityStatusBubble?.UpdateActivity(_lastAntigravityActivity);
            if (showControl) _controlWindow.ShowAndActivate();
            if (playWave) _beanOverlay?.TriggerDemoAction("waving");
            return;
        }
        _beanOverlay?.SetActive(false);
        if (!_petWindow.IsVisible) _petWindow.Show();
        if (_statusBubble.Owner is null) _statusBubble.Owner = _petWindow;
        if (_dshStatusBubble.Owner is null) _dshStatusBubble.Owner = _petWindow;
        if (_antigravityStatusBubble is not null && _antigravityStatusBubble.Owner is null) _antigravityStatusBubble.Owner = _petWindow;
        if (_lastCodexActivity is not null) _statusBubble.UpdateActivity(_lastCodexActivity);
        if (_lastDshActivity is not null) _dshStatusBubble.UpdateActivity(_lastDshActivity);
        if (_lastAntigravityActivity is not null) _antigravityStatusBubble?.UpdateActivity(_lastAntigravityActivity);
        if (showControl) _controlWindow.ShowAndActivate();
        if (playWave) _petWindow.PlayTransient("waving", autoClear: true);
    }

    private void SetBeanCursorMode(bool enabled)
    {
        if (_demoCapture || _petWindow is null || _statusBubble is null || _dshStatusBubble is null) return;
        _settings.BeanCursorModeEnabled = enabled;
        _controlWindow?.SetBeanCursorMode(enabled);
        _tray?.SetBeanCursorMode(enabled);
        if (enabled)
        {
            _statusBubble.Owner = null;
            _dshStatusBubble.Owner = null;
            if (_antigravityStatusBubble is not null) _antigravityStatusBubble.Owner = null;
            if (_petWindow.IsVisible) _petWindow.Hide();
            SyncBeanOverlaySettings();
            _beanOverlay?.SetActive(true);
        }
        else
        {
            _beanOverlay?.SetActive(false);
            if (!_petWindow.IsVisible) _petWindow.Show();
            _statusBubble.Owner = _petWindow;
            _dshStatusBubble.Owner = _petWindow;
            if (_antigravityStatusBubble is not null) _antigravityStatusBubble.Owner = _petWindow;
        }
        SyncBubbleSuppression();
        _statusBubble.RefreshPosition();
        _dshStatusBubble.RefreshPosition();
        _antigravityStatusBubble?.RefreshPosition();
        QueueSave();
    }

    private void SetBeanFollowCursor(bool enabled)
    {
        _settings.BeanFollowCursorEnabled = enabled;
        _controlWindow?.SetBeanFollowCursor(enabled);
        _tray?.SetFollowCursor(enabled);
        SyncBeanOverlaySettings();
        SyncBubbleSuppression();
        RefreshAllBubbles();
        QueueSave();
    }

    private void SyncBubbleSuppression()
    {
        var suppressed = !_demoCapture && _settings.BeanCursorModeEnabled && _settings.BeanFollowCursorEnabled;
        if (_statusBubble is not null) _statusBubble.Suppressed = suppressed;
        if (_dshStatusBubble is not null) _dshStatusBubble.Suppressed = suppressed;
        if (_antigravityStatusBubble is not null) _antigravityStatusBubble.Suppressed = suppressed;
    }

    private void RefreshAllBubbles()
    {
        _statusBubble?.RefreshPosition();
        _dshStatusBubble?.RefreshPosition();
        _antigravityStatusBubble?.RefreshPosition();
    }

    private void SyncSoundSettings()
    {
        if (_sounds is null || _controlWindow is null) return;
        _sounds.Enabled = _controlWindow.SoundEnabled;
        _sounds.VoicePackEnabled = _controlWindow.VoicePackEnabled;
        _sounds.Volume = _controlWindow.BeanSoundVolume;
        _sounds.InteractionEnabled = _controlWindow.SoundInteractionEnabled;
        _sounds.AiAlertsEnabled = _controlWindow.SoundAiAlertsEnabled;
        _sounds.RestMusicEnabled = _controlWindow.SoundRestMusicEnabled;
        _controlWindow.UpdateSoundPackStatus(_sounds.Summary, _sounds.VoicePackEnabled);
    }

    private void SyncBeanOverlaySettings()
    {
        if (_beanOverlay is null || _controlWindow is null || _petWindow is null) return;
        _beanOverlay.ApplyConfig(new GuguPet.CursorPet.BeanOverlayConfig
        {
            FollowCursor = _controlWindow.BeanFollowCursorEnabled,
            ModelStyle = _controlWindow.BeanModelStyle,
            Skin = _controlWindow.BeanSkin,
            PetWidth = _petWindow.Width,
            Opacity = _petWindow.Opacity,
            AnimationSpeed = _petWindow.AnimationSpeed,
            StayOnTop = _petWindow.StayOnTop,
            ReducedMotion = _petWindow.ReducedMotion,
            GazeEnabled = _petWindow.GazeEnabled,
            GazeHoldSeconds = _petWindow.GazeHoldSeconds,
            AutoIdleActions = _petWindow.AutoIdleActions,
            IdleActionIntervalSeconds = _petWindow.IdleActionIntervalSeconds,
            AutoRoam = _petWindow.AutoRoam,
            RoamSpeed = _petWindow.RoamSpeed,
            ChaseFastCursor = _petWindow.ChaseFastCursor,
            EdgeActionsEnabled = _petWindow.EdgeActionsEnabled,
            WindowEdgePerchEnabled = _controlWindow.WindowEdgePerchEnabled,
            Accessory = _controlWindow.BeanAccessory,
            SoundVolume = _controlWindow.BeanSoundVolume,
            CookieDragEnabled = _controlWindow.BeanCookieDragEnabled,
            HideFromCapture = _controlWindow.BeanHideFromCapture,
            CursorToy = _controlWindow.BeanCursorToy
        });
    }

    private void ScheduleBubblePreview(string requestedState)
    {
        if (_statusBubble is null || _dshStatusBubble is null) return;
        var previewAll = requestedState.Equals("all", StringComparison.OrdinalIgnoreCase);
        var previewBoth = previewAll || requestedState.Equals("both", StringComparison.OrdinalIgnoreCase);
        var state = requestedState.ToLowerInvariant() switch
        {
            "waiting" => "waiting",
            "failed" => "failed",
            "review" => "review",
            _ => "running"
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _statusBubble.ActivityBubbleEnabled = true;
            _statusBubble.DisplaySeconds = 30;
            var statusLabel = state switch
            {
                "waiting" => LocalizationService.T("需要确认"),
                "failed" => LocalizationService.T("出错了"),
                "review" => LocalizationService.T("已完成"),
                _ => LocalizationService.T("工作中")
            };
            var message = state switch
            {
                "waiting" => LocalizationService.T("Codex 等待你的选择"),
                "failed" => LocalizationService.T("点击返回任务查看"),
                "review" => LocalizationService.T("已经准备好啦"),
                _ => LocalizationService.T("正在整理当前任务…")
            };
            var task = new CodexTaskSummary(
                "ui-preview", LocalizationService.T("咕嘎 UI 实机预览"), state, statusLabel, message, DateTimeOffset.Now);
            _statusBubble.UpdateActivity(new CodexActivityState(
                state, message, DateTimeOffset.Now, task.ThreadId, new[] { task }));
            if (!previewBoth) return;

            var dshTask = new CodexTaskSummary(
                "dsh-ui-preview",
                LocalizationService.T("DSH 任务"),
                "waiting",
                LocalizationService.T("需要输入"),
                LocalizationService.T("DSH 需要你的输入或批准"),
                DateTimeOffset.Now,
                "dsh");
            _dshStatusBubble.ActivityBubbleEnabled = true;
            _dshStatusBubble.DisplaySeconds = 30;
            _dshStatusBubble.UpdateActivity(new CodexActivityState(
                "waiting",
                dshTask.Message,
                dshTask.UpdatedAt,
                dshTask.ThreadId,
                new[] { dshTask },
                "dsh"));
            if (previewAll && _antigravityStatusBubble is not null)
            {
                _antigravityStatusBubble.ActivityBubbleEnabled = true;
                _antigravityStatusBubble.DisplaySeconds = 30;
                var agTask = new CodexTaskSummary("antigravity-ui-preview", "Antigravity", "running",
                    LocalizationService.T("运行中"), LocalizationService.T("Antigravity 正在处理任务"), DateTimeOffset.Now, "antigravity");
                _antigravityStatusBubble.UpdateActivity(new CodexActivityState("running", agTask.Message,
                    agTask.UpdatedAt, agTask.ThreadId, new[] { agTask }, "antigravity"));
            }
        };
        timer.Start();
    }

    private void ApplyPetSettings(AppSettings value)
    {
        if (_petWindow is null) return;
        _petWindow.SetPetWidth(value.PetWidth);
        _petWindow.Opacity = Math.Clamp(value.Opacity, 0.2, 1);
        _petWindow.AnimationSpeed = value.AnimationSpeed;
        _petWindow.GazeEnabled = value.GazeEnabled;
        _petWindow.GazeHoldSeconds = value.GazeHoldSeconds;
        _petWindow.StayOnTop = value.StayOnTop;
        _petWindow.ReducedMotion = value.ReducedMotion;
        _petWindow.AutoIdleActions = value.AutoIdleActions;
        _petWindow.IdleActionIntervalSeconds = value.IdleActionIntervalSeconds;
        _petWindow.AutoRoam = value.AutoRoam;
        _petWindow.RoamSpeed = value.RoamSpeed;
        _petWindow.ChaseFastCursor = value.ChaseFastCursor;
        _petWindow.EdgeActionsEnabled = value.EdgeActionsEnabled;
        if (value.Left is double left && value.Top is double top)
            _petWindow.PlaceInsideWorkArea(left, top);
    }

    private void SetStartup(bool enabled)
    {
        try
        {
            StartupManager.SetEnabled(enabled);
            _settings.StartWithWindows = enabled;
        }
        catch
        {
            _settings.StartWithWindows = StartupManager.IsEnabled();
        }
        _controlWindow?.SetStartup(_settings.StartWithWindows);
        _tray?.SetStartup(_settings.StartWithWindows);
        QueueSave();
    }

    private void SetCodexStartup(bool enabled)
    {
        try
        {
            CodexLaunchWatcherManager.SetEnabled(enabled);
            _settings.StartWithCodex = enabled;
        }
        catch
        {
            try { _settings.StartWithCodex = CodexLaunchWatcherManager.IsEnabled(); }
            catch { _settings.StartWithCodex = false; }
        }
        _controlWindow?.SetCodexStartup(_settings.StartWithCodex);
        QueueSave();
    }

    private void SynchronizeCodexStartupIntegration()
    {
        try { _settings.StartWithCodex = CodexLaunchWatcherManager.EnsureCurrent(); }
        catch { _settings.StartWithCodex = false; }
    }

    private void ConfigureAutoUpdate()
    {
        _updateTimer = new DispatcherTimer();
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Stop();
            await CheckForUpdatesAsync(manual: false);
        };
        if (_settings.AutoUpdateEnabled)
        {
            _controlWindow?.SetUpdateStatus(LocalizationService.T("等待自动检查更新"));
            ScheduleUpdateCheck(TimeSpan.FromSeconds(8));
        }
        else
        {
            _controlWindow?.SetUpdateStatus(LocalizationService.T("自动更新已关闭"));
        }
    }

    private void SetAutoUpdate(bool enabled)
    {
        _settings.AutoUpdateEnabled = enabled;
        _updateCancellation?.Cancel();
        _updateTimer?.Stop();
        if (enabled)
        {
            _controlWindow?.SetUpdateStatus(LocalizationService.T("等待自动检查更新"));
            ScheduleUpdateCheck(TimeSpan.FromSeconds(1));
        }
        else
        {
            _controlWindow?.SetUpdateStatus(LocalizationService.T("自动更新已关闭"));
        }
        QueueSave();
    }

    private void ScheduleUpdateCheck(TimeSpan delay)
    {
        if (_updateTimer is null || !_settings.AutoUpdateEnabled || _updateInstallPending) return;
        _updateTimer.Stop();
        _updateTimer.Interval = delay;
        _updateTimer.Start();
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_updateCheckRunning || _updateInstallPending) return;
        _updateTimer?.Stop();
        _updateCheckRunning = true;
        _updateCancellation?.Dispose();
        _updateCancellation = new CancellationTokenSource();
        var cancellationToken = _updateCancellation.Token;
        try
        {
            _controlWindow?.SetUpdateStatus(LocalizationService.T("正在检查更新…"));
            var release = await UpdateService.CheckAsync(cancellationToken);
            if (release is null)
            {
                _controlWindow?.SetUpdateStatus(
                    LocalizationService.F("当前已是最新版 v{0}", UpdateService.CurrentVersion.ToString(3)));
                return;
            }

            _controlWindow?.SetUpdateStatus(LocalizationService.F("正在下载 {0}…", release.TagName));
            var packagePath = await UpdateService.DownloadAsync(release, cancellationToken);
            _controlWindow?.SetUpdateStatus(LocalizationService.F("{0} 已下载并通过校验", release.TagName));
            var answer = System.Windows.MessageBox.Show(
                LocalizationService.F("咕嘎 {0} 已下载并通过 SHA-256 校验。现在安装并重启吗？旧程序目录会保留为回滚备份。", release.TagName),
                LocalizationService.T("咕嘎更新"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (answer != MessageBoxResult.Yes)
            {
                _controlWindow?.SetUpdateStatus(LocalizationService.F("{0} 已就绪，稍后可再次检查安装", release.TagName));
                return;
            }

            _controlWindow?.SetUpdateStatus(LocalizationService.T("正在准备安装并重启…"));
            if (!UpdateService.TryLaunchInstaller(packagePath, out var error))
            {
                _controlWindow?.SetUpdateStatus(LocalizationService.F("无法启动更新器：{0}", error));
                return;
            }
            _updateInstallPending = true;
            ExitApplication();
        }
        catch (OperationCanceledException)
        {
            if (manual)
                _controlWindow?.SetUpdateStatus(LocalizationService.T("更新检查已取消"));
        }
        catch (Exception exception)
        {
            _controlWindow?.SetUpdateStatus(LocalizationService.F("更新检查失败：{0}", exception.Message));
        }
        finally
        {
            _updateCheckRunning = false;
            if (_settings.AutoUpdateEnabled && !_updateInstallPending)
                ScheduleUpdateCheck(TimeSpan.FromHours(6));
        }
    }

    private void PrepareFilesForCodex(IReadOnlyList<string> files)
    {
        if (_statusBubble is null) return;
        var existing = files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (existing.Length == 0)
        {
            _statusBubble.ShowNotice(
                LocalizationService.T("文件未加入"),
                LocalizationService.T("拖入的项目不是可读取文件。"));
            return;
        }

        try
        {
            var paths = new StringCollection();
            paths.AddRange(existing);
            System.Windows.Clipboard.SetFileDropList(paths);
        }
        catch
        {
            try { System.Windows.Clipboard.SetText(string.Join(Environment.NewLine, existing)); }
            catch { }
        }

        CodexWindowActivator.ActivateOrLaunch();
        _statusBubble.ShowNotice(
            LocalizationService.T("文件已准备"),
            existing.Length == 1
                ? LocalizationService.F("已复制 {0}，在 Codex 输入框粘贴即可加入任务。", Path.GetFileName(existing[0]))
                : LocalizationService.F("已复制 {0} 个文件，在 Codex 输入框粘贴即可加入任务。", existing.Length));
    }

    private void QueueSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveSettings()
    {
        if (_demoCapture) return;
        if (_petWindow is null || _controlWindow is null || _statusBubble is null) return;
        if (_settings.BeanCursorModeEnabled && !_settings.BeanFollowCursorEnabled && _beanOverlay?.GetSavedWpfTopLeft() is var pos3d && pos3d.HasValue)
        {
            _settings.Left = pos3d.Value.Left;
            _settings.Top = pos3d.Value.Top;
        }
        else
        {
            _settings.Left = _petWindow.Left;
            _settings.Top = _petWindow.Top;
        }
        _settings.PetWidth = _petWindow.Width;
        _settings.Opacity = _petWindow.Opacity;
        _settings.AnimationSpeed = _petWindow.AnimationSpeed;
        _settings.GazeEnabled = _petWindow.GazeEnabled;
        _settings.GazeHoldSeconds = _petWindow.GazeHoldSeconds;
        _settings.StayOnTop = _petWindow.StayOnTop;
        _settings.ReducedMotion = _petWindow.ReducedMotion;
        _settings.AutoIdleActions = _petWindow.AutoIdleActions;
        _settings.IdleActionIntervalSeconds = _petWindow.IdleActionIntervalSeconds;
        _settings.AutoRoam = _petWindow.AutoRoam;
        _settings.RoamSpeed = _petWindow.RoamSpeed;
        _settings.ChaseFastCursor = _petWindow.ChaseFastCursor;
        _settings.EdgeActionsEnabled = _petWindow.EdgeActionsEnabled;
        _settings.WindowEdgePerchEnabled = _controlWindow.WindowEdgePerchEnabled;
        _settings.PomodoroFocusMinutes = _controlWindow.PomodoroFocusMinutes;
        _settings.PomodoroBreakMinutes = _controlWindow.PomodoroBreakMinutes;
        _settings.MusicSyncEnabled = _controlWindow.MusicSyncEnabled;
        _settings.CodexSyncEnabled = _controlWindow.CodexSyncEnabled;
        _settings.AntigravitySyncEnabled = _controlWindow.AntigravitySyncEnabled;
        _settings.ActivityBubbleEnabled = _statusBubble.ActivityBubbleEnabled;
        _settings.BubbleDisplaySeconds = _statusBubble.DisplaySeconds;
        _settings.StartupAnimationEnabled = _controlWindow.StartupAnimationEnabled;
        _settings.ShowControlPanelOnLaunch = _controlWindow.ShowControlPanelOnLaunch;
        _settings.AutoUpdateEnabled = _controlWindow.AutoUpdateEnabled;
        _settings.Language = _controlWindow.SelectedLanguage;
        _settings.BeanCursorModeEnabled = _controlWindow.BeanCursorModeEnabled;
        _settings.BeanFollowCursorEnabled = _controlWindow.BeanFollowCursorEnabled;
        _settings.BeanModelStyle = _controlWindow.BeanModelStyle;
        _settings.BeanSkin = _controlWindow.BeanSkin;
        _settings.SoundEnabled = _controlWindow.SoundEnabled;
        _settings.VoicePackEnabled = _controlWindow.VoicePackEnabled;
        _settings.BeanSoundVolume = _controlWindow.BeanSoundVolume;
        _settings.SoundInteractionEnabled = _controlWindow.SoundInteractionEnabled;
        _settings.SoundAiAlertsEnabled = _controlWindow.SoundAiAlertsEnabled;
        _settings.SoundRestMusicEnabled = _controlWindow.SoundRestMusicEnabled;
        _settings.BeanCookieDragEnabled = _controlWindow.BeanCookieDragEnabled;
        _settings.BeanHideFromCapture = _controlWindow.BeanHideFromCapture;
        _settings.BeanCursorToy = _controlWindow.BeanCursorToy;
        _settings.BeanAccessory = _controlWindow.BeanAccessory;
        try { SettingsStore.Save(_settings); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void ExitApplication()
    {
        _demoTimer?.Stop();
        _updateTimer?.Stop();
        _updateCancellation?.Cancel();
        _updateCancellation?.Dispose();
        _saveTimer.Stop();
        SaveSettings();
        _bridge?.Dispose();
        _codexActivity?.Dispose();
        _dshActivity?.Dispose();
        _antigravityActivity?.Dispose();
        _music?.Dispose();
        _pomodoro?.Dispose();
        _sounds?.Dispose();
        _tray?.Dispose();
        _beanOverlay?.Dispose();
        GuguPet.CursorPet.GuguCursorToys.Restore();
        _controlWindow?.ForceClose();
        _statusBubble?.Close();
        _dshStatusBubble?.Close();
        _antigravityStatusBubble?.Close();
        _petWindow?.Close();
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        Shutdown();
    }
}
