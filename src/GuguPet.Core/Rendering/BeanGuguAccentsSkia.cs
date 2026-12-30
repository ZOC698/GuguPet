using SkiaSharp;

namespace GuguPet.CursorPet;

/// <summary>
/// Cross-platform SkiaSharp port of all 2D comic accents, Tier-2 3D FX,
/// seasonal accessories, dream bubbles, and Pomodoro pill badge.
/// </summary>
internal static class BeanGuguAccentDrawer
{
    private static readonly SKTypeface SansBold = LoadTypeface("Arial", "Helvetica Neue", "DejaVu Sans", "Liberation Sans");
    private static readonly SKTypeface MonoBold = LoadTypeface("Consolas", "Menlo", "DejaVu Sans Mono", "Liberation Mono");

    private static SKTypeface LoadTypeface(params string[] families)
    {
        foreach (var fam in families)
        {
            var tf = SKTypeface.FromFamilyName(fam, SKFontStyle.Bold);
            if (tf is not null && !string.Equals(tf.FamilyName, SKTypeface.Default.FamilyName, StringComparison.OrdinalIgnoreCase))
                return tf;
            tf?.Dispose();
        }
        return SKTypeface.FromFamilyName(null, SKFontStyle.Bold) ?? SKTypeface.Default;
    }

    private static SKColor Argb(int a, int r, int g, int b) =>
        new((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255), (byte)Math.Clamp(a, 0, 255));

    private static SKColor FadeColor(SKColor c, double alpha)
    {
        byte a = (byte)Math.Clamp((int)Math.Round(BeanEase.Clamp01(alpha) * c.Alpha), 0, 255);
        return c.WithAlpha(a);
    }

    private static SKPaint Fill(SKColor c) => new() { Color = c, IsAntialias = true, Style = SKPaintStyle.Fill };

    private static SKPaint Stroke(SKColor c, float w, SKStrokeCap cap = SKStrokeCap.Butt, SKStrokeJoin join = SKStrokeJoin.Miter) => new()
    {
        Color = c,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = w,
        StrokeCap = cap,
        StrokeJoin = join
    };

