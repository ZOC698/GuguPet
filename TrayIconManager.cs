using System.Drawing;
using System.Windows.Forms;

namespace GuguPet;

public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _beanModeItem;
    private readonly ToolStripMenuItem _beanPauseItem;
    private readonly ToolStripMenuItem _roamItem;
    private readonly ToolStripMenuItem _startupItem;
    private bool _suppressEvents;

    public TrayIconManager(
        Action openControls,
        Action feedCookie,
        Action<bool> setBeanCursorMode,
        Action<bool> setBeanPaused,
        Action<bool> setRoaming,
        Action<bool> setStartup,
        Action exit,
        bool beanCursorMode,
        bool roaming,
        bool startup)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(LocalizationService.T("打开控制台 (Alt+P)"), null, (_, _) => openControls());
        menu.Items.Add(new ToolStripSeparator());

        _beanModeItem = new ToolStripMenuItem(LocalizationService.T("3D 豆豆眼光标模式"))
        {
            Checked = beanCursorMode,
            CheckOnClick = true
        };
        _beanPauseItem = new ToolStripMenuItem(LocalizationService.T("暂停 3D 光标伴行"))
        {
            Checked = false,
            CheckOnClick = true,
            Enabled = beanCursorMode
        };
        _beanModeItem.CheckedChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _beanPauseItem.Enabled = _beanModeItem.Checked;
            setBeanCursorMode(_beanModeItem.Checked);
        };
        menu.Items.Add(_beanModeItem);
        _beanPauseItem.CheckedChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            setBeanPaused(_beanPauseItem.Checked);
        };
        menu.Items.Add(_beanPauseItem);

        menu.Items.Add(new ToolStripSeparator());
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

    public void SetBeanCursorMode(bool value)
    {
        _suppressEvents = true;
        if (_beanModeItem.Checked != value) _beanModeItem.Checked = value;
        _beanPauseItem.Enabled = value;
        if (!value) _beanPauseItem.Checked = false;
        _suppressEvents = false;
    }

    public void SetBeanPaused(bool value)
    {
        _suppressEvents = true;
        if (_beanPauseItem.Checked != value) _beanPauseItem.Checked = value;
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
