using GuguPet.CursorPet;
using SkiaSharp;

namespace GuguPet.Rendering;

/// <summary>
/// Generates a cross-platform visual QA contact sheet PNG showing all 3 models,
/// skins, dynamic facial expressions, seasonal accessories, FX, and Pomodoro pill.
/// Executed locally and on real macOS / Linux GitHub Actions CI runners via --render-qa.
/// </summary>
public static class RenderQaGenerator
{
    public sealed record QaReport(string OutputPath, int Width, int Height, int NonEmptyTiles, int TotalTiles);

    public static QaReport GenerateContactSheet(string outputPath)
    {
        const int cols = 4;
        const int rows = 4;
        const int tileW = 260;
        const int tileH = 260;
        const int pad = 16;
        const int headerH = 54;
        int imgW = pad + cols * (tileW + pad);
        int imgH = headerH + pad + rows * (tileH + pad);

        using var clay = new ClayGuguModel();
        using var bean = new BeanGuguModel(2);
        using var sprites = new ClassicSpriteRenderer();

        var tiles = new (string Label, Action<SKCanvas, SKBitmap, int> Render)[]
        {
            ("Clay 3D · Classic", (c, bmp, s) => Render3D(clay, bmp, c, s, BeanGuguModel.SkinClassic, BasePose(0.22), 1.0)),
            ("Clay 3D · Laugh + Scarf", (c, bmp, s) => { var p = BasePose(0.15); p.Laugh = 1; p.Accessory = 1; p.HeartsAlpha = 1; p.Phase = 0.35; Render3D(clay, bmp, c, s, BeanGuguModel.SkinClassic, p, 1.2); }),
            ("Clay 3D · Squeeze >< + Santa", (c, bmp, s) => { var p = BasePose(-0.18); p.Squeeze = 1; p.Blush = 0.85; p.Accessory = 2; Render3D(clay, bmp, c, s, BeanGuguModel.SkinSakura, p, 2.0); }),
            ("Clay 3D · Pout + Anger", (c, bmp, s) => { var p = BasePose(0.10); p.Pout = 1; p.AngerAlpha = 1; p.Phase = 0.4; Render3D(clay, bmp, c, s, BeanGuguModel.SkinGlacier, p, 1.5); }),

            ("Clay 3D · Whimper + Tears", (c, bmp, s) => { var p = BasePose(-0.12); p.Whimper = 1; p.TearAlpha = 1; p.Phase = 0.3; Render3D(clay, bmp, c, s, BeanGuguModel.SkinMoonlight, p, 1.8); }),
            ("Clay 3D · Starry + Fireworks", (c, bmp, s) => { var p = BasePose(0.08); p.Starry = 1; p.FireworksAlpha = 1; p.ConfettiAlpha = 1; p.PomodoroBadgeText = "24:59"; Render3D(clay, bmp, c, s, BeanGuguModel.SkinClassic, p, 1.4); }),
            ("Clay 3D · Dizzy + Stars", (c, bmp, s) => { var p = BasePose(0.28); p.Dizzy = 1; p.StarsAlpha = 1; p.MouthOpen = 0.7; p.Phase = 0.5; Render3D(clay, bmp, c, s, BeanGuguModel.SkinClassic, p, 2.2); }),
            ("Clay 3D · Sleep + Dream", (c, bmp, s) => { var p = BasePose(-0.2); p.EyeOpen = 0; p.SnoozeAlpha = 1; p.DreamBubbleAlpha = 1; p.DreamIcon = 0; p.Accessory = 3; Render3D(clay, bmp, c, s, BeanGuguModel.SkinClassic, p, 1.6); }),

            ("Clay 3D · Cookie + GUGA!", (c, bmp, s) => { var p = BasePose(0.15); p.CookieAmount = 1; p.MouthOpen = 0.8; p.CallAlpha = 1; p.Phase = 0.2; Render3D(clay, bmp, c, s, BeanGuguModel.SkinClassic, p, 1.0); }),
            ("Bean 3D · Classic + Guitar", (c, bmp, s) => { var p = BasePose(0.16); p.Happy = 1; p.GuitarAlpha = 1; p.MusicNotesAlpha = 1; p.MusicBeat = 1.2; Render3D(bean, bmp, c, s, BeanGuguModel.SkinClassic, p, 1.3); }),
            ("Bean 3D · Sakura + Drums", (c, bmp, s) => { var p = BasePose(-0.14); p.Laugh = 1; p.DrumsAlpha = 1; p.HeadphonesAlpha = 1; p.MusicBeat = 2.1; Render3D(bean, bmp, c, s, BeanGuguModel.SkinSakura, p, 1.9); }),
            ("Bean 3D · Glacier + Petrify", (c, bmp, s) => { var p = BasePose(0.20); p.Deadpan = 1; p.PetrifyAmount = 0.85; p.SmokeAlpha = 0.9; Render3D(bean, bmp, c, s, BeanGuguModel.SkinGlacier, p, 1.5); }),

            ("2D Classic · Idle", (c, _, s) => Render2D(sprites, c, s, new SpriteFrame(0, 0, 120, SpriteSheetKind.Main))),
            ("2D Classic · Guitar", (c, _, s) => Render2D(sprites, c, s, new SpriteFrame(0, 3, 120, SpriteSheetKind.IdleActions))),
            ("2D Classic · Thinking Star", (c, _, s) => Render2D(sprites, c, s, new SpriteFrame(5, 2, 120, SpriteSheetKind.IdleActions))),
            ("2D Classic · Sleep Side", (c, _, s) => Render2D(sprites, c, s, new SpriteFrame(2, 4, 120, SpriteSheetKind.IdleActions)))
        };

        using var sheet = new SKBitmap(new SKImageInfo(imgW, imgH, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(246, 243, 236, 255));

        using var titlePaint = new SKPaint
        {
            Color = new SKColor(38, 34, 42),
            IsAntialias = true,
            TextSize = 22f,
            Typeface = SKTypeface.FromFamilyName(null, SKFontStyle.Bold) ?? SKTypeface.Default
        };
        canvas.DrawText($"GuguPet Cross-Platform SkiaSharp Render QA ({OperatingSystem.IsWindows() switch { true => "Windows", _ => OperatingSystem.IsMacOS() ? "macOS" : "Linux" }})", pad, 36, titlePaint);

        using var cardBg = new SKPaint { Color = new SKColor(255, 255, 255), IsAntialias = true };
        using var cardRim = new SKPaint { Color = new SKColor(222, 215, 204), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
        using var lblPaint = new SKPaint
        {
            Color = new SKColor(68, 62, 74),
            IsAntialias = true,
            TextSize = 13f,
            TextAlign = SKTextAlign.Center,
            Typeface = SKTypeface.FromFamilyName(null, SKFontStyle.Bold) ?? SKTypeface.Default
        };

        int nonEmpty = 0;
        for (int i = 0; i < tiles.Length; i++)
        {
            int col = i % cols;
            int row = i / cols;
            float x = pad + col * (tileW + pad);
            float y = headerH + pad + row * (tileH + pad);
            var card = SKRect.Create(x, y, tileW, tileH);
            canvas.DrawRoundRect(card, 14f, 14f, cardBg);
            canvas.DrawRoundRect(card, 14f, 14f, cardRim);

            const int renderSide = 220;
            using var tileBmp = new SKBitmap(new SKImageInfo(renderSide, renderSide, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var tileCanvas = new SKCanvas(tileBmp);
            tileCanvas.Clear(SKColors.Transparent);
            tiles[i].Render(tileCanvas, tileBmp, renderSide);
            tileCanvas.Flush();

            if (CountOpaquePixels(tileBmp) > 400) nonEmpty++;

            canvas.DrawBitmap(tileBmp, x + (tileW - renderSide) * 0.5f, y + 8f);
            canvas.DrawText(tiles[i].Label, x + tileW * 0.5f, y + tileH - 12f, lblPaint);
        }

        canvas.Flush();
        var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var image = SKImage.FromBitmap(sheet);
        using var data = image.Encode(SKEncodedImageFormat.Png, 95);
        using var fs = File.Open(outputPath, FileMode.Create, FileAccess.Write);
        data.SaveTo(fs);

        return new QaReport(Path.GetFullPath(outputPath), imgW, imgH, nonEmpty, tiles.Length);
    }

    private static BeanPosture BasePose(double yaw)
    {
        var p = BeanPosture.Standing(yaw);
        p.FlipperRaiseL = 0.24;
        p.FlipperRaiseR = 0.24;
        return p;
    }

    private static void Render3D(IBeanRenderer renderer, SKBitmap bmp, SKCanvas canvas, int side, int skin, BeanPosture pose, double clock)
    {
        float unit = side / 128f;
        float drawX = side * 0.5f;
        float drawY = side * 0.78f;
        renderer.DrawDirect(bmp.GetPixels(), side, canvas, drawX, drawY, unit, skin, pose, clock);
    }

    private static void Render2D(ClassicSpriteRenderer sprites, SKCanvas canvas, int side, SpriteFrame frame)
    {
        float h = side * 0.84f;
        float w = h * (AnimationCatalog.CellWidth / (float)AnimationCatalog.CellHeight);
        var dst = SKRect.Create((side - w) * 0.5f, (side - h) * 0.5f, w, h);
        sprites.DrawFrame(canvas, frame, dst);
    }

    private static unsafe int CountOpaquePixels(SKBitmap bmp)
    {
        int* px = (int*)bmp.GetPixels();
        int total = bmp.Width * bmp.Height;
        int count = 0;
        for (int i = 0; i < total; i += 4)
        {
            if (((px[i] >> 24) & 255) > 20) count++;
        }
        return count * 4;
    }
}