    private static void DrawCenteredText(SKCanvas canvas, string text, SKRect rect, SKTypeface tf, float textSize, SKColor color)
    {
        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
            Typeface = tf,
            TextSize = textSize,
            TextAlign = SKTextAlign.Center
        };
        paint.GetFontMetrics(out var fm);
        float baselineY = rect.MidY - (fm.Ascent + fm.Descent) * 0.5f;
        canvas.DrawText(text, rect.MidX, baselineY, paint);
    }

    private static void DrawArc(SKCanvas canvas, SKRect rect, float startDeg, float sweepDeg, SKPaint paint)
    {
        using var path = new SKPath();
        path.AddArc(rect, startDeg, sweepDeg);
        canvas.DrawPath(path, paint);
    }

    private static void DrawPolyline(SKCanvas canvas, SKPoint[] pts, SKPaint paint, bool close = false)
    {
        if (pts.Length < 2) return;
        using var path = new SKPath();
        path.MoveTo(pts[0]);
        for (int i = 1; i < pts.Length; i++) path.LineTo(pts[i]);
        if (close) path.Close();
        canvas.DrawPath(path, paint);
    }

    public static bool HasAnyAccent(in BeanPosture p) =>
        p.SlapL > 0.02 || p.SlapR > 0.02 || p.SpinnerAlpha > 0.02 ||
        p.SnoozeAlpha > 0.02 || p.HeartsAlpha > 0.02 || p.StarsAlpha > 0.02 ||
        p.AngerAlpha > 0.02 || p.TearAlpha > 0.02 || p.CallAlpha > 0.02 ||
        p.HeadphonesAlpha > 0.02 || p.GuitarAlpha > 0.02 || p.DrumsAlpha > 0.02 ||
        p.DrinkAlpha > 0.02 || p.MusicNotesAlpha > 0.02 ||
        p.ConfettiAlpha > 0.02 || p.FireworksAlpha > 0.02 || p.PetrifyAmount > 0.02 ||
        p.SmokeAlpha > 0.02 || p.QuestionSignAlpha > 0.02 || p.DreamBubbleAlpha > 0.02 ||
        p.Accessory > 0 || !string.IsNullOrEmpty(p.PomodoroBadgeText);

    public static unsafe void ApplyPetrifyTint(IntPtr dibPixels, int side, double amount)
    {
        if (dibPixels == IntPtr.Zero || side <= 0 || amount <= 0.02) return;
        float k = (float)Math.Clamp(amount * 0.88, 0.0, 0.90);
        float invK = 1f - k;
        int* px = (int*)dibPixels;
        int total = side * side;
        for (int i = 0; i < total; i++)
        {
            int c = px[i];
            int a = (c >> 24) & 255;
            if (a == 0) continue;
            int r = (c >> 16) & 255;
            int g = (c >> 8) & 255;
            int b = c & 255;
            float luma = r * 0.299f + g * 0.587f + b * 0.114f;
            float stone = luma * 0.84f + a * 0.14f;
            int nr = Math.Clamp((int)(r * invK + stone * 0.94f * k), 0, a);
            int ng = Math.Clamp((int)(g * invK + stone * 0.96f * k), 0, a);
            int nb = Math.Clamp((int)(b * invK + stone * 1.00f * k), 0, a);
            px[i] = (a << 24) | (nr << 16) | (ng << 8) | nb;
        }
    }

    public static void Draw(
        SKCanvas g,
        in BeanPosture p,
        double clock,
        Vec3 headCenter,
        Vec3 bodyCenter,
        Vec3 flipperLTip,
        Vec3 flipperRTip)
    {
        if (p.PetrifyAmount > 0.02) DrawPetrifyCracks(g, bodyCenter, headCenter, p.PetrifyAmount);
        if (p.Accessory > 0) DrawAccessory(g, headCenter, bodyCenter, p, clock);

        if (p.GuitarAlpha > 0.02) DrawGuitar(g, bodyCenter, p.MusicBeat, p.GuitarAlpha);
        if (p.DrumsAlpha > 0.02) DrawDrums(g, bodyCenter, flipperLTip, flipperRTip, p.MusicBeat, p.DrumsAlpha);
        if (p.DrinkAlpha > 0.02) DrawDrinkMug(g, headCenter, p.Phase, p.DrinkAlpha);
        if (p.HeadphonesAlpha > 0.02) DrawHeadphones(g, headCenter, p.MusicBeat, p.HeadphonesAlpha);
        if (p.MusicNotesAlpha > 0.02) DrawMusicNotes(g, headCenter, clock, p.MusicNotesAlpha);

        if (p.SlapL > 0.02) DrawSlap(g, flipperLTip, bodyCenter, p.SlapL, sideSign: 1);
        if (p.SlapR > 0.02) DrawSlap(g, flipperRTip, bodyCenter, p.SlapR, sideSign: -1);

        if (p.SpinnerAlpha > 0.02) DrawSpinner(g, headCenter, clock, p.SpinnerAlpha);
        if (p.SnoozeAlpha > 0.02) DrawSnooze(g, headCenter, clock, p.SnoozeAlpha);
        if (p.DreamBubbleAlpha > 0.02) DrawDreamBubble(g, headCenter, clock, p.DreamIcon, p.DreamBubbleAlpha);
        if (p.HeartsAlpha > 0.02) DrawHearts(g, headCenter, p.Phase, p.HeartsAlpha);
        if (p.StarsAlpha > 0.02) DrawStars(g, headCenter, bodyCenter, p.Phase, p.StarsAlpha);
        if (p.ConfettiAlpha > 0.02) DrawConfetti(g, headCenter, bodyCenter, clock, p.ConfettiAlpha);
        if (p.FireworksAlpha > 0.02) DrawFireworks(g, headCenter, clock, p.FireworksAlpha);
        if (p.SmokeAlpha > 0.02) DrawSmokePuffs(g, headCenter, clock, p.SmokeAlpha);
        if (p.QuestionSignAlpha > 0.02) DrawQuestionSign(g, bodyCenter, flipperLTip, p.Phase, p.QuestionSignAlpha);
        if (p.AngerAlpha > 0.02) DrawAngerVein(g, headCenter, p.Phase, p.AngerAlpha);
        if (p.TearAlpha > 0.02) DrawTearAccents(g, headCenter, p.Phase, p.TearAlpha);
        if (p.CallAlpha > 0.02) DrawGugaCall(g, headCenter, p.Phase, p.CallAlpha);
        if (!string.IsNullOrEmpty(p.PomodoroBadgeText)) DrawPomodoroBadge(g, p.PomodoroBadgeText!, p.PomodoroIsBreak);
    }

    private static void DrawSlap(SKCanvas g, Vec3 origin, Vec3 bodyCenter, double power, int sideSign)
    {
        double dirX = origin.X - bodyCenter.X;
        double dirY = origin.Y - bodyCenter.Y;
        double len = Math.Max(1.0, Math.Sqrt(dirX * dirX + dirY * dirY));
        float gx = (float)(origin.X + (dirX / len) * 6.5);
        float gy = (float)(origin.Y + (dirY / len) * 5.0);
        double spread = 1.0 - power;
        double baseAngle = Math.Atan2(dirY, dirX);
        int alpha = (int)Math.Round(235 * BeanEase.Clamp01(power * 1.25));
        using var pen = Stroke(Argb(alpha, 38, 32, 42), 2.0f, SKStrokeCap.Round);

        const int count = 4;
        const double span = 1.65;
        for (int k = 0; k < count; k++)
        {
            double u = (double)k / (count - 1) - 0.5;
            double ang = baseAngle + u * span;
            double r0 = 3.5 + spread * 4.2;
            double r1 = r0 + 4.4 + 1.6 * power;
            float x0 = gx + (float)(Math.Cos(ang) * r0);
            float y0 = gy + (float)(Math.Sin(ang) * r0);
            float x1 = gx + (float)(Math.Cos(ang) * r1);
            float y1 = gy + (float)(Math.Sin(ang) * r1);
            g.DrawLine(x0, y0, x1, y1, pen);
        }

        if (power > 0.32)
        {
            double a = BeanEase.Ramp(power, 0.32, 0.85);
            using var br = Fill(Argb((int)(200 * a), 255, 204, 78));
            float sx = gx + (float)(Math.Cos(baseAngle + sideSign * 0.45) * (9.0 + spread * 4.0));
            float sy = gy + (float)(Math.Sin(baseAngle + sideSign * 0.45) * (9.0 + spread * 4.0));
            g.DrawOval(SKRect.Create(sx - 2.2f, sy - 2.2f, 4.4f, 4.4f), br);
        }
    }

    private static void DrawGugaCall(SKCanvas g, Vec3 headCenter, double phase, double alpha)
    {
        double pop = 0.86 + 0.14 * BeanEase.Smooth(Math.Min(1.0, alpha * 1.6));
        float bx = (float)BeanEase.Clamp(headCenter.X + 16, -48, 48);
        float by = (float)BeanEase.Clamp(headCenter.Y - 35, -96, -30) + (float)(Math.Sin(phase * BeanEase.Tau) * 1.4);
        int a = (int)Math.Round(250 * BeanEase.Clamp01(alpha));
        int strokeA = (int)Math.Round(240 * BeanEase.Clamp01(alpha));

        g.Save();
        g.Translate(bx, by);
        g.Scale((float)pop, (float)pop);

        using var fill = Fill(Argb(a, 255, 253, 248));
        using var edge = Stroke(Argb(strokeA, 38, 32, 38), 2.0f);

        float tx = (float)BeanEase.Clamp((headCenter.X - bx) * 0.55, -16, 16);
        var dot1 = SKRect.Create(tx * 0.58f - 3.0f, 13.0f, 6.0f, 4.8f);
        g.DrawOval(dot1, fill);
        g.DrawOval(dot1, edge);
        var dot2 = SKRect.Create(tx * 0.86f - 1.9f, 19.8f, 3.8f, 3.2f);
        g.DrawOval(dot2, fill);
        g.DrawOval(dot2, edge);

        var rect = SKRect.Create(-29, -12f, 58, 24);
        g.DrawRoundRect(rect, 12f, 12f, fill);
        g.DrawRoundRect(rect, 12f, 12f, edge);

        DrawCenteredText(g, "GUGA!", SKRect.Create(-29, -11.5f, 58, 24), SansBold, 10.5f, Argb(strokeA, 32, 26, 32));
        g.Restore();
    }

    private static void DrawSnooze(SKCanvas g, Vec3 headCenter, double clock, double alpha)
    {
        float ox = (float)(headCenter.X + 18);
        float oy = (float)(headCenter.Y - 14);
        for (int k = 0; k < 3; k++)
        {
            double u = BeanEase.Frac(clock * 0.34 + k / 3.0);
            double fade = BeanEase.Window(u, 0, 0.18, 0.76, 1.0) * alpha;
            if (fade <= 0.02) continue;
            float x = ox + (float)(u * 15 + Math.Sin(u * BeanEase.Tau) * 1.8);
            float y = oy - (float)(u * 34);
            float sz = 7.5f + (float)(u * 7.0);
            int a = (int)Math.Round(205 * fade);
            using var paint = new SKPaint
            {
                Color = Argb(a, 92, 96, 112),
                IsAntialias = true,
                Typeface = SansBold,
                TextSize = sz
            };
            g.DrawText("Z", x, y + sz * 0.85f, paint);
        }
    }

    private static void DrawHeart(SKCanvas g, float x, float y, float size, SKColor fillCol, SKColor strokeCol)
    {
        g.Save();
        g.Translate(x, y);
        using var path = new SKPath();
        float s = size;
        path.MoveTo(0, s * 0.9f);
        path.CubicTo(-s * 1.2f, s * 0.1f, -s * 1.15f, -s * 0.85f, 0, -s * 0.25f);
        path.CubicTo(s * 1.15f, -s * 0.85f, s * 1.2f, s * 0.1f, 0, s * 0.9f);
        path.Close();
        using var br = Fill(fillCol);
        g.DrawPath(path, br);
        if (strokeCol.Alpha > 0)
        {
            using var pen = Stroke(strokeCol, 1.1f);
            g.DrawPath(path, pen);
        }
        g.Restore();
    }

    private static void DrawHearts(SKCanvas g, Vec3 headCenter, double phase, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 22f;
        SKColor pink = Argb(245, 255, 132, 162);
        SKColor cyan = Argb(245, 92, 206, 238);
        SKColor gold = Argb(245, 250, 205, 86);
        for (int k = 0; k < 3; k++)
        {
            double u = BeanEase.Frac(phase * 0.55 + k * 0.333);
            double fade = BeanEase.Window(u, 0, 0.16, 0.74, 1.0) * alpha;
            if (fade <= 0.02) continue;
            float side = k == 0 ? -20f : k == 1 ? 21f : 12f;
            float hx = cx + side + (float)(Math.Sin(u * BeanEase.Tau + k) * 3.4);
            float hy = cy - (float)(u * 24) + (k == 2 ? 5f : 0f);
            float sz = 3.9f + (float)(Math.Sin(u * Math.PI) * 2.1);
            SKColor baseCol = k == 0 ? pink : k == 1 ? cyan : gold;
            DrawHeart(g, hx, hy, sz, FadeColor(baseCol, fade), Argb((int)(95 * fade), 255, 255, 255));
        }
    }

    private static void DrawStar(SKCanvas g, float x, float y, float outer, SKColor fillCol, SKColor edgeCol)
    {
        var pts = new SKPoint[10];
        float inner = outer * 0.44f;
        for (int i = 0; i < 10; i++)
        {
            double ang = -Math.PI * 0.5 + i * Math.PI / 5.0;
            float r = i % 2 == 0 ? outer : inner;
            pts[i] = new SKPoint(x + (float)(Math.Cos(ang) * r), y + (float)(Math.Sin(ang) * r));
        }
        using var br = Fill(fillCol);
        DrawPolyline(g, pts, br, close: true);
        if (edgeCol.Alpha > 0)
        {
            using var pen = Stroke(edgeCol, 0.9f, SKStrokeCap.Round, SKStrokeJoin.Round);
            DrawPolyline(g, pts, pen, close: true);
        }
    }

    private static void DrawStars(SKCanvas g, Vec3 headCenter, Vec3 bodyCenter, double phase, double alpha)
    {
        float cx = (float)(headCenter.X * 0.75 + bodyCenter.X * 0.25);
        float cy = (float)headCenter.Y - 25f;
        for (int k = 0; k < 4; k++)
        {
            double ang = phase * 2.5 + k * Math.PI * 0.5;
            float sx = cx + (float)(Math.Cos(ang) * 21);
            float sy = cy + (float)(Math.Sin(ang) * 7.2);
            float depth = 0.82f + 0.22f * (float)Math.Sin(ang);
            int a = (int)Math.Round(240 * alpha * (0.72 + 0.28 * Math.Sin(ang)));
            DrawStar(g, sx, sy, 4.3f * depth, Argb(a, 248, 204, 68), Argb((int)(a * 0.55), 170, 122, 24));
        }
    }

    private static void DrawSpinner(SKCanvas g, Vec3 headCenter, double clock, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 30f;
        double phase = BeanEase.Frac(clock * 1.25);
        const int dots = 8;
        for (int k = 0; k < dots; k++)
        {
            double ang = k * BeanEase.Tau / dots - Math.PI * 0.5;
            double dist = BeanEase.Frac(phase - (double)k / dots);
            double weight = BeanEase.Clamp01(1.0 - dist * 1.15);
            float r = 1.25f + 0.85f * (float)weight;
            float dx = cx + (float)(Math.Cos(ang) * 6.2);
            float dy = cy + (float)(Math.Sin(ang) * 6.2);
            int bgA = (int)Math.Round((45 + 115 * weight) * alpha);
            int fgA = (int)Math.Round((70 + 185 * weight) * alpha);
            using var halo = Fill(Argb(bgA, 42, 46, 56));
            g.DrawCircle(dx, dy, r + 0.6f, halo);
            using var dot = Fill(Argb(fgA, 82, 214, 242));
            g.DrawCircle(dx, dy, r, dot);
        }
    }

    private static void DrawAngerVein(SKCanvas g, Vec3 headCenter, double phase, double alpha)
    {
        float pulse = 0.90f + 0.14f * (float)Math.Sin(phase * 14.0);
        float cx = (float)headCenter.X + 21f;
        float cy = (float)headCenter.Y - 19f;
        int a = (int)Math.Round(240 * BeanEase.Clamp01(alpha));
        int bgA = (int)Math.Round(190 * BeanEase.Clamp01(alpha));

        g.Save();
        g.Translate(cx, cy);
        g.Scale(pulse, pulse);

        using var halo = Stroke(Argb(bgA, 255, 250, 248), 4.0f, SKStrokeCap.Round, SKStrokeJoin.Round);
        using var pen = Stroke(Argb(a, 232, 62, 68), 2.1f, SKStrokeCap.Round, SKStrokeJoin.Round);

        float s = 4.2f, m = 1.6f;
        SKPoint[][] arms =
        {
            new[] { new SKPoint(-s, -m), new SKPoint(-m, -m), new SKPoint(-m, -s) },
            new[] { new SKPoint(s, -m),  new SKPoint(m, -m),  new SKPoint(m, -s) },
            new[] { new SKPoint(-s, m),  new SKPoint(-m, m),  new SKPoint(-m, s) },
            new[] { new SKPoint(s, m),   new SKPoint(m, m),   new SKPoint(m, s) }
        };
        foreach (var arm in arms)
        {
            DrawPolyline(g, arm, halo);
            DrawPolyline(g, arm, pen);
        }
        g.Restore();
    }

    private static void DrawTearAccents(SKCanvas g, Vec3 headCenter, double phase, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 2f;
        for (int side = -1; side <= 1; side += 2)
        {
            double u = BeanEase.Frac(phase * 0.95 + (side < 0 ? 0.0 : 0.45));
            double fade = BeanEase.Window(u, 0.0, 0.20, 0.72, 1.0) * alpha;
            if (fade <= 0.02) continue;
            float dx = cx + side * (22f + (float)(u * 5.5));
            float dy = cy - 4f + (float)(u * 13.0);
            float sz = 2.6f + (float)(Math.Sin(u * Math.PI) * 1.1);
            int a = (int)Math.Round(225 * fade);

            g.Save();
            g.Translate(dx, dy);
            g.RotateDegrees(side * -18f);
            using var path = new SKPath();
            path.MoveTo(0, -sz * 1.3f);
            path.CubicTo(sz * 1.1f, sz * 0.1f, sz * 1.0f, sz * 1.2f, 0, sz * 1.2f);
            path.CubicTo(-sz * 1.0f, sz * 1.2f, -sz * 1.1f, sz * 0.1f, 0, -sz * 1.3f);
            path.Close();
            using var fill = Fill(Argb(a, 142, 218, 255));
            using var rim = Stroke(Argb((int)(a * 0.85), 255, 255, 255), 0.9f);
            g.DrawPath(path, fill);
            g.DrawPath(path, rim);
            g.Restore();
        }
    }

    private static void DrawHeadphones(SKCanvas g, Vec3 headCenter, double beat, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y;
        float bob = (float)(Math.Sin(beat * 7.5) * 1.1);
        int a = (int)Math.Round(245 * BeanEase.Clamp01(alpha));

        g.Save();
        g.Translate(cx, cy + bob);
        g.RotateDegrees((float)(Math.Sin(beat * 3.75) * 4.5));

        var arcRect = SKRect.Create(-24.5f, -27.5f, 49f, 52f);
        using var bandOutline = Stroke(Argb(a, 38, 34, 42), 6.2f, SKStrokeCap.Round);
        using var bandFill = Stroke(Argb(a, 42, 182, 204), 3.6f, SKStrokeCap.Round);
        using var bandHi = Stroke(Argb((int)(a * 0.65), 210, 248, 255), 1.3f, SKStrokeCap.Round);
        DrawArc(g, arcRect, 186f, 168f, bandOutline);
        DrawArc(g, arcRect, 186f, 168f, bandFill);
        DrawArc(g, SKRect.Create(-23.2f, -26.5f, 46.4f, 50f), 205f, 130f, bandHi);

        using var cupDark = Fill(Argb(a, 46, 50, 60));
        using var cupCyan = Fill(Argb(a, 42, 182, 204));
        using var cupOrange = Fill(Argb(a, 248, 174, 48));
        using var cupRim = Stroke(Argb(a, 32, 30, 36), 1.7f);

        for (int side = -1; side <= 1; side += 2)
        {
            float ex = side * 23.0f;
            var pad = SKRect.Create(ex - 4.2f, -6.5f, 8.4f, 14.5f);
            g.DrawOval(pad, cupDark);
            g.DrawOval(pad, cupRim);

            var shell = SKRect.Create(ex + (side < 0 ? -5.0f : -2.2f), -5.0f, 7.2f, 11.5f);
            g.DrawOval(shell, cupCyan);
            g.DrawOval(shell, cupRim);

            var dot = SKRect.Create(ex + (side < 0 ? -3.4f : -0.8f), -1.8f, 4.2f, 5.2f);
            g.DrawOval(dot, cupOrange);
        }
        g.Restore();
    }

    private static void DrawGuitar(SKCanvas g, Vec3 bodyCenter, double beat, double alpha)
    {
        float cx = (float)bodyCenter.X + 2.0f;
        float cy = (float)bodyCenter.Y + 3.0f;
        float sway = (float)(Math.Sin(beat * 6.0) * 4.5);
        int a = (int)Math.Round(248 * BeanEase.Clamp01(alpha));

        g.Save();
        g.Translate(cx, cy);
        g.RotateDegrees(-24f + sway);

        using var outline = Stroke(Argb(a, 54, 34, 24), 1.9f, SKStrokeCap.Butt, SKStrokeJoin.Round);
        using var neckBr = Fill(Argb(a, 92, 58, 38));
        using var woodBr = Fill(Argb(a, 236, 158, 72));
        using var woodHi = Fill(Argb(a, 252, 198, 122));
        using var holeBr = Fill(Argb(a, 58, 34, 24));
        using var pegBr = Fill(Argb(a, 232, 236, 244));

        var neckRect = SKRect.Create(-26f, -2.1f, 22f, 4.2f);
        g.DrawRect(neckRect, neckBr);
        g.DrawRect(neckRect, outline);
        var head = SKRect.Create(-32f, -3.5f, 7.2f, 7.0f);
        g.DrawOval(head, neckBr);
        g.DrawOval(head, outline);
        g.DrawOval(SKRect.Create(-30.5f, -4.6f, 2.2f, 2.2f), pegBr);
        g.DrawOval(SKRect.Create(-27.5f, -4.6f, 2.2f, 2.2f), pegBr);
        g.DrawOval(SKRect.Create(-30.5f, 2.4f, 2.2f, 2.2f), pegBr);

        var upper = SKRect.Create(-7.5f, -7.8f, 14.5f, 15.6f);
        var lower = SKRect.Create(1.5f, -9.8f, 18.5f, 19.6f);
        g.DrawOval(upper, woodBr);
        g.DrawOval(lower, woodBr);
        g.DrawOval(SKRect.Create(5.5f, -7.2f, 11.5f, 6.2f), woodHi);
        g.DrawOval(upper, outline);
        g.DrawOval(lower, outline);
        g.DrawOval(SKRect.Create(0.5f, -6.5f, 9f, 13f), woodBr);

        g.DrawOval(SKRect.Create(-1.5f, -3.5f, 7.0f, 7.0f), holeBr);
        using var rosPen = Stroke(Argb(a, 255, 226, 158), 1.1f);
        g.DrawOval(SKRect.Create(-2.2f, -4.2f, 8.4f, 8.4f), rosPen);
        g.DrawRect(SKRect.Create(9.2f, -3.8f, 2.6f, 7.6f), holeBr);

        using var strPen = Stroke(Argb((int)(a * 0.72), 255, 248, 232), 0.7f);
        g.DrawLine(-27f, -1.1f, 10f, -1.5f, strPen);
        g.DrawLine(-27f, 0f, 10f, 0f, strPen);
        g.DrawLine(-27f, 1.1f, 10f, 1.5f, strPen);

        g.Restore();
    }

    private static void DrawDrums(SKCanvas g, Vec3 bodyCenter, Vec3 flipL, Vec3 flipR, double beat, double alpha)
    {
        float cx = (float)bodyCenter.X;
        float cy = (float)bodyCenter.Y + 12.5f;
        int a = (int)Math.Round(248 * BeanEase.Clamp01(alpha));

        using var rimPen = Stroke(Argb(a, 42, 34, 38), 1.8f);
        using var shellBr = Fill(Argb(a, 228, 88, 84));
        using var headBr = Fill(Argb(a, 255, 251, 240));
        using var lugPen = Stroke(Argb(a, 230, 236, 244), 1.5f);

        g.DrawRect(SKRect.Create(cx - 14.5f, cy + 1f, 29f, 9.5f), shellBr);
        var botOval = SKRect.Create(cx - 14.5f, cy + 5.5f, 29f, 9.5f);
        g.DrawOval(botOval, shellBr);
        DrawArc(g, botOval, 0f, 180f, rimPen);
        g.DrawLine(cx - 14.5f, cy + 1f, cx - 14.5f, cy + 10.2f, rimPen);
        g.DrawLine(cx + 14.5f, cy + 1f, cx + 14.5f, cy + 10.2f, rimPen);

        for (int k = -1; k <= 1; k++)
            g.DrawLine(cx + k * 9f, cy + 4.5f, cx + k * 9f, cy + 11.5f, lugPen);

        var topHead = SKRect.Create(cx - 14.5f, cy - 4.2f, 29f, 10.5f);
        g.DrawOval(topHead, headBr);
        g.DrawOval(topHead, rimPen);

        double hit = Math.Sin(beat * 14.0);
        float tipLY = cy + 0.8f - (float)(Math.Max(0, hit) * 6.5);
        float tipRY = cy + 0.8f - (float)(Math.Max(0, -hit) * 6.5);
        using var stickRim = Stroke(Argb(a, 62, 40, 24), 3.4f, SKStrokeCap.Round);
        using var stickFill = Stroke(Argb(a, 238, 192, 118), 1.9f, SKStrokeCap.Round);
        using var tipBr = Fill(Argb(a, 255, 248, 226));

        float sxL = Math.Clamp((float)flipL.X, cx + 10f, cx + 26f);
        float syL = Math.Clamp((float)flipL.Y, cy - 16f, cy + 4f);
        float sxR = Math.Clamp((float)flipR.X, cx - 26f, cx - 10f);
        float syR = Math.Clamp((float)flipR.Y, cy - 16f, cy + 4f);

        g.DrawLine(sxL, syL, cx + 4.5f, tipLY, stickRim);
        g.DrawLine(sxL, syL, cx + 4.5f, tipLY, stickFill);
        g.DrawOval(SKRect.Create(cx + 2.8f, tipLY - 1.7f, 3.4f, 3.4f), tipBr);

        g.DrawLine(sxR, syR, cx - 4.5f, tipRY, stickRim);
        g.DrawLine(sxR, syR, cx - 4.5f, tipRY, stickFill);
        g.DrawOval(SKRect.Create(cx - 6.2f, tipRY - 1.7f, 3.4f, 3.4f), tipBr);

        if (Math.Abs(hit) > 0.78)
        {
            float sparkX = hit > 0 ? cx - 4.5f : cx + 4.5f;
            using var spPen = Stroke(Argb((int)(a * 0.9), 248, 194, 52), 1.6f, SKStrokeCap.Round);
            g.DrawLine(sparkX - 3f, cy - 2f, sparkX - 6f, cy - 5.5f, spPen);
            g.DrawLine(sparkX + 3f, cy - 2f, sparkX + 6f, cy - 5.5f, spPen);
            g.DrawLine(sparkX, cy - 3f, sparkX, cy - 7f, spPen);
        }
    }

    private static void DrawDrinkMug(SKCanvas g, Vec3 headCenter, double phase, double alpha)
    {
        float cx = (float)headCenter.X + 2.5f;
        float cy = (float)headCenter.Y + 18.5f + (float)(Math.Sin(phase * 5.0) * 1.4);
        int a = (int)Math.Round(248 * BeanEase.Clamp01(alpha));

        g.Save();
        g.Translate(cx, cy);
        g.RotateDegrees(-12f + (float)(Math.Sin(phase * 5.0) * 6.0));

        using var rim = Stroke(Argb(a, 42, 38, 46), 1.8f, SKStrokeCap.Butt, SKStrokeJoin.Round);
        using var handleOuter = Stroke(Argb(a, 42, 38, 46), 3.4f, SKStrokeCap.Round);
        using var handleInner = Stroke(Argb(a, 86, 198, 218), 1.8f, SKStrokeCap.Round);
        using var cupBr = Fill(Argb(a, 86, 198, 218));
        using var cupHi = Fill(Argb((int)(a * 0.55), 220, 250, 255));
        using var teaBr = Fill(Argb(a, 245, 192, 118));

        var handleRect = SKRect.Create(4.2f, -4.5f, 7.2f, 8.6f);
        DrawArc(g, handleRect, -85f, 170f, handleOuter);
        DrawArc(g, handleRect, -85f, 170f, handleInner);

        var body = SKRect.Create(-7.2f, -6.5f, 14.4f, 13.5f);
        g.DrawRect(body, cupBr);
        g.DrawRect(SKRect.Create(-4.8f, -4.8f, 3.0f, 9.8f), cupHi);
        g.DrawRect(body, rim);

        var top = SKRect.Create(-7.2f, -8.5f, 14.4f, 4.2f);
        g.DrawOval(top, teaBr);
        g.DrawOval(top, rim);

        using var steamPen = Stroke(Argb((int)(a * 0.65), 255, 255, 255), 1.5f, SKStrokeCap.Round);
        float u = (float)BeanEase.Frac(phase * 0.6);
        DrawArc(g, SKRect.Create(-4.5f, -15f - u * 4f, 4f, 6f), 100f, 160f, steamPen);
        DrawArc(g, SKRect.Create(1.5f, -17f - u * 4f, 4f, 6f), -80f, 160f, steamPen);

        g.Restore();
    }

    private static void DrawMusicNotes(SKCanvas g, Vec3 headCenter, double clock, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 22f;
        SKColor[] cols =
        {
            Argb(248, 38, 175, 194),
            Argb(248, 248, 172, 42),
            Argb(248, 246, 118, 156)
        };
        for (int k = 0; k < 3; k++)
        {
            double u = BeanEase.Frac(clock * 0.52 + k * 0.333);
            double fade = BeanEase.Window(u, 0.0, 0.18, 0.74, 1.0) * alpha;
            if (fade <= 0.02) continue;
            float side = k == 0 ? -24f : k == 1 ? 24f : 12f;
            float nx = cx + side + (float)(Math.Sin(u * BeanEase.Tau + k) * 3.8);
            float ny = cy - (float)(u * 25.0) + (k == 2 ? 3f : 0f);
            float sc = 0.85f + (float)(u * 0.30);

            int a = (int)Math.Round(248 * fade);
            SKColor fillCol = FadeColor(cols[k], fade);
            SKColor rimCol = Argb((int)(a * 0.92), 255, 255, 255);

            g.Save();
            g.Translate(nx, ny);
            g.Scale(sc, sc);

            using var rimPen = Stroke(rimCol, 3.2f, SKStrokeCap.Round, SKStrokeJoin.Round);
            using var stemPen = Stroke(fillCol, 1.8f, SKStrokeCap.Round, SKStrokeJoin.Round);
            using var headBr = Fill(fillCol);
            using var headRim = Fill(rimCol);

            if (k == 1)
            {
                g.DrawLine(-2.5f, 2f, -2.5f, -6.5f, rimPen);
                g.DrawLine(4.5f, 1f, 4.5f, -7.5f, rimPen);
                g.DrawLine(-2.5f, -6.5f, 4.5f, -7.5f, rimPen);
                g.DrawOval(SKRect.Create(-6.6f, -0.4f, 5.8f, 4.6f), headRim);
                g.DrawOval(SKRect.Create(0.4f, -1.4f, 5.8f, 4.6f), headRim);

                g.DrawLine(-2.5f, 2f, -2.5f, -6.5f, stemPen);
                g.DrawLine(4.5f, 1f, 4.5f, -7.5f, stemPen);
                g.DrawLine(-2.5f, -6.5f, 4.5f, -7.5f, stemPen);
                g.DrawOval(SKRect.Create(-5.8f, 0.4f, 4.2f, 3.1f), headBr);
                g.DrawOval(SKRect.Create(1.2f, -0.6f, 4.2f, 3.1f), headBr);
            }
            else
            {
                var flagRect = SKRect.Create(1.2f, -7.5f, 6.2f, 5.2f);
                g.DrawLine(1.2f, 2f, 1.2f, -7.2f, rimPen);
                DrawArc(g, flagRect, -90f, 125f, rimPen);
                g.DrawOval(SKRect.Create(-3.2f, -0.4f, 6.0f, 4.6f), headRim);

                g.DrawLine(1.2f, 2f, 1.2f, -7.2f, stemPen);
                DrawArc(g, flagRect, -90f, 125f, stemPen);
                g.DrawOval(SKRect.Create(-2.4f, 0.4f, 4.4f, 3.1f), headBr);
            }
            g.Restore();
        }
    }

    private static void DrawConfetti(SKCanvas g, Vec3 headCenter, Vec3 bodyCenter, double clock, double alpha)
    {
        float cx = (float)(headCenter.X * 0.65 + bodyCenter.X * 0.35);
        float cy = (float)headCenter.Y - 22f;
        SKColor[] palette =
        {
            Argb(245, 255, 118, 148),
            Argb(245, 72, 206, 232),
            Argb(245, 252, 202, 68),
            Argb(245, 134, 224, 152),
            Argb(245, 192, 148, 255)
        };
        const int count = 14;
        for (int k = 0; k < count; k++)
        {
            double seed = k * 0.6180339887;
            double u = BeanEase.Frac(clock * 0.62 + seed);
            double fade = BeanEase.Window(u, 0.0, 0.14, 0.78, 1.0) * alpha;
            if (fade <= 0.02) continue;

            double spreadX = ((k % 7) - 3.0) * 11.5 + Math.Sin(clock * 4.2 + k * 1.7) * 5.2;
            float px = cx + (float)spreadX;
            float py = cy - 16f + (float)(u * 56.0);
            float angle = (float)((clock * 220.0 + k * 53.0) % 360.0);
            float w = k % 3 == 0 ? 4.4f : 5.4f;
            float h = k % 3 == 0 ? 4.4f : 2.6f;

            g.Save();
            g.Translate(px, py);
            g.RotateDegrees(angle);
            using var br = Fill(FadeColor(palette[k % palette.Length], fade));
            using var rim = Stroke(Argb((int)(120 * fade), 255, 255, 255), 0.7f);
            var r = SKRect.Create(-w * 0.5f, -h * 0.5f, w, h);
            if (k % 3 == 0)
            {
                g.DrawOval(r, br);
            }
            else
            {
                g.DrawRect(r, br);
                g.DrawRect(r, rim);
            }
            g.Restore();
        }
    }

    private static void DrawFireworks(SKCanvas g, Vec3 headCenter, double clock, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 19f;
        (float ox, float oy, double offset, SKColor c1, SKColor c2)[] bursts =
        {
            (-25f, -7f, 0.0, Argb(250, 255, 198, 62), Argb(250, 255, 114, 152)),
            (25f, -9f, 0.48, Argb(250, 68, 212, 240), Argb(250, 255, 224, 102))
        };

        foreach (var b in bursts)
        {
            double u = BeanEase.Frac(clock * 0.85 + b.offset);
            double fade = BeanEase.Window(u, 0.0, 0.12, 0.68, 1.0) * alpha;
            if (fade <= 0.02) continue;

            float bx = cx + b.ox;
            float by = cy + b.oy;
            float rOuter = 4.0f + (float)(BeanEase.Smooth(u) * 14.5);
            float rInner = Math.Max(1.5f, rOuter - 5.5f * (float)(1.0 - u * 0.45));

            const int rays = 10;
            for (int k = 0; k < rays; k++)
            {
                double ang = k * BeanEase.Tau / rays + b.offset * 1.4;
                SKColor col = FadeColor(k % 2 == 0 ? b.c1 : b.c2, fade);
                float x0 = bx + (float)(Math.Cos(ang) * rInner);
                float y0 = by + (float)(Math.Sin(ang) * rInner);
                float x1 = bx + (float)(Math.Cos(ang) * rOuter);
                float y1 = by + (float)(Math.Sin(ang) * rOuter);

                using var halo = Stroke(Argb((int)(150 * fade), 255, 255, 255), 2.8f, SKStrokeCap.Round);
                using var pen = Stroke(col, 1.55f, SKStrokeCap.Round);
                g.DrawLine(x0, y0, x1, y1, halo);
                g.DrawLine(x0, y0, x1, y1, pen);

                using var tip = Fill(Argb((int)(235 * fade), 255, 252, 232));
                g.DrawCircle(x1, y1, 1.4f, tip);
            }
        }
    }

    private static void DrawPetrifyCracks(SKCanvas g, Vec3 bodyCenter, Vec3 headCenter, double amount)
    {
        int a = (int)Math.Round(195 * BeanEase.Clamp01(amount));
        int hiA = (int)Math.Round(120 * BeanEase.Clamp01(amount));
        using var crack = Stroke(Argb(a, 54, 58, 66), 1.35f, SKStrokeCap.Round, SKStrokeJoin.Round);
        using var hi = Stroke(Argb(hiA, 224, 228, 234), 0.9f, SKStrokeCap.Round, SKStrokeJoin.Round);

        float bx = (float)bodyCenter.X;
        float by = (float)bodyCenter.Y;
        SKPoint[] bellyCrack =
        {
            new(bx - 7.5f, by - 5.5f),
            new(bx - 2.5f, by - 1.2f),
            new(bx - 5.0f, by + 3.8f),
            new(bx + 1.5f, by + 8.0f)
        };
        DrawPolyline(g, bellyCrack.Select(pt => new SKPoint(pt.X + 0.8f, pt.Y + 0.5f)).ToArray(), hi);
        DrawPolyline(g, bellyCrack, crack);

        float hx = (float)headCenter.X;
        float hy = (float)headCenter.Y;
        SKPoint[] hoodCrack =
        {
            new(hx + 10.5f, hy - 14.0f),
            new(hx + 7.2f, hy - 9.5f),
            new(hx + 11.2f, hy - 5.5f)
        };
        DrawPolyline(g, hoodCrack.Select(pt => new SKPoint(pt.X + 0.7f, pt.Y + 0.5f)).ToArray(), hi);
        DrawPolyline(g, hoodCrack, crack);
    }

    private static void DrawSmokePuffs(SKCanvas g, Vec3 headCenter, double clock, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 24f;
        for (int k = 0; k < 4; k++)
        {
            double u = BeanEase.Frac(clock * 0.55 + k * 0.25);
            double fade = BeanEase.Window(u, 0.0, 0.16, 0.72, 1.0) * alpha;
            if (fade <= 0.02) continue;

            float px = cx + (float)(Math.Sin(u * BeanEase.Tau + k * 1.4) * 6.5) + (k % 2 == 0 ? -3f : 3f);
            float py = cy - (float)(u * 26.0);
            float r = 3.4f + (float)(u * 4.6);
            int a = (int)Math.Round(210 * fade);
            int rimA = (int)Math.Round(150 * fade);
            using var fill = Fill(Argb(a, 240, 242, 246));
            using var rim = Stroke(Argb(rimA, 128, 134, 146), 1.0f);
            var oval = SKRect.Create(px - r, py - r * 0.82f, r * 2f, r * 1.64f);
            g.DrawOval(oval, fill);
            g.DrawOval(oval, rim);
        }
    }

    private static void DrawQuestionSign(SKCanvas g, Vec3 bodyCenter, Vec3 flipL, double phase, double alpha)
    {
        float px = (float)Math.Clamp(flipL.X + 4.0, bodyCenter.X + 12.0, bodyCenter.X + 30.0);
        float py = (float)Math.Clamp(flipL.Y - 14.0, bodyCenter.Y - 38.0, bodyCenter.Y - 8.0);
        float sway = (float)(Math.Sin(phase * 6.5) * 9.0);
        int a = (int)Math.Round(248 * BeanEase.Clamp01(alpha));

        g.Save();
        g.Translate(px, py);
        g.RotateDegrees(sway);

        using var stickRim = Stroke(Argb(a, 78, 52, 32), 3.6f, SKStrokeCap.Round);
        using var stick = Stroke(Argb(a, 212, 162, 102), 2.0f, SKStrokeCap.Round);
        g.DrawLine(0, 18f, 0, 4f, stickRim);
        g.DrawLine(0, 18f, 0, 4f, stick);

        var rect = SKRect.Create(-11.5f, -15.5f, 23f, 20f);
        using var bg = Fill(Argb(a, 255, 249, 232));
        using var rim = Stroke(Argb(a, 74, 56, 46), 1.8f);
        g.DrawRoundRect(rect, 5.0f, 5.0f, bg);
        g.DrawRoundRect(rect, 5.0f, 5.0f, rim);

        DrawCenteredText(g, "?", SKRect.Create(-11.5f, -15.0f, 23f, 20f), SansBold, 13.5f, Argb(a, 238, 146, 32));
        g.Restore();
    }

    private static void DrawDreamBubble(SKCanvas g, Vec3 headCenter, double clock, int icon, double alpha)
    {
        float bob = (float)(Math.Sin(clock * 2.4) * 2.0);
        float bx = (float)headCenter.X - 24f;
        float by = (float)headCenter.Y - 30f + bob;
        int a = (int)Math.Round(235 * BeanEase.Clamp01(alpha));
        int rimA = (int)Math.Round(210 * BeanEase.Clamp01(alpha));

        using var fill = Fill(Argb(a, 252, 253, 255));
        using var rim = Stroke(Argb(rimA, 118, 134, 158), 1.4f);

        var d1 = SKRect.Create(bx + 11.5f, by + 13.5f, 4.4f, 4.4f);
        g.DrawOval(d1, fill);
        g.DrawOval(d1, rim);
        var d2 = SKRect.Create(bx + 15.8f, by + 18.2f, 2.8f, 2.8f);
        g.DrawOval(d2, fill);
        g.DrawOval(d2, rim);

        var cloudMain = SKRect.Create(bx - 13.5f, by - 9.0f, 27f, 19.5f);
        g.DrawOval(cloudMain, fill);
        g.DrawOval(SKRect.Create(bx - 9.5f, by - 12.2f, 13f, 11f), fill);
        g.DrawOval(SKRect.Create(bx - 1.5f, by - 11.5f, 12.5f, 10.5f), fill);
        g.DrawOval(cloudMain, rim);

        if (icon == 0)
        {
            using var ck = Fill(Argb(a, 232, 168, 86));
            using var ckRim = Stroke(Argb(a, 142, 86, 36), 1.1f);
            using var chip = Fill(Argb(a, 78, 44, 24));
            var cRect = SKRect.Create(bx - 5.5f, by - 4.5f, 11f, 11f);
            g.DrawOval(cRect, ck);
            g.DrawOval(cRect, ckRim);
            g.DrawOval(SKRect.Create(bx - 3.0f, by - 2.0f, 2.0f, 2.0f), chip);
            g.DrawOval(SKRect.Create(bx + 1.2f, by - 1.8f, 2.0f, 2.0f), chip);
            g.DrawOval(SKRect.Create(bx - 0.8f, by + 1.8f, 2.1f, 2.1f), chip);
        }
        else
        {
            using var fBr = Fill(Argb(a, 82, 188, 232));
            using var fRim = Stroke(Argb(a, 44, 102, 136), 1.1f, SKStrokeCap.Round, SKStrokeJoin.Round);
            using var eye = Fill(Argb(a, 34, 42, 54));
            SKPoint[] tail = { new(bx + 3.5f, by + 1.0f), new(bx + 8.0f, by - 2.6f), new(bx + 8.0f, by + 4.6f) };
            DrawPolyline(g, tail, fBr, close: true);
            DrawPolyline(g, tail, fRim, close: true);
            var fishBody = SKRect.Create(bx - 7.0f, by - 3.0f, 11.5f, 8.0f);
            g.DrawOval(fishBody, fBr);
            g.DrawOval(fishBody, fRim);
            g.DrawOval(SKRect.Create(bx - 4.5f, by - 0.6f, 2.0f, 2.0f), eye);
        }
    }

    private static void DrawAccessory(SKCanvas g, Vec3 headCenter, Vec3 bodyCenter, in BeanPosture p, double clock)
    {
        if (p.Accessory == 1)
        {
            float nx = (float)(headCenter.X * 0.45 + bodyCenter.X * 0.55);
            float ny = (float)(headCenter.Y * 0.45 + bodyCenter.Y * 0.55) + 4.0f;
            float sway = (float)(p.ScarfSwing * 7.5 + Math.Sin(clock * 3.2) * 1.6);

            using var rim = Stroke(Argb(240, 108, 22, 28), 1.6f, SKStrokeCap.Round, SKStrokeJoin.Round);
            using var red = Fill(Argb(248, 214, 52, 62));
            using var gold = Fill(Argb(245, 250, 206, 98));

            SKPoint[] tail =
            {
                new(nx + 7.5f, ny + 1.0f),
                new(nx + 15.0f + sway * 0.4f, ny + 2.5f),
                new(nx + 13.5f + sway, ny + 15.5f),
                new(nx + 6.5f + sway * 0.8f, ny + 14.2f)
            };
            DrawPolyline(g, tail, red, close: true);
            DrawPolyline(g, tail, rim, close: true);
            using var stripePen = Stroke(Argb(240, 250, 206, 98), 1.8f);
            g.DrawLine(nx + 7.6f + sway * 0.68f, ny + 11.2f, nx + 13.8f + sway * 0.85f, ny + 12.2f, stripePen);

            using var wrap = new SKPath();
            wrap.AddArc(SKRect.Create(nx - 14.5f, ny - 5.2f, 29f, 10.4f), 0f, 180f);
            wrap.ArcTo(SKRect.Create(nx - 14.5f, ny - 1.6f, 29f, 8.8f), 180f, -180f, false);
            wrap.Close();
            g.DrawPath(wrap, red);
            g.DrawPath(wrap, rim);
            g.DrawOval(SKRect.Create(nx - 1.8f, ny + 0.8f, 3.6f, 3.6f), gold);
        }
        else if (p.Accessory == 2)
        {
            float hx = (float)headCenter.X + 2.0f;
            float hy = (float)headCenter.Y - 21.5f;
            float pomBob = (float)(Math.Sin(clock * 4.5) * 1.4);

            g.Save();
            g.Translate(hx, hy);
            g.RotateDegrees(14f + (float)(p.Roll * 26.0));

            using var rim = Stroke(Argb(240, 96, 22, 26), 1.6f, SKStrokeCap.Round, SKStrokeJoin.Round);
            using var whiteRim = Stroke(Argb(230, 152, 160, 174), 1.2f);
            using var red = Fill(Argb(250, 222, 48, 56));
            using var white = Fill(Argb(252, 252, 253, 255));

            using var cone = new SKPath();
            cone.MoveTo(-14f, 2f);
            cone.CubicTo(-6f, -16f, 11f, -18f, 19f, -4f + pomBob);
            cone.CubicTo(12f, -6f, 11f, 0f, 13f, 2f);
            cone.Close();
            g.DrawPath(cone, red);
            g.DrawPath(cone, rim);

            var cuff = SKRect.Create(-15.5f, -1.5f, 30f, 7.2f);
            g.DrawOval(cuff, white);
            g.DrawOval(cuff, whiteRim);

            var pom = SKRect.Create(15.5f, -7.8f + pomBob, 7.6f, 7.6f);
            g.DrawOval(pom, white);
            g.DrawOval(pom, whiteRim);
            g.Restore();
        }
        else if (p.Accessory == 3)
        {
            float cx = (float)bodyCenter.X + 21.5f;
            float cy = (float)bodyCenter.Y + 3.0f + (float)(Math.Sin(clock * 3.0) * 1.5);

            g.Save();
            g.Translate(cx, cy);
            g.RotateDegrees(8f);

            using var rim = Stroke(Argb(235, 38, 66, 86), 1.5f, SKStrokeCap.Round, SKStrokeJoin.Round);
            using var strawPen = Stroke(Argb(245, 252, 108, 124), 2.2f, SKStrokeCap.Round);
            using var glass = Fill(Argb(228, 124, 224, 248));
            using var ice = Fill(Argb(220, 240, 252, 255));
            using var lemon = Fill(Argb(248, 252, 224, 72));
            using var lid = Fill(Argb(238, 242, 252, 255));

            g.DrawLine(1.5f, -14.5f, -1.5f, -2.0f, strawPen);

            SKPoint[] cup = { new(-6.2f, -6.5f), new(6.2f, -6.5f), new(4.5f, 8.2f), new(-4.5f, 8.2f) };
            DrawPolyline(g, cup, glass, close: true);
            g.DrawRect(SKRect.Create(-3.2f, -3.8f, 3.4f, 3.4f), ice);
            g.DrawRect(SKRect.Create(0.4f, -1.0f, 3.2f, 3.2f), ice);
            DrawPolyline(g, cup, rim, close: true);

            var lemonRect = SKRect.Create(2.2f, -9.8f, 6.4f, 6.4f);
            g.DrawOval(lemonRect, lemon);
            g.DrawOval(lemonRect, rim);

            var lidRect = SKRect.Create(-6.4f, -11.5f, 12.8f, 10.0f);
            using var lidPath = new SKPath();
            lidPath.AddArc(lidRect, 180f, 180f);
            lidPath.Close();
            g.DrawPath(lidPath, lid);
            DrawArc(g, lidRect, 180f, 180f, rim);
            g.Restore();
        }
    }

    private static void DrawPomodoroBadge(SKCanvas g, string text, bool isBreak)
    {
        float bx = 0f;
        float by = 14.5f;
        var rect = SKRect.Create(bx - 21f, by - 7.0f, 42f, 14f);

        SKColor accent = isBreak ? Argb(238, 42, 168, 152) : Argb(238, 228, 84, 72);
        using var bg = Fill(Argb(228, 30, 32, 38));
        using var rim = Stroke(accent, 1.4f);
        using var dot = Fill(accent);
        g.DrawRoundRect(rect, 7f, 7f, bg);
        g.DrawRoundRect(rect, 7f, 7f, rim);
        g.DrawCircle(rect.Left + 6.8f, by, 2.6f, dot);

        DrawCenteredText(g, text, SKRect.Create(rect.Left + 8.5f, rect.Top, rect.Width - 11f, rect.Height), MonoBold, 8.2f, Argb(248, 255, 252, 246));
    }
}

internal sealed partial class BeanGuguModel
{
    private void DrawAccents(SKCanvas g) =>
        BeanGuguAccentDrawer.Draw(g, _p, _clock, _headCenter, _bodyCenter, _flipperLTip, _flipperRTip);
}
