using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using GuguPet.CursorPet;
using GuguPet.Desktop.Platform;
using GuguPet.Desktop.Views;
using GuguPet.Platform;

namespace GuguPet.Desktop;

public sealed class App : Application
{
    private IPlatformHost? _host;
    private IAudioBackend? _audio;
    private GuguSoundService? _sound;
    private PomodoroTimerService? _pomodoro;
    private AppSettings _settings = new();

    private PetOverlayWindow? _petWindow;
    private ControlWindow? _controlWindow;
    private readonly Dictionary<string, StatusBubbleWindow> _bubbles = new(StringComparer.OrdinalIgnoreCase);

    private CodexActivityWatcher? _codexWatcher;
    private DshActivityWatcher? _dshWatcher;
    private AntigravityActivityWatcher? _agWatcher;
    private BridgeStateWatcher? _bridgeWatcher;

    private CodexActivityState? _codexState;
    private CodexActivityState? _dshState;
    private CodexActivityState? _agState;
    private string _lastMergedAiState = "idle";

    private TrayIcon? _trayIcon;
    private NativeMenuItem? _trayFollowItem;
    private NativeMenuItem? _trayPomoItem;
    private bool _shuttingDown;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += (_, _) => Cleanup();
            InitializeRuntime(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void InitializeRuntime(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _settings = SettingsStore.Load();
        LocalizationService.Initialize(_settings.Language);
        _host = PlatformHostFactory.Create();
        _audio = _host.CreateAudioBackend();
        _sound = new GuguSoundService(_audio);
        _sound.ApplySettings(_settings);
        _pomodoro = new PomodoroTimerService(_settings.PomodoroFocusMinutes, _settings.PomodoroBreakMinutes);
        _pomodoro.Changed += snap => Dispatcher.UIThread.Post(() => UpdateTrayTooltip(snap));
        _pomodoro.PhaseCompleted += OnPomodoroPhaseCompleted;

        DiagnosticLogger.Info($"Started GuguPet Desktop on {_host.OsLabel} ({_host.DisplayServer}), audio={_audio.BackendName}");

        _petWindow = new PetOverlayWindow(_host, _sound, _pomodoro, _settings);
        _petWindow.OpenControlPanelRequested += ShowControlWindow;
        _petWindow.ToggleFollowCursorRequested += ToggleFollowCursor;
        _petWindow.FeedCookieRequested += () => _petWindow.TriggerAction("cookie");
        _petWindow.TogglePomodoroRequested += () => _pomodoro.ToggleQuick();
        _petWindow.SwitchFormRequested += SwitchForm;
        _petWindow.CopyDiagnosticsRequested += () => _ = CopyDiagnosticsToClipboardAsync();
        _petWindow.ExitRequested += () => RequestShutdown(desktop);
        _petWindow.PetMoved += (_, _, _, _) => RepositionVisibleBubbles();

        foreach (var src in new[] { "codex", "dsh", "antigravity" })
            _bubbles[src] = new StatusBubbleWindow(src, source => _host.ActivateAgentApp(source));

        SetupTrayIcon(desktop);
        ConfigureWatchers();
        ApplyRuntimeSettings();

        if (Program.IsGuiSmokeTest)
        {
            _petWindow.Show();
            ShowControlWindow();
            DispatcherTimer.RunOnce(() =>
            {
                if (!string.IsNullOrWhiteSpace(Program.PanelQaPath) && _controlWindow is not null)
                {
                    try
                    {
                        var sz = _controlWindow.ClientSize;
                        int pw = Math.Max(480, (int)Math.Round(sz.Width));
                        int ph = Math.Max(640, (int)Math.Round(sz.Height));
                        using var rtb = new RenderTargetBitmap(new PixelSize(pw, ph), new Vector(96, 96));
                        rtb.Render(_controlWindow);
                        var dir = Path.GetDirectoryName(Path.GetFullPath(Program.PanelQaPath));
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        rtb.Save(Program.PanelQaPath);
                        Console.WriteLine($"PANEL_QA_IMAGE={Path.GetFullPath(Program.PanelQaPath)}");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"WARN panel-qa capture skipped: {ex.Message}");
                    }
                }
                Console.WriteLine("PASS gui-smoke-test: PetOverlayWindow + ControlWindow rendered cleanly");
                RequestShutdown(desktop);
            }, TimeSpan.FromMilliseconds(950));
            return;
        }

        if (_settings.StartupAnimationEnabled)
        {
            var peep = new StartupPeepholeWindow(() =>
            {
                _petWindow.Show();
                if (_settings.ShowControlPanelOnLaunch) ShowControlWindow();
            });
            peep.Show();
        }
        else
        {
            _petWindow.Show();
            if (_settings.ShowControlPanelOnLaunch) ShowControlWindow();
        }
    }

