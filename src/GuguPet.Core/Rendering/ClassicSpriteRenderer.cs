using System.Reflection;
using SkiaSharp;

namespace GuguPet.Rendering;

/// <summary>
/// Cross-platform SkiaSharp renderer for Classic 2D Gugu spritesheets
/// (Assets/spritesheet.png &amp; Assets/idle-actions.png) and startup peephole artwork.
/// </summary>
public sealed class ClassicSpriteRenderer : IDisposable
{
    private readonly SKBitmap _mainSheet;
    private readonly SKBitmap _idleSheet;
    private bool _disposed;

    public ClassicSpriteRenderer()
    {
        _mainSheet = LoadEmbeddedBitmap("GuguPet.Assets.spritesheet.png");
        _idleSheet = LoadEmbeddedBitmap("GuguPet.Assets.idle-actions.png");
    }

    public static SKBitmap LoadEmbeddedBitmap(string resourceName)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded asset: {resourceName}");
        var bmp = SKBitmap.Decode(stream);
        return bmp ?? throw new InvalidDataException($"Failed to decode embedded asset: {resourceName}");
    }

    public void DrawFrame(SKCanvas canvas, SpriteFrame frame, SKRect destination, byte alpha = 255)
    {
        if (_disposed) return;
        var sheet = frame.Sheet == SpriteSheetKind.IdleActions ? _idleSheet : _mainSheet;
        var src = SKRect.Create(
            frame.Column * AnimationCatalog.CellWidth,
            frame.Row * AnimationCatalog.CellHeight,
            AnimationCatalog.CellWidth,
            AnimationCatalog.CellHeight);

        using var paint = new SKPaint
        {
            IsAntialias = true,
            FilterQuality = SKFilterQuality.High,
            Color = new SKColor(255, 255, 255, alpha)
        };
        canvas.DrawBitmap(sheet, src, destination, paint);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _mainSheet.Dispose();
        _idleSheet.Dispose();
    }
}
