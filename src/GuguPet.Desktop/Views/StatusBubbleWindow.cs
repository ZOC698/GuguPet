using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GuguPet.Desktop.Views;

/// <summary>
/// Floating translucent pill bubble showing public AI assistant status
/// (Codex / DSH / Antigravity). Automatically hidden during Follow-Cursor mode.
/// </summary>
internal sealed class StatusBubbleWindow : Window
{
    private readonly string _source;
    private readonly Action<string> _onActivated;
    private readonly Border _card;
    private readonly Border _badge;
    private readonly TextBlock _badgeText;
    private readonly TextBlock _stateText;
    private readonly TextBlock _bodyText;
    private readonly DispatcherTimer _hideTimer;

    public string Source => _source;
    public bool HasActiveMessage { get; private set; }
    public bool IsClosed { get; private set; }

    public StatusBubbleWindow(string source, Action<string> onActivated)
    {
        _source = source;
        _onActivated = onActivated;

        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = false;

        var (accentHex, label) = source.ToLowerInvariant() switch
        {
            "dsh" => ("#E69128", "DSH"),
            "antigravity" => ("#8C5CE6", "AG"),
            _ => ("#22A89A", "Codex")
        };
        var accent = SolidColorBrush.Parse(accentHex);

        _badgeText = new TextBlock
        {
            Text = label,
            Foreground = Brushes.White,
            FontWeight = FontWeight.Bold,
            FontSize = 11
        };
        _badge = new Border
        {
            Background = accent,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2),
            Child = _badgeText
        };

        _stateText = new TextBlock
        {
            Text = "",
            Foreground = SolidColorBrush.Parse("#5E5650"),
            FontWeight = FontWeight.SemiBold,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        };

        var closeBtn = new Button
        {
            Content = "×",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = SolidColorBrush.Parse("#8A817A"),
            Padding = new Thickness(4, 0),
            FontSize = 14,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        closeBtn.Click += (_, _) => Dismiss();

        var header = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(closeBtn, Dock.Right);
        header.Children.Add(closeBtn);
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { _badge, _stateText }
        });

        _bodyText = new TextBlock
        {
            Text = "",
            Foreground = SolidColorBrush.Parse("#2F2A26"),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 248,
            Margin = new Thickness(0, 5, 0, 0)
        };

        _card = new Border
        {
            Background = SolidColorBrush.Parse("#F5FFFDF9"),
            BorderBrush = accent,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(11, 8),
            Margin = new Thickness(6),
            Cursor = new Cursor(StandardCursorType.Hand),
            BoxShadow = new BoxShadows(new BoxShadow
            {
                Blur = 14,
                OffsetY = 4,
                Color = Color.Parse("#26000000")
            }),
            Child = new StackPanel
            {
                Children = { header, _bodyText }
            }
        };

        _card.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                _onActivated(_source);
        };

        Content = _card;

        _hideTimer = new DispatcherTimer();
        _hideTimer.Tick += (_, _) => Dismiss();
        Closed += (_, _) =>
        {
            IsClosed = true;
            _hideTimer.Stop();
        };
    }

    public void ShowMessage(string stateLabel, string message, double displaySeconds, bool persistent)
    {
        if (IsClosed) return;
        if (string.IsNullOrWhiteSpace(message))
        {
            Dismiss();
            return;
        }

        _stateText.Text = stateLabel;
        _bodyText.Text = message;
        HasActiveMessage = true;

        _hideTimer.Stop();
        if (!persistent)
        {
            _hideTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(displaySeconds, 2.5, 30.0));
            _hideTimer.Start();
        }
    }

    public void Dismiss()
    {
        _hideTimer.Stop();
        HasActiveMessage = false;
        if (IsVisible) Hide();
    }
}