    private void SetupTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            using var iconStream = AssetLoader.Open(new Uri("avares://GuguPet/Assets/gugu-icon.png"));
            var winIcon = new WindowIcon(iconStream);

            var menu = new NativeMenu();
            var openItem = new NativeMenuItem(LocalizationService.T("打开控制台"));
            openItem.Click += (_, _) => ShowControlWindow();

            _trayFollowItem = new NativeMenuItem(LocalizationService.T("持续跟随光标"))
            {
                ToggleType = NativeMenuItemToggleType.CheckBox,
                IsChecked = _settings.BeanFollowCursorEnabled
            };
            _trayFollowItem.Click += (_, _) => ToggleFollowCursor();

            var cookieItem = new NativeMenuItem(LocalizationService.T("投喂饼干"));
            cookieItem.Click += (_, _) => _petWindow?.TriggerAction("cookie");

            _trayPomoItem = new NativeMenuItem(LocalizationService.T("开始专注番茄钟"));
            _trayPomoItem.Click += (_, _) => _pomodoro?.ToggleQuick();

            var diagItem = new NativeMenuItem(LocalizationService.T("复制诊断信息"));
            diagItem.Click += (_, _) => _ = CopyDiagnosticsToClipboardAsync();

            var quitItem = new NativeMenuItem(LocalizationService.T("退出"));
            quitItem.Click += (_, _) => RequestShutdown(desktop);

            menu.Add(openItem);
            menu.Add(_trayFollowItem);
            menu.Add(cookieItem);
            menu.Add(_trayPomoItem);
            menu.Add(new NativeMenuItemSeparator());
            menu.Add(diagItem);
            menu.Add(quitItem);

