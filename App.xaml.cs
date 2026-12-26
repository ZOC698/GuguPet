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
            GuguPet.CursorPet.BeanGuguOverlayForm.RenderQaContactSheet(qaArg.Split('=', 2)[1]);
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
        foreach (var bubble in bubbles) bubble.SetPeers(bubbles);
        _music = new MusicPlaybackService(state => Dispatcher.BeginInvoke(() =>
        {
            _controlWindow?.UpdateMusicState(state);
            _petWindow?.SetMusicPlayback(_settings.MusicSyncEnabled && state.IsPlaying);
        }));
        _controlWindow = new ControlWindow(_petWindow, bubbles, _music, _settings);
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
            if (!enabled) _petWindow.SetMusicPlayback(false);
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
        _controlWindow.BeanSettingsChanged += (_, _) => SyncBeanOverlaySettings();
        _controlWindow.BeanDemoActionRequested += (_, action) =>
        {
            if (!_settings.BeanCursorModeEnabled) SetBeanCursorMode(true);
            _beanOverlay?.TriggerDemoAction(action);
        };
        _beanOverlay = new GuguPet.CursorPet.BeanGuguOverlayForm();
        _beanOverlay.ToggleControlPanelRequested += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_controlWindow is null) return;
            if (_controlWindow.IsVisible) _controlWindow.Hide();
            else _controlWindow.ShowAndActivate();
        });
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
                if (_settings.BeanCursorModeEnabled) _beanOverlay?.TriggerDemoAction("call");
                else _petWindow.PlayTransient("cookie", autoClear: true);
            }),
            enabled => Dispatcher.Invoke(() => SetBeanCursorMode(enabled)),
            paused => Dispatcher.Invoke(() => _beanOverlay?.SetPaused(paused)),
            enabled => Dispatcher.Invoke(() =>
            {
                _petWindow.AutoRoam = enabled;
                _controlWindow.SetAutoRoam(enabled);
                QueueSave();
            }),
            enabled => Dispatcher.Invoke(() => SetStartup(enabled)),
            () => Dispatcher.Invoke(ExitApplication),
            _settings.BeanCursorModeEnabled,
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
            _petWindow.AcknowledgeProgress(
                activeBubble.Left + activeBubble.ActualWidth / 2,
                activeBubble.Top + activeBubble.ActualHeight / 2);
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
            if (playWave) _beanOverlay?.TriggerDemoAction("call");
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
        _statusBubble.RefreshPosition();
        _dshStatusBubble.RefreshPosition();
        _antigravityStatusBubble?.RefreshPosition();
        QueueSave();
    }

    private void SyncBeanOverlaySettings()
    {
        if (_beanOverlay is null || _controlWindow is null) return;
        _beanOverlay.ApplySettings(
            _controlWindow.BeanSkin,
            _controlWindow.BeanSize,
            _controlWindow.BeanSoundVolume,
            _controlWindow.BeanCookieDragEnabled,
            _controlWindow.BeanHideFromCapture,
            _controlWindow.BeanCursorToy);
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
        _settings.Left = _petWindow.Left;
        _settings.Top = _petWindow.Top;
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
        _settings.BeanSkin = _controlWindow.BeanSkin;
        _settings.BeanSize = _controlWindow.BeanSize;
        _settings.BeanSoundVolume = _controlWindow.BeanSoundVolume;
        _settings.BeanCookieDragEnabled = _controlWindow.BeanCookieDragEnabled;
        _settings.BeanHideFromCapture = _controlWindow.BeanHideFromCapture;
        _settings.BeanCursorToy = _controlWindow.BeanCursorToy;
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
