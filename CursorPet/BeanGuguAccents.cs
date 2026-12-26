using System.Drawing;
using System.Drawing.Drawing2D;

namespace GuguPet.CursorPet;

internal sealed partial class BeanGuguModel
{
    private static Color FadeColor(Color c, double alpha)
    {
        int a = (int)Math.Round(BeanEase.Clamp01(alpha) * c.A);
        return Color.FromArgb(a, c.R, c.G, c.B);
    }

    private void DrawAccents(Graphics g)
    {
        if (_p.SlapL > 0.02) DrawSlap(g, _flipperLTip, _p.SlapL, sideSign: 1);
        if (_p.SlapR > 0.02) DrawSlap(g, _flipperRTip, _p.SlapR, sideSign: -1);

        if (_p.SpinnerAlpha > 0.02) DrawSpinner(g, _p.SpinnerAlpha);
        if (_p.SnoozeAlpha > 0.02) DrawSnooze(g, _p.SnoozeAlpha);
        if (_p.HeartsAlpha > 0.02) DrawHearts(g, _p.HeartsAlpha);
        if (_p.StarsAlpha > 0.02) DrawStars(g, _p.StarsAlpha);
        if (_p.CallAlpha > 0.02) DrawGugaCall(g, _p.CallAlpha);
    }

    private void DrawSlap(Graphics g, Vec3 origin, double power, int sideSign)
    {
        // Place impact bursts cleanly outside the slapping flipper tip so the belly stays unobstructed
        double dirX = origin.X - _bodyCenter.X;
        double dirY = origin.Y - _bodyCenter.Y;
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

    private void DrawGugaCall(Graphics g, double alpha)
    {
        double pop = 0.86 + 0.14 * BeanEase.Smooth(Math.Min(1.0, alpha * 1.6));
        float bx = (float)BeanEase.Clamp(_headCenter.X + 16, -48, 48);
        float by = (float)BeanEase.Clamp(_headCenter.Y - 35, -96, -30) + (float)(Math.Sin(_p.Phase * BeanEase.Tau) * 1.4);
        int a = (int)Math.Round(250 * BeanEase.Clamp01(alpha));
        int strokeA = (int)Math.Round(240 * BeanEase.Clamp01(alpha));

        var state = g.Save();
        g.TranslateTransform(bx, by);
        g.ScaleTransform((float)pop, (float)pop);

        using var fill = new SolidBrush(Color.FromArgb(a, 255, 253, 248));
        using var edge = new Pen(Color.FromArgb(strokeA, 38, 32, 38), 2.0f);

        float tx = (float)BeanEase.Clamp((_headCenter.X - bx) * 0.55, -16, 16);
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

    private void DrawSnooze(Graphics g, double alpha)
    {
        float ox = (float)(_headCenter.X + 18);
        float oy = (float)(_headCenter.Y - 14);
        for (int k = 0; k < 3; k++)
        {
            double u = BeanEase.Frac(_clock * 0.34 + k / 3.0);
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

    private void DrawHearts(Graphics g, double alpha)
    {
        float cx = (float)_headCenter.X;
        float cy = (float)_headCenter.Y - 22f;
        Color pink = Color.FromArgb(245, 255, 132, 162);
        Color cyan = Color.FromArgb(245, 92, 206, 238);
        Color gold = Color.FromArgb(245, 250, 205, 86);
        for (int k = 0; k < 3; k++)
        {
            double u = BeanEase.Frac(_p.Phase * 0.55 + k * 0.333);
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

    private void DrawStars(Graphics g, double alpha)
    {
        float cx = (float)(_headCenter.X * 0.75 + _bodyCenter.X * 0.25);
        float cy = (float)_headCenter.Y - 25f;
        for (int k = 0; k < 4; k++)
        {
            double ang = _p.Phase * 2.5 + k * Math.PI * 0.5;
            float sx = cx + (float)(Math.Cos(ang) * 21);
            float sy = cy + (float)(Math.Sin(ang) * 7.2);
            float depth = 0.82f + 0.22f * (float)Math.Sin(ang);
            int a = (int)Math.Round(240 * alpha * (0.72 + 0.28 * Math.Sin(ang)));
            DrawStar(g, sx, sy, 4.3f * depth, Color.FromArgb(a, 248, 204, 68), Color.FromArgb((int)(a * 0.55), 170, 122, 24));
        }
    }

    private void DrawSpinner(Graphics g, double alpha)
    {
        float cx = (float)_headCenter.X;
        float cy = (float)_headCenter.Y - 30f;
        double phase = BeanEase.Frac(_clock * 1.25);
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
}
