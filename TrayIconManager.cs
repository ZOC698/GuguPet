using System.Drawing;
using System.Windows.Forms;

namespace GuguPet;

public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _beanModeItem;
    private readonly ToolStripMenuItem _followCursorItem;
    private readonly ToolStripMenuItem _pomodoroItem;
    private readonly ToolStripMenuItem _roamItem;
    private readonly ToolStripMenuItem _startupItem;
    private bool _suppressEvents;

    public TrayIconManager(
        Action openControls,
        Action feedCookie,
        Action togglePomodoro,
        Action<bool> setBeanCursorMode,
        Action<bool> setFollowCursor,
        Action<bool> setRoaming,
        Action<bool> setStartup,
        Action exit,
        bool beanCursorMode,
        bool followCursor,
        bool roaming,
        bool startup)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(LocalizationService.T("打开控制台 (Alt+P)"), null, (_, _) => openControls());
        menu.Items.Add(new ToolStripSeparator());

        _beanModeItem = new ToolStripMenuItem(LocalizationService.T("启用 3D 桌宠"))
        {
            Checked = beanCursorMode,
            CheckOnClick = true
        };
        _followCursorItem = new ToolStripMenuItem(LocalizationService.T("持续跟随光标（点击穿透）"))
        {
            Checked = followCursor,
            CheckOnClick = true,
            Enabled = beanCursorMode
        };
        _beanModeItem.CheckedChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _followCursorItem.Enabled = _beanModeItem.Checked;
            setBeanCursorMode(_beanModeItem.Checked);
        };
        menu.Items.Add(_beanModeItem);
        _followCursorItem.CheckedChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            setFollowCursor(_followCursorItem.Checked);
        };
        menu.Items.Add(_followCursorItem);

        menu.Items.Add(new ToolStripSeparator());
        _pomodoroItem = new ToolStripMenuItem(LocalizationService.T("开始 / 暂停番茄钟"));
        _pomodoroItem.Click += (_, _) => togglePomodoro();
        menu.Items.Add(_pomodoroItem);
        menu.Items.Add(LocalizationService.T("投喂饼干"), null, (_, _) => feedCookie());
        _roamItem = new ToolStripMenuItem(LocalizationService.T("桌面随机走动")) { Checked = roaming, CheckOnClick = true };
        _roamItem.CheckedChanged += (_, _) =>
        {
            if (!_suppressEvents) setRoaming(_roamItem.Checked);
        };
        menu.Items.Add(_roamItem);
        _startupItem = new ToolStripMenuItem(LocalizationService.T("开机自动启动")) { Checked = startup, CheckOnClick = true };
        _startupItem.CheckedChanged += (_, _) =>
        {
            if (!_suppressEvents) setStartup(_startupItem.Checked);
        };
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(LocalizationService.T("退出咕嘎"), null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application,
            Text = LocalizationService.T("咕嘎桌宠"),
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.DoubleClick += (_, _) => openControls();
    }

    public void UpdatePomodoroStatus(PomodoroSnapshot snap)
    {
        if (!snap.IsActive)
        {
            _pomodoroItem.Text = LocalizationService.T("开始 / 暂停番茄钟");
            SetTooltip(LocalizationService.T("咕嘎桌宠"));
            return;
        }
        var phase = snap.Phase == PomodoroPhase.Break
            ? LocalizationService.T("休息中")
            : snap.IsPaused
                ? LocalizationService.T("已暂停")
                : LocalizationService.T("专注中");
        _pomodoroItem.Text = LocalizationService.F("番茄钟 {0}（{1}）", snap.RemainingText, phase);
        SetTooltip(LocalizationService.F("咕嘎桌宠 · {0} {1}", phase, snap.RemainingText));
    }

    private void SetTooltip(string text)
    {
        // WinForms NotifyIcon.Text enforces a strict 63-character maximum.
        _icon.Text = text.Length <= 63 ? text : text[..63];
    }

    public void SetBeanCursorMode(bool value)
    {
        _suppressEvents = true;
        if (_beanModeItem.Checked != value) _beanModeItem.Checked = value;
        _followCursorItem.Enabled = value;
        _suppressEvents = false;
    }

    public void SetFollowCursor(bool value)
    {
        _suppressEvents = true;
        if (_followCursorItem.Checked != value) _followCursorItem.Checked = value;
        _suppressEvents = false;
    }

    public void SetRoaming(bool value)
    {
        _suppressEvents = true;
        if (_roamItem.Checked != value) _roamItem.Checked = value;
        _suppressEvents = false;
    }

    public void SetStartup(bool value)
    {
        _suppressEvents = true;
        if (_startupItem.Checked != value) _startupItem.Checked = value;
        _suppressEvents = false;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
