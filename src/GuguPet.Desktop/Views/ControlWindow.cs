using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GuguPet.CursorPet;
using GuguPet.Platform;

namespace GuguPet.Desktop.Views;

/// <summary>
/// Cross-platform warm cream-sunlight Control Panel for GuguPet Desktop (Avalonia UI 11).
/// Covers all 3 models, skins, accessories, dual modes, Pomodoro timer, 39-clip hybrid voice pack,
/// AI assistant sync, music sync, macOS/Linux capability onboarding, and one-click beta diagnostics.
/// </summary>
internal sealed class ControlWindow : Window
{
    private const string BetaIssueUrl = "https://github.com/ZOC698/GuguPet/issues/new?template=cross-platform-beta.yml";

    private readonly AppSettings _settings;
    private readonly IPlatformHost _host;
    private readonly GuguSoundService _sound;
    private readonly PomodoroTimerService _pomodoro;
    private readonly Action _onSettingsChanged;
    private readonly Action<string> _onTriggerAction;
    private readonly Func<string> _buildDiagnosticReport;

    private bool _syncing;

    // Key live-updating widgets
    private readonly ComboBox _formCombo;
    private readonly ComboBox _skinCombo;
    private readonly ComboBox _sizeCombo;
    private readonly ComboBox _accessoryCombo;
    private readonly ComboBox _cursorToyCombo;
    private readonly ComboBox _languageCombo;

    private readonly CheckBox _followCursorCheck;
    private readonly CheckBox _autoRoamCheck;
    private readonly CheckBox _windowPerchCheck;
    private readonly CheckBox _edgeActionsCheck;
    private readonly CheckBox _stayOnTopCheck;
    private readonly CheckBox _hideCaptureCheck;
    private readonly CheckBox _reducedMotionCheck;
    private readonly CheckBox _autoStartCheck;
    private readonly CheckBox _startupAnimCheck;

    private readonly CheckBox _soundEnabledCheck;
    private readonly CheckBox _voicePackCheck;
    private readonly CheckBox _soundInteractCheck;
    private readonly CheckBox _soundAiCheck;
    private readonly CheckBox _soundRestCheck;
    private readonly Slider _volumeSlider;
    private readonly TextBlock _volumeLabel;
    private readonly TextBlock _lastClipLabel;

    private readonly TextBlock _pomoClockText;
    private readonly TextBlock _pomoStatusText;
    private readonly NumericUpDown _pomoFocusInput;
    private readonly NumericUpDown _pomoBreakInput;
    private readonly Button _pomoStartPauseBtn;

    private readonly CheckBox _codexSyncCheck;
    private readonly CheckBox _agSyncCheck;
    private readonly CheckBox _bubbleEnabledCheck;
    private readonly CheckBox _musicSyncCheck;
    private readonly TextBlock _musicTrackText;
    private readonly StackPanel _tasksPanel;

    private readonly TextBlock _diagStatusText;

