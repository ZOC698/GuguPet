using System.Drawing;
using System.Drawing.Drawing2D;

namespace GuguPet.CursorPet;

internal static class BeanGuguAccentDrawer
{
    private static Color FadeColor(Color c, double alpha)
    {
        int a = (int)Math.Round(BeanEase.Clamp01(alpha) * c.A);
        return Color.FromArgb(a, c.R, c.G, c.B);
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
            // Premultiplied luma preserves exact alpha edges cleanly!
            float luma = r * 0.299f + g * 0.587f + b * 0.114f;
            float stone = luma * 0.84f + a * 0.14f;
            int nr = Math.Clamp((int)(r * invK + stone * 0.94f * k), 0, a);
            int ng = Math.Clamp((int)(g * invK + stone * 0.96f * k), 0, a);
            int nb = Math.Clamp((int)(b * invK + stone * 1.00f * k), 0, a);
            px[i] = (a << 24) | (nr << 16) | (ng << 8) | nb;
        }
    }

    public static void Draw(
        Graphics g,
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

    private static void DrawSlap(Graphics g, Vec3 origin, Vec3 bodyCenter, double power, int sideSign)
    {
        double dirX = origin.X - bodyCenter.X;
        double dirY = origin.Y - bodyCenter.Y;
        double len = Math.Max(1.0, Math.Sqrt(dirX * dirX + dirY * dirY));
        float gx = (float)(origin.X + (dirX / len) * 6.5);
        float gy = (float)(origin.Y + (dirY / len) * 5.0);
        double spread = 1.0 - power;
        double baseAngle = Math.Atan2(dirY, dirX);
        int alpha = (int)Math.Round(235 * BeanEase.Clamp01(power * 1.25));
        using var pen = new Pen(Color.FromArgb(alpha, 38, 32, 42), 2.0f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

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
            g.DrawLine(pen, x0, y0, x1, y1);
        }

        if (power > 0.32)
        {
            double a = BeanEase.Ramp(power, 0.32, 0.85);
            using var br = new SolidBrush(Color.FromArgb((int)(200 * a), 255, 204, 78));
            float sx = gx + (float)(Math.Cos(baseAngle + sideSign * 0.45) * (9.0 + spread * 4.0));
            float sy = gy + (float)(Math.Sin(baseAngle + sideSign * 0.45) * (9.0 + spread * 4.0));
            g.FillEllipse(br, sx - 2.2f, sy - 2.2f, 4.4f, 4.4f);
        }
    }

    private static void DrawGugaCall(Graphics g, Vec3 headCenter, double phase, double alpha)
    {
        double pop = 0.86 + 0.14 * BeanEase.Smooth(Math.Min(1.0, alpha * 1.6));
        float bx = (float)BeanEase.Clamp(headCenter.X + 16, -48, 48);
        float by = (float)BeanEase.Clamp(headCenter.Y - 35, -96, -30) + (float)(Math.Sin(phase * BeanEase.Tau) * 1.4);
        int a = (int)Math.Round(250 * BeanEase.Clamp01(alpha));
        int strokeA = (int)Math.Round(240 * BeanEase.Clamp01(alpha));

        var state = g.Save();
        g.TranslateTransform(bx, by);
        g.ScaleTransform((float)pop, (float)pop);

        using var fill = new SolidBrush(Color.FromArgb(a, 255, 253, 248));
        using var edge = new Pen(Color.FromArgb(strokeA, 38, 32, 38), 2.0f);

        float tx = (float)BeanEase.Clamp((headCenter.X - bx) * 0.55, -16, 16);
        g.FillEllipse(fill, tx * 0.58f - 3.0f, 13.0f, 6.0f, 4.8f);
        g.DrawEllipse(edge, tx * 0.58f - 3.0f, 13.0f, 6.0f, 4.8f);
        g.FillEllipse(fill, tx * 0.86f - 1.9f, 19.8f, 3.8f, 3.2f);
        g.DrawEllipse(edge, tx * 0.86f - 1.9f, 19.8f, 3.8f, 3.2f);

        var rect = new RectangleF(-29, -12f, 58, 24);
        using var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, 24, 24, 90, 180);
        path.AddArc(rect.Right - 24, rect.Y, 24, 24, 270, 180);
        path.CloseFigure();
        g.FillPath(fill, path);
        g.DrawPath(edge, path);

        using var font = new Font("Arial", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(Color.FromArgb(strokeA, 32, 26, 32));
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("GUGA!", font, textBrush, new RectangleF(-29, -11f, 58, 24), fmt);

        g.Restore(state);
    }

    private static void DrawSnooze(Graphics g, Vec3 headCenter, double clock, double alpha)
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
            using var font = new Font("Arial", sz, FontStyle.Bold, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Color.FromArgb(a, 92, 96, 112));
            g.DrawString("Z", font, ink, x, y);
        }
    }

    private static void DrawHeart(Graphics g, float x, float y, float size, Color fill, Color stroke)
    {
        var state = g.Save();
        g.TranslateTransform(x, y);
        using var path = new GraphicsPath();
        float s = size;
        path.AddBezier(0, s * 0.9f, -s * 1.2f, s * 0.1f, -s * 1.15f, -s * 0.85f, 0, -s * 0.25f);
        path.AddBezier(0, -s * 0.25f, s * 1.15f, -s * 0.85f, s * 1.2f, s * 0.1f, 0, s * 0.9f);
        path.CloseFigure();
        using var br = new SolidBrush(fill);
        g.FillPath(br, path);
        if (stroke.A > 0)
        {
            using var pen = new Pen(stroke, 1.1f);
            g.DrawPath(pen, path);
        }
        g.Restore(state);
    }

    private static void DrawHearts(Graphics g, Vec3 headCenter, double phase, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 22f;
        Color pink = Color.FromArgb(245, 255, 132, 162);
        Color cyan = Color.FromArgb(245, 92, 206, 238);
        Color gold = Color.FromArgb(245, 250, 205, 86);
        for (int k = 0; k < 3; k++)
        {
            double u = BeanEase.Frac(phase * 0.55 + k * 0.333);
            double fade = BeanEase.Window(u, 0, 0.16, 0.74, 1.0) * alpha;
            if (fade <= 0.02) continue;
            float side = k == 0 ? -20f : k == 1 ? 21f : 12f;
            float hx = cx + side + (float)(Math.Sin(u * BeanEase.Tau + k) * 3.4);
            float hy = cy - (float)(u * 24) + (k == 2 ? 5f : 0f);
            float sz = 3.9f + (float)(Math.Sin(u * Math.PI) * 2.1);
            Color baseCol = k == 0 ? pink : k == 1 ? cyan : gold;
            DrawHeart(g, hx, hy, sz, FadeColor(baseCol, fade), Color.FromArgb((int)(95 * fade), 255, 255, 255));
        }
    }

    private static void DrawStar(Graphics g, float x, float y, float outer, Color fill, Color edge)
    {
        var pts = new PointF[10];
        float inner = outer * 0.44f;
        for (int i = 0; i < 10; i++)
        {
            double ang = -Math.PI * 0.5 + i * Math.PI / 5.0;
            float r = i % 2 == 0 ? outer : inner;
            pts[i] = new PointF(x + (float)(Math.Cos(ang) * r), y + (float)(Math.Sin(ang) * r));
        }
        using var br = new SolidBrush(fill);
        g.FillPolygon(br, pts);
        if (edge.A > 0)
        {
            using var pen = new Pen(edge, 0.9f);
            g.DrawPolygon(pen, pts);
        }
    }

    private static void DrawStars(Graphics g, Vec3 headCenter, Vec3 bodyCenter, double phase, double alpha)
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
            DrawStar(g, sx, sy, 4.3f * depth, Color.FromArgb(a, 248, 204, 68), Color.FromArgb((int)(a * 0.55), 170, 122, 24));
        }
    }

    private static void DrawSpinner(Graphics g, Vec3 headCenter, double clock, double alpha)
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
            using var halo = new SolidBrush(Color.FromArgb(bgA, 42, 46, 56));
            g.FillEllipse(halo, dx - r - 0.6f, dy - r - 0.6f, 2 * (r + 0.6f), 2 * (r + 0.6f));
            using var dot = new SolidBrush(Color.FromArgb(fgA, 82, 214, 242));
            g.FillEllipse(dot, dx - r, dy - r, 2 * r, 2 * r);
        }
    }

    private static void DrawAngerVein(Graphics g, Vec3 headCenter, double phase, double alpha)
    {
        float pulse = 0.90f + 0.14f * (float)Math.Sin(phase * 14.0);
        float cx = (float)headCenter.X + 21f;
        float cy = (float)headCenter.Y - 19f;
        int a = (int)Math.Round(240 * BeanEase.Clamp01(alpha));
        int bgA = (int)Math.Round(190 * BeanEase.Clamp01(alpha));

        var st = g.Save();
        g.TranslateTransform(cx, cy);
        g.ScaleTransform(pulse, pulse);

        using var halo = new Pen(Color.FromArgb(bgA, 255, 250, 248), 4.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var pen = new Pen(Color.FromArgb(a, 232, 62, 68), 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        // Classic 4-corner anime anger vein (💢)
        float s = 4.2f, m = 1.6f;
        PointF[][] arms =
        {
            new[] { new PointF(-s, -m), new PointF(-m, -m), new PointF(-m, -s) },
            new[] { new PointF(s, -m),  new PointF(m, -m),  new PointF(m, -s) },
            new[] { new PointF(-s, m),  new PointF(-m, m),  new PointF(-m, s) },
            new[] { new PointF(s, m),   new PointF(m, m),   new PointF(m, s) }
        };
        foreach (var arm in arms)
        {
            g.DrawLines(halo, arm);
            g.DrawLines(pen, arm);
        }
        g.Restore(st);
    }

    private static void DrawTearAccents(Graphics g, Vec3 headCenter, double phase, double alpha)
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

            var st = g.Save();
            g.TranslateTransform(dx, dy);
            g.RotateTransform(side * -18f);
            using var path = new GraphicsPath();
            path.AddBezier(0, -sz * 1.3f, sz * 1.1f, sz * 0.1f, sz * 1.0f, sz * 1.2f, 0, sz * 1.2f);
            path.AddBezier(0, sz * 1.2f, -sz * 1.0f, sz * 1.2f, -sz * 1.1f, sz * 0.1f, 0, -sz * 1.3f);
            path.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(a, 142, 218, 255));
            using var rim = new Pen(Color.FromArgb((int)(a * 0.85), 255, 255, 255), 0.9f);
            g.FillPath(fill, path);
            g.DrawPath(rim, path);
            g.Restore(st);
        }
    }

    private static void DrawHeadphones(Graphics g, Vec3 headCenter, double beat, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y;
        float bob = (float)(Math.Sin(beat * 7.5) * 1.1);
        int a = (int)Math.Round(245 * BeanEase.Clamp01(alpha));

        var st = g.Save();
        g.TranslateTransform(cx, cy + bob);
        g.RotateTransform((float)(Math.Sin(beat * 3.75) * 4.5));

        // Curved headband arching cleanly around the penguin hood
        var arcRect = new RectangleF(-24.5f, -27.5f, 49f, 52f);
        using var bandOutline = new Pen(Color.FromArgb(a, 38, 34, 42), 6.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var bandFill = new Pen(Color.FromArgb(a, 42, 182, 204), 3.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var bandHi = new Pen(Color.FromArgb((int)(a * 0.65), 210, 248, 255), 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(bandOutline, arcRect, 186f, 168f);
        g.DrawArc(bandFill, arcRect, 186f, 168f);
        g.DrawArc(bandHi, new RectangleF(-23.2f, -26.5f, 46.4f, 50f), 205f, 130f);

        // Padded left & right earcups
        using var cupDark = new SolidBrush(Color.FromArgb(a, 46, 50, 60));
        using var cupCyan = new SolidBrush(Color.FromArgb(a, 42, 182, 204));
        using var cupOrange = new SolidBrush(Color.FromArgb(a, 248, 174, 48));
        using var cupRim = new Pen(Color.FromArgb(a, 32, 30, 36), 1.7f);

        for (int side = -1; side <= 1; side += 2)
        {
            float ex = side * 23.0f;
            var pad = new RectangleF(ex - 4.2f, -6.5f, 8.4f, 14.5f);
            g.FillEllipse(cupDark, pad);
            g.DrawEllipse(cupRim, pad);

            var shell = new RectangleF(ex + (side < 0 ? -5.0f : -2.2f), -5.0f, 7.2f, 11.5f);
            g.FillEllipse(cupCyan, shell);
            g.DrawEllipse(cupRim, shell);

            var dot = new RectangleF(ex + (side < 0 ? -3.4f : -0.8f), -1.8f, 4.2f, 5.2f);
            g.FillEllipse(cupOrange, dot);
        }
        g.Restore(st);
    }

    private static void DrawGuitar(Graphics g, Vec3 bodyCenter, double beat, double alpha)
    {
        float cx = (float)bodyCenter.X + 2.0f;
        float cy = (float)bodyCenter.Y + 3.0f;
        float sway = (float)(Math.Sin(beat * 6.0) * 4.5);
        int a = (int)Math.Round(248 * BeanEase.Clamp01(alpha));

        var st = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(-24f + sway);

        using var outline = new Pen(Color.FromArgb(a, 54, 34, 24), 1.9f) { LineJoin = LineJoin.Round };
        using var neckBr = new SolidBrush(Color.FromArgb(a, 92, 58, 38));
        using var woodBr = new SolidBrush(Color.FromArgb(a, 236, 158, 72));
        using var woodHi = new SolidBrush(Color.FromArgb(a, 252, 198, 122));
        using var holeBr = new SolidBrush(Color.FromArgb(a, 58, 34, 24));
        using var pegBr = new SolidBrush(Color.FromArgb(a, 232, 236, 244));

        // Neck & headstock extending to viewer-left
        g.FillRectangle(neckBr, -26f, -2.1f, 22f, 4.2f);
        g.DrawRectangle(outline, -26f, -2.1f, 22f, 4.2f);
        var head = new RectangleF(-32f, -3.5f, 7.2f, 7.0f);
        g.FillEllipse(neckBr, head);
        g.DrawEllipse(outline, head);
        g.FillEllipse(pegBr, -30.5f, -4.6f, 2.2f, 2.2f);
        g.FillEllipse(pegBr, -27.5f, -4.6f, 2.2f, 2.2f);
        g.FillEllipse(pegBr, -30.5f, 2.4f, 2.2f, 2.2f);

        // Figure-8 acoustic guitar body
        var upper = new RectangleF(-7.5f, -7.8f, 14.5f, 15.6f);
        var lower = new RectangleF(1.5f, -9.8f, 18.5f, 19.6f);
        g.FillEllipse(woodBr, upper);
        g.FillEllipse(woodBr, lower);
        g.FillEllipse(woodHi, 5.5f, -7.2f, 11.5f, 6.2f);
        g.DrawEllipse(outline, upper);
        g.DrawEllipse(outline, lower);
        g.FillEllipse(woodBr, 0.5f, -6.5f, 9f, 13f); // blend waist cleanly

        // Sound hole & bridge
        g.FillEllipse(holeBr, -1.5f, -3.5f, 7.0f, 7.0f);
        using var rosPen = new Pen(Color.FromArgb(a, 255, 226, 158), 1.1f);
        g.DrawEllipse(rosPen, -2.2f, -4.2f, 8.4f, 8.4f);
        g.FillRectangle(holeBr, 9.2f, -3.8f, 2.6f, 7.6f);

        // Delicate strings
        using var strPen = new Pen(Color.FromArgb((int)(a * 0.72), 255, 248, 232), 0.7f);
        g.DrawLine(strPen, -27f, -1.1f, 10f, -1.5f);
        g.DrawLine(strPen, -27f, 0f, 10f, 0f);
        g.DrawLine(strPen, -27f, 1.1f, 10f, 1.5f);

        g.Restore(st);
    }

    private static void DrawDrums(Graphics g, Vec3 bodyCenter, Vec3 flipL, Vec3 flipR, double beat, double alpha)
    {
        float cx = (float)bodyCenter.X;
        float cy = (float)bodyCenter.Y + 12.5f;
        int a = (int)Math.Round(248 * BeanEase.Clamp01(alpha));

        // Mini cartoon snare drum
        using var rimPen = new Pen(Color.FromArgb(a, 42, 34, 38), 1.8f);
        using var shellBr = new SolidBrush(Color.FromArgb(a, 228, 88, 84));
        using var headBr = new SolidBrush(Color.FromArgb(a, 255, 251, 240));
        using var lugPen = new Pen(Color.FromArgb(a, 230, 236, 244), 1.5f);

        var shellRect = new RectangleF(cx - 14.5f, cy - 3.5f, 29f, 14f);
        g.FillRectangle(shellBr, cx - 14.5f, cy + 1f, 29f, 9.5f);
        g.FillEllipse(shellBr, cx - 14.5f, cy + 5.5f, 29f, 9.5f);
        g.DrawArc(rimPen, cx - 14.5f, cy + 5.5f, 29f, 9.5f, 0f, 180f);
        g.DrawLine(rimPen, cx - 14.5f, cy + 1f, cx - 14.5f, cy + 10.2f);
        g.DrawLine(rimPen, cx + 14.5f, cy + 1f, cx + 14.5f, cy + 10.2f);

        // Metallic snare lugs
        for (int k = -1; k <= 1; k++)
            g.DrawLine(lugPen, cx + k * 9f, cy + 4.5f, cx + k * 9f, cy + 11.5f);

        // Top drumhead
        var topHead = new RectangleF(cx - 14.5f, cy - 4.2f, 29f, 10.5f);
        g.FillEllipse(headBr, topHead);
        g.DrawEllipse(rimPen, topHead);

        // Dual drumsticks striking alternately!
        double hit = Math.Sin(beat * 14.0);
        float tipLY = cy + 0.8f - (float)(Math.Max(0, hit) * 6.5);
        float tipRY = cy + 0.8f - (float)(Math.Max(0, -hit) * 6.5);
        using var stickRim = new Pen(Color.FromArgb(a, 62, 40, 24), 3.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var stickFill = new Pen(Color.FromArgb(a, 238, 192, 118), 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var tipBr = new SolidBrush(Color.FromArgb(a, 255, 248, 226));

        float sxL = Math.Clamp((float)flipL.X, cx + 10f, cx + 26f);
        float syL = Math.Clamp((float)flipL.Y, cy - 16f, cy + 4f);
        float sxR = Math.Clamp((float)flipR.X, cx - 26f, cx - 10f);
        float syR = Math.Clamp((float)flipR.Y, cy - 16f, cy + 4f);

        g.DrawLine(stickRim, sxL, syL, cx + 4.5f, tipLY);
        g.DrawLine(stickFill, sxL, syL, cx + 4.5f, tipLY);
        g.FillEllipse(tipBr, cx + 2.8f, tipLY - 1.7f, 3.4f, 3.4f);

        g.DrawLine(stickRim, sxR, syR, cx - 4.5f, tipRY);
        g.DrawLine(stickFill, sxR, syR, cx - 4.5f, tipRY);
        g.FillEllipse(tipBr, cx - 6.2f, tipRY - 1.7f, 3.4f, 3.4f);

        // Golden hit spark on drumhead impact
        if (Math.Abs(hit) > 0.78)
        {
            float sparkX = hit > 0 ? cx - 4.5f : cx + 4.5f;
            using var spPen = new Pen(Color.FromArgb((int)(a * 0.9), 248, 194, 52), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(spPen, sparkX - 3f, cy - 2f, sparkX - 6f, cy - 5.5f);
            g.DrawLine(spPen, sparkX + 3f, cy - 2f, sparkX + 6f, cy - 5.5f);
            g.DrawLine(spPen, sparkX, cy - 3f, sparkX, cy - 7f);
        }
        _ = shellRect;
    }

    private static void DrawDrinkMug(Graphics g, Vec3 headCenter, double phase, double alpha)
    {
        float cx = (float)headCenter.X + 2.5f;
        float cy = (float)headCenter.Y + 18.5f + (float)(Math.Sin(phase * 5.0) * 1.4);
        int a = (int)Math.Round(248 * BeanEase.Clamp01(alpha));

        var st = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(-12f + (float)(Math.Sin(phase * 5.0) * 6.0));

        using var rim = new Pen(Color.FromArgb(a, 42, 38, 46), 1.8f) { LineJoin = LineJoin.Round };
        using var cupBr = new SolidBrush(Color.FromArgb(a, 86, 198, 218));
        using var cupHi = new SolidBrush(Color.FromArgb((int)(a * 0.55), 220, 250, 255));
        using var teaBr = new SolidBrush(Color.FromArgb(a, 245, 192, 118));

        // Handle
        g.DrawArc(new Pen(Color.FromArgb(a, 42, 38, 46), 3.4f), 4.2f, -4.5f, 7.2f, 8.6f, -85f, 170f);
        g.DrawArc(new Pen(Color.FromArgb(a, 86, 198, 218), 1.8f), 4.2f, -4.5f, 7.2f, 8.6f, -85f, 170f);

        // Cup body
        var body = new RectangleF(-7.2f, -6.5f, 14.4f, 13.5f);
        g.FillRectangle(cupBr, body);
        g.FillRectangle(cupHi, -4.8f, -4.8f, 3.0f, 9.8f);
        g.DrawRectangle(rim, body.X, body.Y, body.Width, body.Height);

        // Warm drink top ellipse
        var top = new RectangleF(-7.2f, -8.5f, 14.4f, 4.2f);
        g.FillEllipse(teaBr, top);
        g.DrawEllipse(rim, top);

        // Rising steam wisps
        using var steamPen = new Pen(Color.FromArgb((int)(a * 0.65), 255, 255, 255), 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float u = (float)BeanEase.Frac(phase * 0.6);
        g.DrawArc(steamPen, -4.5f, -15f - u * 4f, 4f, 6f, 100f, 160f);
        g.DrawArc(steamPen, 1.5f, -17f - u * 4f, 4f, 6f, -80f, 160f);

        g.Restore(st);
    }

    private static void DrawMusicNotes(Graphics g, Vec3 headCenter, double clock, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 22f;
        Color[] cols =
        {
            Color.FromArgb(248, 38, 175, 194),
            Color.FromArgb(248, 248, 172, 42),
            Color.FromArgb(248, 246, 118, 156)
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
            Color fillCol = FadeColor(cols[k], fade);
            Color rimCol = Color.FromArgb((int)(a * 0.92), 255, 255, 255);

            var st = g.Save();
            g.TranslateTransform(nx, ny);
            g.ScaleTransform(sc, sc);

            using var rimPen = new Pen(rimCol, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var stemPen = new Pen(fillCol, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var headBr = new SolidBrush(fillCol);
            using var headRim = new SolidBrush(rimCol);

            if (k == 1)
            {
                // Crisp beamed eighth-note pair (♫)
                g.DrawLine(rimPen, -2.5f, 2f, -2.5f, -6.5f);
                g.DrawLine(rimPen, 4.5f, 1f, 4.5f, -7.5f);
                g.DrawLine(rimPen, -2.5f, -6.5f, 4.5f, -7.5f);
                g.FillEllipse(headRim, -6.6f, -0.4f, 5.8f, 4.6f);
                g.FillEllipse(headRim, 0.4f, -1.4f, 5.8f, 4.6f);

                g.DrawLine(stemPen, -2.5f, 2f, -2.5f, -6.5f);
                g.DrawLine(stemPen, 4.5f, 1f, 4.5f, -7.5f);
                g.DrawLine(stemPen, -2.5f, -6.5f, 4.5f, -7.5f);
                g.FillEllipse(headBr, -5.8f, 0.4f, 4.2f, 3.1f);
                g.FillEllipse(headBr, 1.2f, -0.6f, 4.2f, 3.1f);
            }
            else
            {
                // Crisp single eighth note (♪)
                g.DrawLine(rimPen, 1.2f, 2f, 1.2f, -7.2f);
                g.DrawArc(rimPen, 1.2f, -7.5f, 6.2f, 5.2f, -90f, 125f);
                g.FillEllipse(headRim, -3.2f, -0.4f, 6.0f, 4.6f);

                g.DrawLine(stemPen, 1.2f, 2f, 1.2f, -7.2f);
                g.DrawArc(stemPen, 1.2f, -7.5f, 6.2f, 5.2f, -90f, 125f);
                g.FillEllipse(headBr, -2.4f, 0.4f, 4.4f, 3.1f);
            }
            g.Restore(st);
        }
    }

    private static void DrawConfetti(Graphics g, Vec3 headCenter, Vec3 bodyCenter, double clock, double alpha)
    {
        float cx = (float)(headCenter.X * 0.65 + bodyCenter.X * 0.35);
        float cy = (float)headCenter.Y - 22f;
        Color[] palette =
        {
            Color.FromArgb(245, 255, 118, 148),
            Color.FromArgb(245, 72, 206, 232),
            Color.FromArgb(245, 252, 202, 68),
            Color.FromArgb(245, 134, 224, 152),
            Color.FromArgb(245, 192, 148, 255)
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

            var st = g.Save();
            g.TranslateTransform(px, py);
            g.RotateTransform(angle);
            using var br = new SolidBrush(FadeColor(palette[k % palette.Length], fade));
            using var rim = new Pen(Color.FromArgb((int)(120 * fade), 255, 255, 255), 0.7f);
            if (k % 3 == 0)
            {
                g.FillEllipse(br, -w * 0.5f, -h * 0.5f, w, h);
            }
            else
            {
                g.FillRectangle(br, -w * 0.5f, -h * 0.5f, w, h);
                g.DrawRectangle(rim, -w * 0.5f, -h * 0.5f, w, h);
            }
            g.Restore(st);
        }
    }

    private static void DrawFireworks(Graphics g, Vec3 headCenter, double clock, double alpha)
    {
        float cx = (float)headCenter.X;
        float cy = (float)headCenter.Y - 19f;
        (float ox, float oy, double offset, Color c1, Color c2)[] bursts =
        {
            (-25f, -7f, 0.0, Color.FromArgb(250, 255, 198, 62), Color.FromArgb(250, 255, 114, 152)),
            (25f, -9f, 0.48, Color.FromArgb(250, 68, 212, 240), Color.FromArgb(250, 255, 224, 102))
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
                Color col = FadeColor(k % 2 == 0 ? b.c1 : b.c2, fade);
                float x0 = bx + (float)(Math.Cos(ang) * rInner);
                float y0 = by + (float)(Math.Sin(ang) * rInner);
                float x1 = bx + (float)(Math.Cos(ang) * rOuter);
                float y1 = by + (float)(Math.Sin(ang) * rOuter);

                using var halo = new Pen(Color.FromArgb((int)(150 * fade), 255, 255, 255), 2.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                using var pen = new Pen(col, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(halo, x0, y0, x1, y1);
                g.DrawLine(pen, x0, y0, x1, y1);

                using var tip = new SolidBrush(Color.FromArgb((int)(235 * fade), 255, 252, 232));
                g.FillEllipse(tip, x1 - 1.4f, y1 - 1.4f, 2.8f, 2.8f);
            }
        }
    }

    private static void DrawPetrifyCracks(Graphics g, Vec3 bodyCenter, Vec3 headCenter, double amount)
    {
        int a = (int)Math.Round(195 * BeanEase.Clamp01(amount));
        int hiA = (int)Math.Round(120 * BeanEase.Clamp01(amount));
        using var crack = new Pen(Color.FromArgb(a, 54, 58, 66), 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var hi = new Pen(Color.FromArgb(hiA, 224, 228, 234), 0.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        float bx = (float)bodyCenter.X;
        float by = (float)bodyCenter.Y;
        PointF[] bellyCrack =
        {
            new(bx - 7.5f, by - 5.5f),
            new(bx - 2.5f, by - 1.2f),
            new(bx - 5.0f, by + 3.8f),
            new(bx + 1.5f, by + 8.0f)
        };
        g.DrawLines(hi, bellyCrack.Select(pt => new PointF(pt.X + 0.8f, pt.Y + 0.5f)).ToArray());
        g.DrawLines(crack, bellyCrack);

        float hx = (float)headCenter.X;
        float hy = (float)headCenter.Y;
        PointF[] hoodCrack =
        {
            new(hx + 10.5f, hy - 14.0f),
            new(hx + 7.2f, hy - 9.5f),
            new(hx + 11.2f, hy - 5.5f)
        };
        g.DrawLines(hi, hoodCrack.Select(pt => new PointF(pt.X + 0.7f, pt.Y + 0.5f)).ToArray());
        g.DrawLines(crack, hoodCrack);
    }

    private static void DrawSmokePuffs(Graphics g, Vec3 headCenter, double clock, double alpha)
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
            using var fill = new SolidBrush(Color.FromArgb(a, 240, 242, 246));
            using var rim = new Pen(Color.FromArgb(rimA, 128, 134, 146), 1.0f);
            g.FillEllipse(fill, px - r, py - r * 0.82f, r * 2f, r * 1.64f);
            g.DrawEllipse(rim, px - r, py - r * 0.82f, r * 2f, r * 1.64f);
        }
    }

    private static void DrawQuestionSign(Graphics g, Vec3 bodyCenter, Vec3 flipL, double phase, double alpha)
    {
        float px = (float)Math.Clamp(flipL.X + 4.0, bodyCenter.X + 12.0, bodyCenter.X + 30.0);
        float py = (float)Math.Clamp(flipL.Y - 14.0, bodyCenter.Y - 38.0, bodyCenter.Y - 8.0);
        float sway = (float)(Math.Sin(phase * 6.5) * 9.0);
        int a = (int)Math.Round(248 * BeanEase.Clamp01(alpha));

        var st = g.Save();
        g.TranslateTransform(px, py);
        g.RotateTransform(sway);

        using var stickRim = new Pen(Color.FromArgb(a, 78, 52, 32), 3.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var stick = new Pen(Color.FromArgb(a, 212, 162, 102), 2.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(stickRim, 0, 18f, 0, 4f);
        g.DrawLine(stick, 0, 18f, 0, 4f);

        using var boardPath = new GraphicsPath();
        var rect = new RectangleF(-11.5f, -15.5f, 23f, 20f);
        float rad = 5.0f;
        boardPath.AddArc(rect.X, rect.Y, rad * 2, rad * 2, 180, 90);
        boardPath.AddArc(rect.Right - rad * 2, rect.Y, rad * 2, rad * 2, 270, 90);
        boardPath.AddArc(rect.Right - rad * 2, rect.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
        boardPath.AddArc(rect.X, rect.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
        boardPath.CloseFigure();

        using var bg = new SolidBrush(Color.FromArgb(a, 255, 249, 232));
        using var rim = new Pen(Color.FromArgb(a, 74, 56, 46), 1.8f);
        g.FillPath(bg, boardPath);
        g.DrawPath(rim, boardPath);

        using var font = new Font("Arial", 13.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var qBrush = new SolidBrush(Color.FromArgb(a, 238, 146, 32));
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("?", font, qBrush, new RectangleF(-11.5f, -14.5f, 23f, 20f), fmt);
        g.Restore(st);
    }

    private static void DrawDreamBubble(Graphics g, Vec3 headCenter, double clock, int icon, double alpha)
    {
        float bob = (float)(Math.Sin(clock * 2.4) * 2.0);
        float bx = (float)headCenter.X - 24f;
        float by = (float)headCenter.Y - 30f + bob;
        int a = (int)Math.Round(235 * BeanEase.Clamp01(alpha));
        int rimA = (int)Math.Round(210 * BeanEase.Clamp01(alpha));

        using var fill = new SolidBrush(Color.FromArgb(a, 252, 253, 255));
        using var rim = new Pen(Color.FromArgb(rimA, 118, 134, 158), 1.4f);

        // Trailing small thought dots
        g.FillEllipse(fill, bx + 11.5f, by + 13.5f, 4.4f, 4.4f);
        g.DrawEllipse(rim, bx + 11.5f, by + 13.5f, 4.4f, 4.4f);
        g.FillEllipse(fill, bx + 15.8f, by + 18.2f, 2.8f, 2.8f);
        g.DrawEllipse(rim, bx + 15.8f, by + 18.2f, 2.8f, 2.8f);

        // Fluffy dream cloud
        g.FillEllipse(fill, bx - 13.5f, by - 9.0f, 27f, 19.5f);
        g.FillEllipse(fill, bx - 9.5f, by - 12.2f, 13f, 11f);
        g.FillEllipse(fill, bx - 1.5f, by - 11.5f, 12.5f, 10.5f);
        g.DrawEllipse(rim, bx - 13.5f, by - 9.0f, 27f, 19.5f);

        if (icon == 0)
        {
            // Dreaming of a golden chocolate-chip cookie!
            using var ck = new SolidBrush(Color.FromArgb(a, 232, 168, 86));
            using var ckRim = new Pen(Color.FromArgb(a, 142, 86, 36), 1.1f);
            using var chip = new SolidBrush(Color.FromArgb(a, 78, 44, 24));
            g.FillEllipse(ck, bx - 5.5f, by - 4.5f, 11f, 11f);
            g.DrawEllipse(ckRim, bx - 5.5f, by - 4.5f, 11f, 11f);
            g.FillEllipse(chip, bx - 3.0f, by - 2.0f, 2.0f, 2.0f);
            g.FillEllipse(chip, bx + 1.2f, by - 1.8f, 2.0f, 2.0f);
            g.FillEllipse(chip, bx - 0.8f, by + 1.8f, 2.1f, 2.1f);
        }
        else
        {
            // Dreaming of a cute sky-blue fish!
            using var fBr = new SolidBrush(Color.FromArgb(a, 82, 188, 232));
            using var fRim = new Pen(Color.FromArgb(a, 44, 102, 136), 1.1f);
            using var eye = new SolidBrush(Color.FromArgb(a, 34, 42, 54));
            PointF[] tail = { new(bx + 3.5f, by + 1.0f), new(bx + 8.0f, by - 2.6f), new(bx + 8.0f, by + 4.6f) };
            g.FillPolygon(fBr, tail);
            g.DrawPolygon(fRim, tail);
            g.FillEllipse(fBr, bx - 7.0f, by - 3.0f, 11.5f, 8.0f);
            g.DrawEllipse(fRim, bx - 7.0f, by - 3.0f, 11.5f, 8.0f);
            g.FillEllipse(eye, bx - 4.5f, by - 0.6f, 2.0f, 2.0f);
        }
    }

    private static void DrawAccessory(Graphics g, Vec3 headCenter, Vec3 bodyCenter, in BeanPosture p, double clock)
    {
        if (p.Accessory == 1)
        {
            // Cozy Winter Crimson Scarf wrapped gently over the neck + fluttering tail
            float nx = (float)(headCenter.X * 0.45 + bodyCenter.X * 0.55);
            float ny = (float)(headCenter.Y * 0.45 + bodyCenter.Y * 0.55) + 4.0f;
            float sway = (float)(p.ScarfSwing * 7.5 + Math.Sin(clock * 3.2) * 1.6);

            using var rim = new Pen(Color.FromArgb(240, 108, 22, 28), 1.6f) { LineJoin = LineJoin.Round };
            using var red = new SolidBrush(Color.FromArgb(248, 214, 52, 62));
            using var gold = new SolidBrush(Color.FromArgb(245, 250, 206, 98));

            // Fluttering scarf tail on side
            PointF[] tail =
            {
                new(nx + 7.5f, ny + 1.0f),
                new(nx + 15.0f + sway * 0.4f, ny + 2.5f),
                new(nx + 13.5f + sway, ny + 15.5f),
                new(nx + 6.5f + sway * 0.8f, ny + 14.2f)
            };
            g.FillPolygon(red, tail);
            g.DrawPolygon(rim, tail);
            using var stripePen = new Pen(Color.FromArgb(240, 250, 206, 98), 1.8f);
            g.DrawLine(stripePen, nx + 7.6f + sway * 0.68f, ny + 11.2f, nx + 13.8f + sway * 0.85f, ny + 12.2f);

            // Neck wrap band
            using var wrap = new GraphicsPath();
            wrap.AddArc(nx - 14.5f, ny - 5.2f, 29f, 10.4f, 0f, 180f);
            wrap.AddArc(nx - 14.5f, ny - 1.6f, 29f, 8.8f, 180f, -180f);
            wrap.CloseFigure();
            g.FillPath(red, wrap);
            g.DrawPath(rim, wrap);
            g.FillEllipse(gold, nx - 1.8f, ny + 0.8f, 3.6f, 3.6f);
        }
        else if (p.Accessory == 2)
        {
            // Adorable Festive Santa Hat tilted on top of penguin hood with bouncing pom-pom!
            float hx = (float)headCenter.X + 2.0f;
            float hy = (float)headCenter.Y - 21.5f;
            float pomBob = (float)(Math.Sin(clock * 4.5) * 1.4);

            var st = g.Save();
            g.TranslateTransform(hx, hy);
            g.RotateTransform(14f + (float)(p.Roll * 26.0));

            using var rim = new Pen(Color.FromArgb(240, 96, 22, 26), 1.6f) { LineJoin = LineJoin.Round };
            using var whiteRim = new Pen(Color.FromArgb(230, 152, 160, 174), 1.2f);
            using var red = new SolidBrush(Color.FromArgb(250, 222, 48, 56));
            using var white = new SolidBrush(Color.FromArgb(252, 252, 253, 255));

            // Curved red Santa cone drooping playfully to viewer-right
            using var cone = new GraphicsPath();
            cone.AddBezier(-14f, 2f, -6f, -16f, 11f, -18f, 19f, -4f + pomBob);
            cone.AddBezier(19f, -4f + pomBob, 12f, -6f, 11f, 0f, 13f, 2f);
            cone.CloseFigure();
            g.FillPath(red, cone);
            g.DrawPath(rim, cone);

            // Fluffy white cuff
            var cuff = new RectangleF(-15.5f, -1.5f, 30f, 7.2f);
            g.FillEllipse(white, cuff);
            g.DrawEllipse(whiteRim, cuff);

            // Bouncing white pom-pom at hat tip
            g.FillEllipse(white, 15.5f, -7.8f + pomBob, 7.6f, 7.6f);
            g.DrawEllipse(whiteRim, 15.5f, -7.8f + pomBob, 7.6f, 7.6f);
            g.Restore(st);
        }
        else if (p.Accessory == 3)
        {
            // Refreshing Summer Iced Cyan Soda Cup floating cheerfully beside Gugu!
            float cx = (float)bodyCenter.X + 21.5f;
            float cy = (float)bodyCenter.Y + 3.0f + (float)(Math.Sin(clock * 3.0) * 1.5);

            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(8f);

            using var rim = new Pen(Color.FromArgb(235, 38, 66, 86), 1.5f) { LineJoin = LineJoin.Round };
            using var strawPen = new Pen(Color.FromArgb(245, 252, 108, 124), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var glass = new SolidBrush(Color.FromArgb(228, 124, 224, 248));
            using var ice = new SolidBrush(Color.FromArgb(220, 240, 252, 255));
            using var lemon = new SolidBrush(Color.FromArgb(248, 252, 224, 72));
            using var lid = new SolidBrush(Color.FromArgb(238, 242, 252, 255));

            // Striped straw
            g.DrawLine(strawPen, 1.5f, -14.5f, -1.5f, -2.0f);

            // Tapered cup body
            PointF[] cup = { new(-6.2f, -6.5f), new(6.2f, -6.5f), new(4.5f, 8.2f), new(-4.5f, 8.2f) };
            g.FillPolygon(glass, cup);
            g.FillRectangle(ice, -3.2f, -3.8f, 3.4f, 3.4f);
            g.FillRectangle(ice, 0.4f, -1.0f, 3.2f, 3.2f);
            g.DrawPolygon(rim, cup);

            // Bright lemon wedge on cup rim
            g.FillEllipse(lemon, 2.2f, -9.8f, 6.4f, 6.4f);
            g.DrawEllipse(rim, 2.2f, -9.8f, 6.4f, 6.4f);

            // Dome lid
            g.FillPie(lid, -6.4f, -11.5f, 12.8f, 10.0f, 180f, 180f);
            g.DrawArc(rim, -6.4f, -11.5f, 12.8f, 10.0f, 180f, 180f);
            g.Restore(st);
        }
    }

    private static void DrawPomodoroBadge(Graphics g, string text, bool isBreak)
    {
        float bx = 0f;
        float by = 14.5f;
        var rect = new RectangleF(bx - 21f, by - 7.0f, 42f, 14f);
        using var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, 14f, 14f, 90, 180);
        path.AddArc(rect.Right - 14f, rect.Y, 14f, 14f, 270, 180);
        path.CloseFigure();

        Color accent = isBreak ? Color.FromArgb(238, 42, 168, 152) : Color.FromArgb(238, 228, 84, 72);
        using var bg = new SolidBrush(Color.FromArgb(228, 30, 32, 38));
        using var rim = new Pen(accent, 1.4f);
        using var dot = new SolidBrush(accent);
        g.FillPath(bg, path);
        g.DrawPath(rim, path);
        g.FillEllipse(dot, rect.X + 4.2f, by - 2.6f, 5.2f, 5.2f);

        using var font = new Font("Consolas", 8.2f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fg = new SolidBrush(Color.FromArgb(248, 255, 252, 246));
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, fg, new RectangleF(rect.X + 8.5f, rect.Y + 0.5f, rect.Width - 11f, rect.Height), fmt);
    }
}

internal sealed partial class BeanGuguModel
{
    private void DrawAccents(Graphics g) =>
        BeanGuguAccentDrawer.Draw(g, _p, _clock, _headCenter, _bodyCenter, _flipperLTip, _flipperRTip);
}