            _trayIcon = new TrayIcon
            {
                Icon = winIcon,
                ToolTipText = "GuguPet",
                Menu = menu
            };
            _trayIcon.Clicked += (_, _) => ShowControlWindow();
            TrayIcon.SetIcons(this, new TrayIcons { _trayIcon });
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Warn($"TrayIcon initialization skipped: {ex.Message}");
        }
    }

    private void UpdateTrayTooltip(PomodoroSnapshot snap)
    {
        if (_trayIcon is not null)
            _trayIcon.ToolTipText = snap.IsActive ? $"GuguPet · {snap.RemainingText}" : "GuguPet";
        if (_trayPomoItem is not null)
            _trayPomoItem.Header = snap.IsActive
                ? $"{LocalizationService.T("番茄钟")}: {snap.RemainingText}"
                : LocalizationService.T("开始专注番茄钟");
    }

    private void RequestShutdown(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        desktop.Shutdown(0);
    }

    private void ShowControlWindow()
    {
        if (_shuttingDown || _host is null || _sound is null || _pomodoro is null) return;
        if (_controlWindow is null)
        {
            _controlWindow = new ControlWindow(
                _settings,
                _host,
                _sound,
                _pomodoro,
                ApplyRuntimeSettings,
                action => _petWindow?.TriggerAction(action),
                BuildDiagnosticReport);
            _controlWindow.Closing += (_, e) =>
            {
                if (!_shuttingDown)
                {
                    e.Cancel = true;
                    _controlWindow.Hide();
                }
            };
        }
        else
        {
            _controlWindow.SyncFromSettings();
        }

        if (!_controlWindow.IsVisible) _controlWindow.Show();
        _controlWindow.Activate();
    }

    private void ToggleFollowCursor()
    {
        if (_host is null || !_host.SupportsCursorFollow) return;
        _settings.BeanFollowCursorEnabled = !_settings.BeanFollowCursorEnabled;
        ApplyRuntimeSettings();
        _controlWindow?.SyncFromSettings();
    }

    private void SwitchForm(int formIndex)
    {
        if (formIndex == 2)
        {
            _settings.BeanCursorModeEnabled = false;
        }
        else
        {
            _settings.BeanCursorModeEnabled = true;
            _settings.BeanModelStyle = formIndex == 1 ? BeanGuguModel.StyleParametric : BeanGuguModel.StyleClay;
        }
        ApplyRuntimeSettings();
        _controlWindow?.SyncFromSettings();
    }

    private void ApplyRuntimeSettings()
    {
        try { SettingsStore.Save(_settings); } catch { }
        _sound?.ApplySettings(_settings);
        _petWindow?.ApplySettings(_settings);

        if (_trayFollowItem is not null)
            _trayFollowItem.IsChecked = _settings.BeanFollowCursorEnabled;

        if (_settings.BeanFollowCursorEnabled || !_settings.ActivityBubbleEnabled)
        {
            foreach (var b in _bubbles.Values) b.Dismiss();
        }

        if (_host is not null)
        {
            if (_settings.MusicSyncEnabled)
                _host.StartMusicSync(snap => Dispatcher.UIThread.Post(() => OnMusicChanged(snap)));
            else
            {
                _host.StopMusicSync();
                OnMusicChanged(MusicSessionSnapshot.Empty);
            }
        }
    }

    private void ConfigureWatchers()
    {
        try
        {
            _codexWatcher = new CodexActivityWatcher(AppPaths.CodexSessionsDirectory, state =>
                Dispatcher.UIThread.Post(() => OnSourceActivity("codex", state)));
        }
        catch (Exception ex) { DiagnosticLogger.Warn($"Codex watcher unavailable: {ex.Message}"); }

        try
        {
            _dshWatcher = new DshActivityWatcher(state =>
                Dispatcher.UIThread.Post(() => OnSourceActivity("dsh", state)));
        }
        catch (Exception ex) { DiagnosticLogger.Warn($"DSH watcher unavailable: {ex.Message}"); }

        try
        {
            _agWatcher = new AntigravityActivityWatcher(AppPaths.AntigravityDataDirectory, state =>
                Dispatcher.UIThread.Post(() => OnSourceActivity("antigravity", state)));
        }
        catch (Exception ex) { DiagnosticLogger.Warn($"Antigravity watcher unavailable: {ex.Message}"); }

        try
        {
            _bridgeWatcher = new BridgeStateWatcher(AppPaths.BridgeStatePath, bridge =>
                Dispatcher.UIThread.Post(() => _petWindow?.SetAiState(bridge.State)));
        }
        catch (Exception ex) { DiagnosticLogger.Warn($"Bridge watcher unavailable: {ex.Message}"); }
    }

    private void OnSourceActivity(string source, CodexActivityState state)
    {
        if (_shuttingDown) return;
        switch (source)
        {
            case "codex":
                if (!_settings.CodexSyncEnabled) return;
                _codexState = state;
                break;
            case "dsh":
                if (!_settings.CodexSyncEnabled) return;
                _dshState = state;
                break;
            case "antigravity":
                if (!_settings.AntigravitySyncEnabled) return;
                _agState = state;
                break;
        }

        var merged = ActivityStateMerger.Merge(_codexState, _dshState, _agState);
        _controlWindow?.UpdateActivityTasks(merged.Tasks);
        _petWindow?.SetAiState(merged.State);

        if (!string.Equals(merged.State, _lastMergedAiState, StringComparison.OrdinalIgnoreCase))
        {
            _lastMergedAiState = merged.State;
            switch (merged.State)
            {
                case "review": _sound?.Play("task_complete"); break;
                case "waiting": _sound?.Play("task_waiting"); break;
                case "failed": _sound?.Play("task_failed"); break;
                case "interrupted": _sound?.Play("task_interrupted"); break;
            }
        }

        // Respect user preference: never show AI status bubbles during Follow-Cursor mode!
        if (_settings.BeanFollowCursorEnabled || !_settings.ActivityBubbleEnabled)
        {
            foreach (var b in _bubbles.Values) b.Dismiss();
            return;
        }

        if (_bubbles.TryGetValue(source, out var bubble) && !bubble.IsClosed)
        {
            if (state.State is "idle")
            {
                bubble.Dismiss();
            }
            else
            {
                bool persistent = state.State is "running" or "waiting";
                var label = state.State switch
                {
                    "running" => LocalizationService.T("运行中"),
                    "waiting" => LocalizationService.T("需要输入"),
                    "failed" => LocalizationService.T("出错了"),
                    "review" => LocalizationService.T("已完成"),
                    "interrupted" => LocalizationService.T("已中止"),
                    _ => ""
                };
                bubble.ShowMessage(label, state.Message, _settings.BubbleDisplaySeconds, persistent);
                if (!bubble.IsVisible && !bubble.IsClosed && !_shuttingDown) bubble.Show();
                RepositionVisibleBubbles();
            }
        }
    }

    private void RepositionVisibleBubbles()
    {
        if (_shuttingDown || _petWindow is null) return;
        var screen = _petWindow.Screens.Primary;
        if (screen is null) return;
        var wa = screen.WorkingArea;
        double scale = _petWindow.CurrentDpiScale;
        int curBottom = wa.Bottom - (int)(18 * scale);

        foreach (var key in new[] { "codex", "dsh", "antigravity" })
        {
            if (!_bubbles.TryGetValue(key, out var b) || !b.IsVisible || !b.HasActiveMessage) continue;
            int bw = Math.Max(220, (int)Math.Round(b.Bounds.Width * scale));
            int bh = Math.Max(68, (int)Math.Round(b.Bounds.Height * scale));
            int bx = wa.Right - bw - (int)(18 * scale);
            int by = curBottom - bh;
            b.Position = new PixelPoint(bx, by);
            curBottom = by - (int)(8 * scale);
        }
    }

    private void OnPomodoroPhaseCompleted(PomodoroPhase completedPhase, int completedSessions)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_shuttingDown) return;
            _sound?.Play("pomodoro_done");
            _petWindow?.TriggerAction("celebrate-fireworks");
        });
    }

    private void OnMusicChanged(MusicSessionSnapshot snap)
    {
        if (_shuttingDown) return;
        if (_sound is not null) _sound.SystemMusicPlaying = snap.IsPlaying;
        _petWindow?.SetMusicPlaying(snap.IsPlaying);
        _controlWindow?.UpdateMusic(snap);
    }

    private string BuildDiagnosticReport()
    {
        string modelName = !_settings.BeanCursorModeEnabled
            ? "Classic 2D Sprite"
            : (_settings.BeanModelStyle == BeanGuguModel.StyleParametric ? "Bean 3D" : "Clay 3D");
        return DiagnosticLogger.BuildReport(_host, _audio, _settings, _petWindow?.CurrentDpiScale ?? 1.0, modelName);
    }

    private async Task CopyDiagnosticsToClipboardAsync()
    {
        try
        {
            var clip = (_controlWindow ?? (Window?)_petWindow)?.Clipboard;
            if (clip is not null)
                await clip.SetTextAsync(BuildDiagnosticReport());
        }
        catch { }
    }

    private void Cleanup()
    {
        _shuttingDown = true;
        try { SettingsStore.Save(_settings); } catch { }
        _codexWatcher?.Dispose();
        _dshWatcher?.Dispose();
        _agWatcher?.Dispose();
        _bridgeWatcher?.Dispose();
        _pomodoro?.Dispose();
        _sound?.Dispose();
        _host?.Dispose();
        foreach (var b in _bubbles.Values)
            try { b.Close(); } catch { }
        try { _controlWindow?.Close(); } catch { }
        try { _petWindow?.Close(); } catch { }
    }
}
