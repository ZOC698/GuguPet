using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using GuguPet.Rendering;
using SkiaSharp;

namespace GuguPet.Desktop.Views;

/// <summary>
/// Cross-platform 4.8-second peephole entrance animation rendering the embedded
/// startup-peephole.png spritesheet cleanly on Windows, macOS, and Linux.
/// Press Esc or click to skip immediately.
/// </summary>
internal sealed class StartupPeepholeWindow : Window
{
    private const int CanvasSide = 320;
    private readonly Image _image;
    private readonly WriteableBitmap _bitmap;
    private readonly SKBitmap _sheet;
    private readonly DispatcherTimer _timer;
    private readonly Action _onFinished;
    private readonly DateTimeOffset _startUtc;
    private bool _finished;

    public StartupPeepholeWindow(Action onFinished)
    {
        _onFinished = onFinished;
        _startUtc = DateTimeOffset.UtcNow;

        Title = "GuguPet";
        Width = CanvasSide;
        Height = CanvasSide;
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _sheet = ClassicSpriteRenderer.LoadEmbeddedBitmap("GuguPet.Assets.startup-peephole.png");
        _bitmap = new WriteableBitmap(
            new PixelSize(CanvasSide, CanvasSide),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);

        _image = new Image
        {
            Source = _bitmap,
            Width = CanvasSide,
            Height = CanvasSide,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        Content = _image;

        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Space or Key.Enter)
                Finish();
        };
        PointerPressed += (_, _) => Finish();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => RenderFrame();
        Opened += (_, _) =>
        {
            RenderFrame();
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _sheet.Dispose();
            _bitmap.Dispose();
        };
    }

    private void RenderFrame()
    {
        if (_finished) return;
        double elapsed = (DateTimeOffset.UtcNow - _startUtc).TotalSeconds;
        const double duration = 4.6;
        if (elapsed >= duration)
        {
            Finish();
            return;
        }

        // startup-peephole.png is a 4x4 grid of square peephole animation frames
        const int cols = 4;
        const int rows = 4;
        int totalFrames = cols * rows;
        int frameIdx = Math.Clamp((int)(elapsed / duration * totalFrames), 0, totalFrames - 1);
        int cellW = _sheet.Width / cols;
        int cellH = _sheet.Height / rows;
        int col = frameIdx % cols;
        int row = frameIdx / cols;

        double fade = elapsed < 0.25 ? elapsed / 0.25 : elapsed > duration - 0.35 ? (duration - elapsed) / 0.35 : 1.0;
        byte alpha = (byte)Math.Clamp((int)Math.Round(fade * 255), 0, 255);

        using (var fb = _bitmap.Lock())
        {
            var info = new SKImageInfo(CanvasSide, CanvasSide, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, fb.Address, fb.RowBytes);
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            float pad = 12f;
            var dst = SKRect.Create(pad, pad, CanvasSide - pad * 2, CanvasSide - pad * 2);
            using var clip = new SKPath();
            clip.AddOval(dst);
            canvas.Save();
            canvas.ClipPath(clip, antialias: true);

            var src = SKRect.Create(col * cellW, row * cellH, cellW, cellH);
            using var paint = new SKPaint
            {
                IsAntialias = true,
                FilterQuality = SKFilterQuality.High,
                Color = new SKColor(255, 255, 255, alpha)
            };
            canvas.DrawBitmap(_sheet, src, dst, paint);
            canvas.Restore();

            using var rim = new SKPaint
            {
                Color = new SKColor(42, 38, 46, alpha),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 6f
            };
            canvas.DrawOval(dst, rim);
            canvas.Flush();
        }

        _image.InvalidateVisual();
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        _timer.Stop();
        Close();
        _onFinished();
    }
}