    public ControlWindow(
        AppSettings settings,
        IPlatformHost host,
        GuguSoundService sound,
        PomodoroTimerService pomodoro,
        Action onSettingsChanged,
        Action<string> onTriggerAction,
        Func<string> buildDiagnosticReport)
    {
        _settings = settings;
        _host = host;
        _sound = sound;
        _pomodoro = pomodoro;
        _onSettingsChanged = onSettingsChanged;
        _onTriggerAction = onTriggerAction;
        _buildDiagnosticReport = buildDiagnosticReport;

        Title = $"{LocalizationService.T("咕嘎控制面板")} · Cross-Platform Beta";
        Width = 540;
        Height = 760;
        MinWidth = 460;
        MinHeight = 560;
        Background = SolidColorBrush.Parse("#FAF6F0");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var rootStack = new StackPanel { Spacing = 14, Margin = new Thickness(18) };

        // Header Banner
        rootStack.Children.Add(BuildHeader());

        // Optional macOS Accessibility / Linux Wayland Onboarding Banner
        if (!string.IsNullOrWhiteSpace(_host.PlatformLimitationNotice))
            rootStack.Children.Add(BuildPlatformNoticeBanner());

        // 1. Companion Form, Skin & Accessories Card
        _formCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[]
            {
                LocalizationService.T("混元粘土 3D（低模）"),
                LocalizationService.T("极简豆豆眼 3D"),
                LocalizationService.T("经典 2D 精灵")
            }
        };
        _skinCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = BeanGuguModel.SkinNames.Select(LocalizationService.T).ToArray()
        };
        _sizeCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[]
            {
                LocalizationService.T("小巧"),
                LocalizationService.T("标准"),
                LocalizationService.T("放大")
            }
        };
        _accessoryCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = BeanGuguModel.AccessoryNames.Select(LocalizationService.T).ToArray()
        };

        _formCombo.SelectionChanged += (_, _) => OnUiChanged();
        _skinCombo.SelectionChanged += (_, _) => OnUiChanged();
        _sizeCombo.SelectionChanged += (_, _) => OnUiChanged();
        _accessoryCombo.SelectionChanged += (_, _) => OnUiChanged();

        var formGrid = MakeTwoColGrid(
            (LocalizationService.T("形象模型"), _formCombo),
            (LocalizationService.T("配色皮肤"), _skinCombo),
            (LocalizationService.T("体型大小"), _sizeCombo),
            (LocalizationService.T("季节配饰"), _accessoryCombo));

        var actionWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, action) in new[]
        {
            ("投喂饼干", "cookie"),
            ("抛接饼干", "cookie-toss"),
            ("放烟花", "celebrate-fireworks"),
            ("撒彩纸", "celebrate-confetti"),
            ("摸摸头", "head-pat"),
            ("弹吉他", "guitar"),
            ("敲架子鼓", "drums"),
            ("石化", "petrify")
        })
        {
            var act = action;
            var btn = MakePillButton(LocalizationService.T(label));
            btn.Margin = new Thickness(0, 0, 6, 6);
            btn.Click += (_, _) => _onTriggerAction(act);
            actionWrap.Children.Add(btn);
        }

        rootStack.Children.Add(MakeCard(LocalizationService.T("形象与趣味动作"), new StackPanel
        {
            Spacing = 10,
            Children = { formGrid, actionWrap }
        }));

        // 2. Dual Mode & Desktop Behavior Card
        _followCursorCheck = MakeCheck(LocalizationService.T("持续跟随光标（点击穿透，自动隐藏 AI 气泡）"));
        _followCursorCheck.IsEnabled = _host.SupportsCursorFollow;
        _autoRoamCheck = MakeCheck(LocalizationService.T("自主桌面漫步"));
        _windowPerchCheck = MakeCheck(LocalizationService.T("活跃窗口边缘趴伏与探头"));
        _windowPerchCheck.IsEnabled = _host.SupportsWindowPerch;
        _edgeActionsCheck = MakeCheck(LocalizationService.T("屏幕边缘探头与打盹"));
        _stayOnTopCheck = MakeCheck(LocalizationService.T("始终置顶"));
        _hideCaptureCheck = MakeCheck(LocalizationService.T("截图与录屏时自动隐身"));
        _hideCaptureCheck.IsVisible = _host.SupportsHideFromCapture;
        _reducedMotionCheck = MakeCheck(LocalizationService.T("减少动态效果"));
        _startupAnimCheck = MakeCheck(LocalizationService.T("启动时播放猫眼登场动画"));
        _autoStartCheck = MakeCheck(LocalizationService.T("登录时自动启动"));

        _cursorToyCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = _host.SupportsCursorFollow,
            ItemsSource = new[]
            {
                LocalizationService.T("关闭逗宠挂件"),
                LocalizationService.T("小饼干挂件"),
                LocalizationService.T("激光红点挂件"),
                LocalizationService.T("小鱼干挂件")
            }
        };
        _cursorToyCombo.SelectionChanged += (_, _) => OnUiChanged();

        var modePanel = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                _followCursorCheck,
                MakeLabeledRow(LocalizationService.T("伴行逗宠挂件"), _cursorToyCombo),
                _autoRoamCheck,
                _windowPerchCheck,
                _edgeActionsCheck,
                _stayOnTopCheck,
                _hideCaptureCheck,
                _reducedMotionCheck,
                _startupAnimCheck,
                _autoStartCheck
            }
        };
        rootStack.Children.Add(MakeCard(LocalizationService.T("双模式与桌面互动"), modePanel));

        // 3. Pomodoro Focus Timer Card
        _pomoClockText = new TextBlock
        {
            Text = "25:00",
            FontSize = 30,
            FontWeight = FontWeight.Bold,
            Foreground = SolidColorBrush.Parse("#2E2824"),
            VerticalAlignment = VerticalAlignment.Center
        };
        _pomoStatusText = new TextBlock
        {
            Text = LocalizationService.T("专注待机"),
            FontSize = 12,
            Foreground = SolidColorBrush.Parse("#7B7068")
        };
        _pomoFocusInput = new NumericUpDown { Minimum = 1, Maximum = 120, Increment = 5, Value = 25, Width = 110 };
        _pomoBreakInput = new NumericUpDown { Minimum = 1, Maximum = 60, Increment = 1, Value = 5, Width = 110 };
        _pomoFocusInput.ValueChanged += (_, _) => OnPomodoroConfigChanged();
        _pomoBreakInput.ValueChanged += (_, _) => OnPomodoroConfigChanged();

        _pomoStartPauseBtn = MakePrimaryButton(LocalizationService.T("开始专注"));
        _pomoStartPauseBtn.Click += (_, _) => _pomodoro.ToggleQuick();
        var pomoBreakBtn = MakePillButton(LocalizationService.T("休息"));
        pomoBreakBtn.Click += (_, _) => _pomodoro.StartBreak();
        var pomoResetBtn = MakePillButton(LocalizationService.T("重置"));
        pomoResetBtn.Click += (_, _) => _pomodoro.Reset();
        var preset25 = MakePillButton("25 / 5");
        preset25.Click += (_, _) => { _pomoFocusInput.Value = 25; _pomoBreakInput.Value = 5; OnPomodoroConfigChanged(); };
        var preset50 = MakePillButton("50 / 10");
        preset50.Click += (_, _) => { _pomoFocusInput.Value = 50; _pomoBreakInput.Value = 10; OnPomodoroConfigChanged(); };

        rootStack.Children.Add(MakeCard(LocalizationService.T("专注番茄钟"), new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 14,
                    Children =
                    {
                        _pomoClockText,
                        new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _pomoStatusText } }
                    }
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children = { _pomoStartPauseBtn, pomoBreakBtn, pomoResetBtn, preset25, preset50 }
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    Children =
                    {
                        new TextBlock { Text = LocalizationService.T("专注(分)"), VerticalAlignment = VerticalAlignment.Center },
                        _pomoFocusInput,
                        new TextBlock { Text = LocalizationService.T("休息(分)"), VerticalAlignment = VerticalAlignment.Center },
                        _pomoBreakInput
                    }
                }
            }
        }));

        // 4. Audio & 39-Clip Pure Voice Pack Card
        _soundEnabledCheck = MakeCheck(LocalizationService.T("启用音效"));
        _voicePackCheck = MakeCheck(LocalizationService.T("启用原创 39 条纯语音包（关键事件发声，点击拖拽保留轻柔合成音效）"));
        _soundInteractCheck = MakeCheck(LocalizationService.T("互动反馈音效"));
        _soundAiCheck = MakeCheck(LocalizationService.T("AI 任务与番茄钟提醒"));
        _soundRestCheck = MakeCheck(LocalizationService.T("打盹与乐器音效"));
        _volumeSlider = new Slider { Minimum = 0, Maximum = 100, Value = 35 };
        _volumeLabel = new TextBlock { Text = "35%", Width = 42, VerticalAlignment = VerticalAlignment.Center };
        _volumeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                _volumeLabel.Text = $"{(int)Math.Round(_volumeSlider.Value)}%";
                OnUiChanged();
            }
        };

        _lastClipLabel = new TextBlock
        {
            Text = $"{LocalizationService.T("音频后端")}: {_sound.BackendName} · {_sound.Summary.TotalClipCount} WAV",
            FontSize = 11.5,
            Foreground = SolidColorBrush.Parse("#7B7068"),
            TextWrapping = TextWrapping.Wrap
        };
        var previewSoundBtn = MakePillButton(LocalizationService.T("试听当前音效 / 语音"));
        previewSoundBtn.Click += (_, _) =>
        {
            _sound.PlayPreview();
            _lastClipLabel.Text = $"{LocalizationService.T("已试听")}: {_sound.LastPlayedClipName ?? "-"} ({_sound.BackendName})";
        };

        var volRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_volumeLabel, Dock.Right);
        volRow.Children.Add(_volumeLabel);
        volRow.Children.Add(_volumeSlider);

        rootStack.Children.Add(MakeCard(LocalizationService.T("声音与 39 条语音包"), new StackPanel
        {
            Spacing = 7,
            Children =
            {
                _soundEnabledCheck,
                volRow,
                _voicePackCheck,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _soundInteractCheck, _soundAiCheck, _soundRestCheck } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { previewSoundBtn } },
                _lastClipLabel
            }
        }));

        // 5. AI Assistant Sync & Music Card
        _codexSyncCheck = MakeCheck(LocalizationService.T("自动同步 Codex / DSH 任务状态"));
        _agSyncCheck = MakeCheck(LocalizationService.T("显示 Antigravity 独立气泡"));
        _bubbleEnabledCheck = MakeCheck(LocalizationService.T("显示状态气泡（跟随光标模式自动隐藏）"));
        _musicSyncCheck = MakeCheck(LocalizationService.T("系统音乐联动"));
        _musicTrackText = new TextBlock
        {
            Text = LocalizationService.T("未检测到正在播放的音乐"),
            FontSize = 12,
            Foreground = SolidColorBrush.Parse("#7B7068"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var prevBtn = MakePillButton("⏮");
        prevBtn.Click += (_, _) => _host.SendMediaCommand(MediaCommand.Previous);
        var playBtn = MakePillButton("⏯");
        playBtn.Click += (_, _) => _host.SendMediaCommand(MediaCommand.PlayPause);
        var nextBtn = MakePillButton("⏭");
        nextBtn.Click += (_, _) => _host.SendMediaCommand(MediaCommand.Next);

        _tasksPanel = new StackPanel { Spacing = 4 };
        rootStack.Children.Add(MakeCard(LocalizationService.T("AI 助手联动与音乐"), new StackPanel
        {
            Spacing = 7,
            Children =
            {
                _codexSyncCheck,
                _agSyncCheck,
                _bubbleEnabledCheck,
                _musicSyncCheck,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { prevBtn, playBtn, nextBtn, _musicTrackText } },
                new Separator { Margin = new Thickness(0, 4) },
                _tasksPanel
            }
        }));

        // 6. Language & Beta Diagnostics Card
        var langOptions = new List<LanguageOption> { new("auto", LocalizationService.T("跟随系统语言")) };
        langOptions.AddRange(LocalizationService.InstalledLanguages);
        _languageCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = langOptions.Select(l => l.DisplayName).ToArray(),
            Tag = langOptions
        };
        _languageCombo.SelectionChanged += (_, _) => OnUiChanged();

        var copyDiagBtn = MakePrimaryButton(LocalizationService.T("复制诊断信息"));
        copyDiagBtn.Click += async (_, _) => await CopyDiagnosticsAsync();
        var issueBtn = MakePillButton(LocalizationService.T("提交公测反馈 (GitHub)"));
        issueBtn.Click += (_, _) => _host.OpenPathOrUrl(BetaIssueUrl);

        _diagStatusText = new TextBlock
        {
            Text = $"{_host.OsLabel} · {_host.DisplayServer} · Audio: {_sound.BackendName}",
            FontSize = 11.5,
            Foreground = SolidColorBrush.Parse("#7B7068"),
            TextWrapping = TextWrapping.Wrap
        };

        rootStack.Children.Add(MakeCard(LocalizationService.T("语言与三端公测诊断"), new StackPanel
        {
            Spacing = 9,
            Children =
            {
                MakeLabeledRow(LocalizationService.T("界面语言（重启生效）"), _languageCombo),
                _diagStatusText,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { copyDiagBtn, issueBtn } }
            }
        }));

        Content = new ScrollViewer { Content = rootStack };

        SyncFromSettings();
        UpdatePomodoroUi(_pomodoro.Current);
        _pomodoro.Changed += snap => Dispatcher.UIThread.Post(() => UpdatePomodoroUi(snap));
    }

    public void SyncFromSettings()
    {
        _syncing = true;
        try
        {
            _formCombo.SelectedIndex = !_settings.BeanCursorModeEnabled
                ? 2
                : (_settings.BeanModelStyle == BeanGuguModel.StyleParametric ? 1 : 0);
            _skinCombo.SelectedIndex = Math.Clamp(_settings.BeanSkin, 0, BeanGuguModel.SkinCount - 1);
            _sizeCombo.SelectedIndex = Math.Clamp(_settings.BeanSize, 0, 2);
            _accessoryCombo.SelectedIndex = Math.Clamp(_settings.BeanAccessory, 0, BeanGuguModel.AccessoryCount - 1);
            _cursorToyCombo.SelectedIndex = Math.Clamp(_settings.BeanCursorToy, 0, 3);

            _followCursorCheck.IsChecked = _settings.BeanFollowCursorEnabled && _host.SupportsCursorFollow;
            _autoRoamCheck.IsChecked = _settings.AutoRoam;
            _windowPerchCheck.IsChecked = _settings.WindowEdgePerchEnabled && _host.SupportsWindowPerch;
            _edgeActionsCheck.IsChecked = _settings.EdgeActionsEnabled;
            _stayOnTopCheck.IsChecked = _settings.StayOnTop;
            _hideCaptureCheck.IsChecked = _settings.BeanHideFromCapture;
            _reducedMotionCheck.IsChecked = _settings.ReducedMotion;
            _startupAnimCheck.IsChecked = _settings.StartupAnimationEnabled;
            _autoStartCheck.IsChecked = _host.GetAutoStartEnabled();

            _soundEnabledCheck.IsChecked = _settings.SoundEnabled;
            _voicePackCheck.IsChecked = _settings.VoicePackEnabled;
            _soundInteractCheck.IsChecked = _settings.SoundInteractionEnabled;
            _soundAiCheck.IsChecked = _settings.SoundAiAlertsEnabled;
            _soundRestCheck.IsChecked = _settings.SoundRestMusicEnabled;
            _volumeSlider.Value = Math.Clamp(_settings.BeanSoundVolume, 0, 100);
            _volumeLabel.Text = $"{_settings.BeanSoundVolume}%";

            _pomoFocusInput.Value = Math.Clamp(_settings.PomodoroFocusMinutes, 1, 120);
            _pomoBreakInput.Value = Math.Clamp(_settings.PomodoroBreakMinutes, 1, 60);

            _codexSyncCheck.IsChecked = _settings.CodexSyncEnabled;
            _agSyncCheck.IsChecked = _settings.AntigravitySyncEnabled;
            _bubbleEnabledCheck.IsChecked = _settings.ActivityBubbleEnabled;
            _musicSyncCheck.IsChecked = _settings.MusicSyncEnabled;

            if (_languageCombo.Tag is List<LanguageOption> langs)
            {
                int idx = langs.FindIndex(l => l.Code.Equals(_settings.Language, StringComparison.OrdinalIgnoreCase));
                _languageCombo.SelectedIndex = idx >= 0 ? idx : 0;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    public void UpdateActivityTasks(IReadOnlyList<CodexTaskSummary> tasks)
    {
        _tasksPanel.Children.Clear();
        if (tasks.Count == 0)
        {
            _tasksPanel.Children.Add(new TextBlock
            {
                Text = LocalizationService.T("AI 助手已待命"),
                FontSize = 12,
                Foreground = SolidColorBrush.Parse("#8C8279")
            });
            return;
        }
        foreach (var t in tasks.Take(6))
        {
            _tasksPanel.Children.Add(new TextBlock
            {
                Text = $"[{t.SourceLabel} · {t.StatusLabel}] {t.Title}",
                FontSize = 12,
                Foreground = SolidColorBrush.Parse("#3D352E"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
    }

    public void UpdateMusic(MusicSessionSnapshot snap)
    {
        _musicTrackText.Text = snap.IsAvailable && !string.IsNullOrWhiteSpace(snap.Title)
            ? $"{(snap.IsPlaying ? "▶ " : "⏸ ")}{snap.Title} — {snap.Artist} ({snap.SourceApp})"
            : LocalizationService.T("未检测到正在播放的音乐");
    }

    private void UpdatePomodoroUi(PomodoroSnapshot snap)
    {
        _pomoClockText.Text = snap.RemainingText;
        _pomoStatusText.Text = snap.Phase switch
        {
            PomodoroPhase.Focus => snap.IsPaused ? LocalizationService.T("专注已暂停") : $"{LocalizationService.T("专注中")} · #{snap.CompletedSessions + 1}",
            PomodoroPhase.Break => snap.IsPaused ? LocalizationService.T("休息已暂停") : LocalizationService.T("休息放松中"),
            _ => $"{LocalizationService.T("专注待机")} · {LocalizationService.T("已完成")} {snap.CompletedSessions}"
        };
        _pomoStartPauseBtn.Content = !snap.IsActive
            ? LocalizationService.T("开始专注")
            : snap.IsPaused ? LocalizationService.T("继续") : LocalizationService.T("暂停");
    }

    private void OnPomodoroConfigChanged()
    {
        if (_syncing) return;
        int focus = Math.Clamp((int)(_pomoFocusInput.Value ?? 25), 1, 120);
        int brk = Math.Clamp((int)(_pomoBreakInput.Value ?? 5), 1, 60);
        _settings.PomodoroFocusMinutes = focus;
        _settings.PomodoroBreakMinutes = brk;
        _pomodoro.Configure(focus, brk);
        _onSettingsChanged();
    }

    private void OnUiChanged()
    {
        if (_syncing) return;

        int form = _formCombo.SelectedIndex;
        if (form == 2)
        {
            _settings.BeanCursorModeEnabled = false;
        }
        else
        {
            _settings.BeanCursorModeEnabled = true;
            _settings.BeanModelStyle = form == 1 ? BeanGuguModel.StyleParametric : BeanGuguModel.StyleClay;
        }

        _settings.BeanSkin = Math.Max(0, _skinCombo.SelectedIndex);
        _settings.BeanSize = Math.Max(0, _sizeCombo.SelectedIndex);
        _settings.BeanAccessory = Math.Max(0, _accessoryCombo.SelectedIndex);
        _settings.BeanCursorToy = Math.Max(0, _cursorToyCombo.SelectedIndex);

        _settings.BeanFollowCursorEnabled = _followCursorCheck.IsChecked == true;
        _settings.AutoRoam = _autoRoamCheck.IsChecked == true;
        _settings.WindowEdgePerchEnabled = _windowPerchCheck.IsChecked == true;
        _settings.EdgeActionsEnabled = _edgeActionsCheck.IsChecked == true;
        _settings.StayOnTop = _stayOnTopCheck.IsChecked == true;
        _settings.BeanHideFromCapture = _hideCaptureCheck.IsChecked == true;
        _settings.ReducedMotion = _reducedMotionCheck.IsChecked == true;
        _settings.StartupAnimationEnabled = _startupAnimCheck.IsChecked == true;
        _host.SetAutoStartEnabled(_autoStartCheck.IsChecked == true);

        _settings.SoundEnabled = _soundEnabledCheck.IsChecked == true;
        _settings.VoicePackEnabled = _voicePackCheck.IsChecked == true;
        _settings.SoundInteractionEnabled = _soundInteractCheck.IsChecked == true;
        _settings.SoundAiAlertsEnabled = _soundAiCheck.IsChecked == true;
        _settings.SoundRestMusicEnabled = _soundRestCheck.IsChecked == true;
        _settings.BeanSoundVolume = (int)Math.Round(_volumeSlider.Value);

        _settings.CodexSyncEnabled = _codexSyncCheck.IsChecked == true;
        _settings.AntigravitySyncEnabled = _agSyncCheck.IsChecked == true;
        _settings.ActivityBubbleEnabled = _bubbleEnabledCheck.IsChecked == true;
        _settings.MusicSyncEnabled = _musicSyncCheck.IsChecked == true;

        if (_languageCombo.Tag is List<LanguageOption> langs &&
            _languageCombo.SelectedIndex >= 0 && _languageCombo.SelectedIndex < langs.Count)
        {
            _settings.Language = langs[_languageCombo.SelectedIndex].Code;
        }

        _onSettingsChanged();
    }

    private async Task CopyDiagnosticsAsync()
    {
        try
        {
            var report = _buildDiagnosticReport();
            var clip = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clip is not null)
                await clip.SetTextAsync(report);
            _diagStatusText.Text = LocalizationService.T("已复制脱敏诊断报告到剪贴板，可直接粘贴到 GitHub Issue！");
        }
        catch (Exception ex)
        {
            _diagStatusText.Text = $"Copy failed: {ex.Message}";
        }
    }

    private Control BuildHeader() => new Border
    {
        Background = SolidColorBrush.Parse("#FFFDF9"),
        BorderBrush = SolidColorBrush.Parse("#EAE0D3"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(14, 12),
        Child = new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock
                {
                    Text = "GuguPet · Desktop Companion",
                    FontSize = 18,
                    FontWeight = FontWeight.Bold,
                    Foreground = SolidColorBrush.Parse("#2F2823")
                },
                new TextBlock
                {
                    Text = $"{_host.OsLabel} · {_host.DisplayServer} · Avalonia + SkiaSharp",
                    FontSize = 12,
                    Foreground = SolidColorBrush.Parse("#83776C")
                }
            }
        }
    };

    private Control BuildPlatformNoticeBanner()
    {
        var stack = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = _host.PlatformLimitationNotice ?? "",
                    FontSize = 12,
                    Foreground = SolidColorBrush.Parse("#6F4718"),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };

        if (OperatingSystem.IsMacOS() && !_host.HasAccessibilityPermission)
        {
            var openSysBtn = MakePillButton(LocalizationService.T("打开 macOS 辅助功能设置"));
            openSysBtn.Click += (_, _) => _host.OpenAccessibilitySettings();
            stack.Children.Add(openSysBtn);
        }

        return new Border
        {
            Background = SolidColorBrush.Parse("#FFF4E0"),
            BorderBrush = SolidColorBrush.Parse("#ECC27C"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10),
            Child = stack
        };
    }

    private CheckBox MakeCheck(string label)
    {
        var cb = new CheckBox { Content = label };
        cb.IsCheckedChanged += (_, _) => OnUiChanged();
        return cb;
    }

    private static Control MakeCard(string title, Control body) => new Border
    {
        Background = Brushes.White,
        BorderBrush = SolidColorBrush.Parse("#EAE1D5"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(14),
        Child = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    FontSize = 14,
                    FontWeight = FontWeight.Bold,
                    Foreground = SolidColorBrush.Parse("#3A312A")
                },
                body
            }
        }
    };

    private static Grid MakeTwoColGrid(params (string Label, Control Input)[] items)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,12,*")
        };
        int rows = (items.Length + 1) / 2;
        for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (int i = 0; i < items.Length; i++)
        {
            int r = i / 2;
            int c = (i % 2) * 2;
            var cell = new StackPanel
            {
                Spacing = 4,
                Margin = new Thickness(0, 0, 0, 8),
                Children =
                {
                    new TextBlock { Text = items[i].Label, FontSize = 11.5, Foreground = SolidColorBrush.Parse("#746A61") },
                    items[i].Input
                }
            };
            Grid.SetRow(cell, r);
            Grid.SetColumn(cell, c);
            grid.Children.Add(cell);
        }
        return grid;
    }

    private static Control MakeLabeledRow(string label, Control input) => new StackPanel
    {
        Spacing = 4,
        Margin = new Thickness(0, 2, 0, 4),
        Children =
        {
            new TextBlock { Text = label, FontSize = 11.5, Foreground = SolidColorBrush.Parse("#746A61") },
            input
        }
    };

    private static Button MakePillButton(string text) => new()
    {
        Content = text,
        Background = SolidColorBrush.Parse("#F4ECE0"),
        Foreground = SolidColorBrush.Parse("#3A312A"),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(11, 5),
        FontSize = 12
    };

    private static Button MakePrimaryButton(string text) => new()
    {
        Content = text,
        Background = SolidColorBrush.Parse("#E89232"),
        Foreground = Brushes.White,
        FontWeight = FontWeight.SemiBold,
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(14, 6),
        FontSize = 12.5
    };
}
