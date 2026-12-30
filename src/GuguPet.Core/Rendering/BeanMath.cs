using SkiaSharp;

namespace GuguPet.CursorPet;

// Model space: x points to Gugu's left, y points up from ground (y=0), z points forward.
// After camera projection: x is screen right, y is screen down, z increases toward viewer.
internal struct Vec3
{
    public double X, Y, Z;

    public Vec3(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static readonly Vec3 UnitX = new(1, 0, 0);
    public static readonly Vec3 UnitY = new(0, 1, 0);
    public static readonly Vec3 UnitZ = new(0, 0, 1);

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(Vec3 a, double t) => new(a.X * t, a.Y * t, a.Z * t);
    public static Vec3 operator /(Vec3 a, double t) => a * (1.0 / t);

    public double LengthSquared => X * X + Y * Y + Z * Z;
    public double Length => Math.Sqrt(LengthSquared);
    public Vec3 Unit(Vec3 fallback)
    {
        double len = Length;
        return len < 1e-7 ? fallback : this / len;
    }

    public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vec3 Cross(Vec3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public Vec3 Reject(Vec3 normal) => this - normal * Dot(normal);
    public static Vec3 Mix(Vec3 a, Vec3 b, double t) => a + (b - a) * t;
}

// Orthographic 3/4 isometric-style camera basis (~20 deg downward tilt).
internal struct Basis3
{
    public Vec3 Side, Up, Forward;

    public const double Below = 0.3420201433256687;
    public const double Across = 0.9396926207859084;

    public static readonly Basis3 Camera = new(
        Vec3.UnitX,
        new Vec3(0, -Across, Below),
        new Vec3(0, Below, Across));

    public Basis3(Vec3 side, Vec3 up, Vec3 forward)
    {
        Side = side;
        Up = up;
        Forward = forward;
    }

    public Vec3 Transform(Vec3 p) => Side * p.X + Up * p.Y + Forward * p.Z;
    public Vec3 Project(double x, double y, double z) => Side * x + Up * y + Forward * z;
    public Vec3 Inverse(Vec3 p) => new(p.Dot(Side), p.Dot(Up), p.Dot(Forward));

    public Basis3 Turn(double yaw, double nod, double tilt)
    {
        Vec3 dir = Side * Math.Sin(yaw) + Forward * Math.Cos(yaw);
        Vec3 across = Side * Math.Cos(yaw) - Forward * Math.Sin(yaw);
        Vec3 normal = Up * Math.Cos(nod) + dir * Math.Sin(nod);
        return new Basis3(
            across * Math.Cos(tilt) + normal * Math.Sin(tilt),
            normal * Math.Cos(tilt) - across * Math.Sin(tilt),
            dir * Math.Cos(nod) - Up * Math.Sin(nod));
    }
}

internal static class BeanEase
{
    public const double Tau = Math.PI * 2.0;

    public static double Clamp(double x, double lo, double hi) => Math.Max(lo, Math.Min(x, hi));
    public static double Clamp01(double x) => x < 0 ? 0 : x > 1 ? 1 : x;
    public static double Mix(double a, double b, double t) => a + (b - a) * t;
    public static double Smooth(double t)
    {
        t = Clamp01(t);
        return t * t * (3.0 - 2.0 * t);
    }

    public static double Ramp(double t, double a, double b) => Smooth((t - a) / (b - a));
    public static double Window(double t, double start, double hi, double endHi, double end) =>
        Ramp(t, start, hi) * Ramp(t, end, endHi);

    public static double Frac(double t) => t - Math.Floor(t);
    public static double DeltaAngle(double a) => Math.IEEERemainder(a, Tau);
    public static double Follow(double rate, double dt) => 1.0 - Math.Exp(-rate * dt);
}

internal struct BeanPosture
{
    public Vec3 Offset;
    public double Yaw;
    public double Pitch;
    public double Roll;
    public double Pivot;
    public double Squish;

    public Vec3 Look;

    public double FlipperRaiseL;
    public double FlipperSwingL;
    public double FlipperRaiseR;
    public double FlipperSwingR;

    public Vec3 FootOffsetL;
    public Vec3 FootOffsetR;
    public double FootPitchL;
    public double FootPitchR;

    public double ScarfSwing;
    public double ScarfLift;
    public double TailWag;

    public double CookieAmount;
    public double CookieSpin;

    public double EyeOpen;
    public double GazeX;
    public double GazeY;
    public double Happy;
    public double Laugh;
    public double Squeeze;
    public double Deadpan;
    public double Pout;
    public double Whimper;
    public double Dizzy;
    public double Starry;
    public double MouthOpen;
    public double Blush;

    public double SlapL;
    public double SlapR;
    public double CallAlpha;
    public double SnoozeAlpha;
    public double HeartsAlpha;
    public double StarsAlpha;
    public double SpinnerAlpha;
    public double AngerAlpha;
    public double TearAlpha;
    public double HeadphonesAlpha;
    public double GuitarAlpha;
    public double DrumsAlpha;
    public double DrinkAlpha;
    public double MusicNotesAlpha;
    public double MusicBeat;
    public double Phase;

    public double ConfettiAlpha;
    public double FireworksAlpha;
    public double PetrifyAmount;
    public double SmokeAlpha;
    public double QuestionSignAlpha;
    public double DreamBubbleAlpha;
    public int DreamIcon;
    public double CookieTossHeight;
    public int Accessory;
    public string? PomodoroBadgeText;
    public bool PomodoroIsBreak;

    public static BeanPosture Standing(double yaw = 0.0) => new()
    {
        Yaw = yaw,
        Pivot = 22.0,
        Squish = 1.0,
        FlipperRaiseL = 0.16,
        FlipperRaiseR = 0.16,
        EyeOpen = 1.0,
        Blush = 0.35
    };
}

internal interface IBeanRenderer : IDisposable
{
    void DrawDirect(IntPtr bgraPixels, int side, SKCanvas canvas, float drawX, float drawY, float unit, int skin, BeanPosture pose, double clock);
}
