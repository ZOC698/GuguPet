using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace GuguPet.CursorPet;

// Pure C# 3D parametric soft-rasterized bean-eyed Gugu penguin companion.
// Sculpted to match the 3-view bean-eyed Gugu turnaround:
//   - Soft-matte charcoal teardrop-domed penguin hood with angled fake eyes & triangular orange beak
//   - Large cream chibi face with glossy warm-espresso vertical-oval bean eyes, rosy blush & tiny smile
//   - Straight bob bangs + 3D outward-flicked cheek hair tufts (visible in front, side, and back views)
//   - Asymmetric cyan-blue & white hairpin clip on viewer's left temple
//   - Metallic silver-grey segmented collar with diagonal silver clasp & hanging O-ring
//   - Plump pear penguin body with egg-shaped white belly, tapered flippers, pointed tail stub & 3-toed orange feet
// Soft-rasterizer architecture inspired by MIT-licensed PawCursor (miniongk/PawCursor).
internal sealed partial class BeanGuguModel : IBeanRenderer
{
    public const int StyleClay = 0;
    public const int StyleParametric = 1;
    public const int StyleCount = 2;

    public static readonly string[] StyleNames =
    {
        "混元粘土 3D（低模）",
        "极简豆豆眼 3D"
    };
    public const int AccessoryNone = 0;
    public const int AccessoryWinterScarf = 1;
    public const int AccessorySantaHat = 2;
    public const int AccessorySummerDrink = 3;
    public const int AccessoryCount = 4;

    public static readonly string[] AccessoryNames =
    {
        "无季节装饰",
        "冬日红围巾",
        "圣诞帽",
        "夏日冰饮"
    };

    public const int SkinClassic = 0;
    public const int SkinMoonlight = 1;
    public const int SkinSakura = 2;
    public const int SkinGlacier = 3;
    public const int SkinCount = 4;

    public static readonly string[] SkinNames =
    {
        "经典咕嘎",
        "月光咕嘎",
        "粉糖咕嘎",
        "冰霜咕嘎"
    };

    private const int ModelWidth = 204;
    private const int ModelHeight = 204;
    private const int OriginX = 102;
    private const int OriginY = 152;

    // Part IDs
    private const byte PartBody = 1;
    private const byte PartHead = 2;
    private const byte PartBeak = 3;
    private const byte PartFlipperL = 4;
    private const byte PartFlipperR = 5;
    private const byte PartFootL = 6;
    private const byte PartFootR = 7;
    private const byte PartCollar = 8;
    private const byte PartClasp = 9;
    private const byte PartTail = 10;
    private const byte PartCookie = 11;
    private const byte PartHairTuft = 12;
    private const byte PartRing = 13;

    private readonly int _w;
    private readonly int _h;
    private readonly int _samples;
    private readonly int _outlineRadius;
    private readonly int _softD;
    private readonly float[] _depth;
    private readonly byte[] _parts;
    private readonly int[] _pixels;
    private readonly int[] _rim;
    private readonly int[] _integral;

    private int _xMin, _xMax, _yMin, _yMax;
    private int _dirtyX0, _dirtyX1, _dirtyY0, _dirtyY1;

    private BeanPosture _p;
    private int _skin;
    private double _clock;

    // Solved 3D transforms & anchors in camera space
    private Basis3 _bodyAxes;
    private Basis3 _headAxes;
    private Vec3 _pivotCenter;
    private Vec3 _bodyCenter;
    private Vec3 _headCenter;
    private Vec3 _collarCenter;
    private Vec3 _claspStart;
    private Vec3 _claspEnd;
    private Vec3 _footLPos;
    private Vec3 _footRPos;
    private Vec3 _flipperLTip;
    private Vec3 _flipperRTip;
    private Vec3 _cookiePos;
    private double _cookieRadius;
    private double _squish;
    private double _wide;

    // Skin palette colors (0xAARRGGBB)
    private int _hoodColor;
    private int _hoodHi;
    private int _hoodLo;
    private int _bellyColor;
    private int _bellyLo;
    private int _skinColor;
    private int _skinLo;
    private int _hairColor;
    private int _hairHi;
    private int _hairLo;
    private int _hairpinColor;
    private int _hairpinHi;
    private int _hairpinEdge;
    private int _beakColor;
    private int _beakHi;
    private int _beakLo;
    private int _metalBase;
    private int _metalHi;
    private int _metalLo;
    private int _metalGroove;
    private int _eyeColor;
    private int _eyeWarm;
    private int _blushColor;
    private int _mouthColor;
    private int _borderColor;
    private int _seamColor;

    public Vec3 HeadScreenPos => _headCenter;
    public Vec3 BodyScreenPos => _bodyCenter;
    public Vec3 FlipperLScreenPos => _flipperLTip;
    public Vec3 FlipperRScreenPos => _flipperRTip;

    public BeanGuguModel(int density)
    {
        _samples = Math.Clamp(density, 1, 3);
        _w = ModelWidth * _samples;
        _h = ModelHeight * _samples;
        _depth = new float[_w * _h];
        _parts = new byte[_w * _h];
        _pixels = new int[_w * _h];
        _integral = new int[_w * _h];
        _outlineRadius = (int)Math.Round(3.0 * _samples);
        _softD = (int)Math.Round(1.75 * _samples);
        _rim = new int[_outlineRadius + 1];
        for (int i = 0; i <= _outlineRadius; i++)
            _rim[i] = (int)Math.Round(Math.Sqrt(_outlineRadius * _outlineRadius - i * i));
        _dirtyX0 = 0;
        _dirtyX1 = -1;
        _dirtyY0 = 0;
        _dirtyY1 = -1;
    }

    public void Dispose()
    {
    }

    private static int Rgb(int hex) => hex | unchecked((int)0xff000000);

    private static int Blend(int a, int b, double f)
    {
        int w = f <= 0 ? 0 : f >= 1 ? 255 : (int)(255.0 * f + 0.5);
        int iw = 255 - w;
        int r = (((a >> 16) & 255) * iw + ((b >> 16) & 255) * w + 127) / 255;
        int g = (((a >> 8) & 255) * iw + ((b >> 8) & 255) * w + 127) / 255;
        int bl = ((a & 255) * iw + (b & 255) * w + 127) / 255;
        return unchecked((int)0xff000000) | (r << 16) | (g << 8) | bl;
    }

    private void LoadPalette()
    {
        _skinColor = Rgb(0xffefe2);
        _skinLo = Rgb(0xeccbb7);
        _bellyColor = Rgb(0xfafafd);
        _bellyLo = Rgb(0xd6dae2);
        _eyeColor = Rgb(0x2f1e1a); // warm dark-espresso bean eyes
        _eyeWarm = Rgb(0x634034);  // soft warm lower bean-eye depth
        _blushColor = Rgb(0xf5928a);
        _mouthColor = Rgb(0xe4747e);
        _metalBase = Rgb(0xaab0ba);
        _metalHi = Rgb(0xeef2f7);
        _metalLo = Rgb(0x646b77);
        _metalGroove = Rgb(0x3a3f4a);

        switch (_skin)
        {
            case SkinMoonlight:
                _hoodColor = Rgb(0xeef1f7);
                _hoodHi = Rgb(0xffffff);
                _hoodLo = Rgb(0xc2cad8);
                _hairColor = Rgb(0x463d42);
                _hairHi = Rgb(0x6d6067);
                _hairLo = Rgb(0x272125);
                _hairpinColor = Rgb(0x52c7f5);
                _hairpinHi = Rgb(0xd2f4ff);
                _hairpinEdge = Rgb(0x236a8a);
                _beakColor = Rgb(0xf2bc54);
                _beakHi = Rgb(0xffe49c);
                _beakLo = Rgb(0xc48622);
                _borderColor = Rgb(0x6c7386);
                _seamColor = Rgb(0x7c8499);
                break;
            case SkinSakura:
                _hoodColor = Rgb(0xea8da8);
                _hoodHi = Rgb(0xffc3d5);
                _hoodLo = Rgb(0xc05e7b);
                _hairColor = Rgb(0x4f383a);
                _hairHi = Rgb(0x78595c);
                _hairLo = Rgb(0x2e1f21);
                _hairpinColor = Rgb(0xffe066);
                _hairpinHi = Rgb(0xfff8cc);
                _hairpinEdge = Rgb(0xa87c18);
                _beakColor = Rgb(0xffaa45);
                _beakHi = Rgb(0xffd58f);
                _beakLo = Rgb(0xd2741a);
                _borderColor = Rgb(0xf8f8f5);
                _seamColor = Rgb(0x9a4862);
                break;
            case SkinGlacier:
                _hoodColor = Rgb(0x549bc9);
                _hoodHi = Rgb(0x92ccf0);
                _hoodLo = Rgb(0x326d96);
                _hairColor = Rgb(0x38333e);
                _hairHi = Rgb(0x5b5466);
                _hairLo = Rgb(0x201d24);
                _hairpinColor = Rgb(0xffe67d);
                _hairpinHi = Rgb(0xfff9d6);
                _hairpinEdge = Rgb(0x997920);
                _beakColor = Rgb(0xf59d25);
                _beakHi = Rgb(0xffce6b);
                _beakLo = Rgb(0xc26c0c);
                _borderColor = Rgb(0xf8f8f5);
                _seamColor = Rgb(0x265475);
                break;
            default: // SkinClassic — soft-matte slate-charcoal plush vinyl from turnaround
                _hoodColor = Rgb(0x33363e);
                _hoodHi = Rgb(0x575c68);
                _hoodLo = Rgb(0x1b1d22);
                _hairColor = Rgb(0x3d322e);
                _hairHi = Rgb(0x66564f);
                _hairLo = Rgb(0x211b19);
                _hairpinColor = Rgb(0x43c1ee);
                _hairpinHi = Rgb(0xc4f2ff);
                _hairpinEdge = Rgb(0x1f6785);
                _beakColor = Rgb(0xf59b23);
                _beakHi = Rgb(0xffcb5e);
                _beakLo = Rgb(0xc46b0e);
                _borderColor = Rgb(0xf8f8f5);
                _seamColor = Rgb(0x1c1e24);
                break;
        }
    }

    private Vec3 Place(Vec3 local) =>
        _pivotCenter + _bodyAxes.Project(local.X * _wide, (local.Y - _p.Pivot) * _squish, local.Z * _wide);

    private void SolveAndBuild()
    {
        _squish = BeanEase.Clamp(_p.Squish, 0.72, 1.32);
        _wide = 1.0 / Math.Sqrt(_squish);
        _bodyAxes = Basis3.Camera.Turn(_p.Yaw, _p.Pitch, _p.Roll);
        _pivotCenter = Basis3.Camera.Transform(_p.Offset + Vec3.UnitY * _p.Pivot);

        // Keep feet & head from clipping under ground plane y = 0
        double minGroundLift = 0.0;
        Vec3 hipsTest = Place(new Vec3(0, 17.5, 0));
        double hipsAlt = hipsTest.Dot(Basis3.Camera.Up) - _p.Offset.Y;
        if (hipsAlt < 13.5) minGroundLift = Math.Max(minGroundLift, 13.5 - hipsAlt);
        Vec3 headTest = Place(new Vec3(0, 50.5, 0.2));
        double headAlt = headTest.Dot(Basis3.Camera.Up) - _p.Offset.Y;
        if (headAlt < 21.0) minGroundLift = Math.Max(minGroundLift, 21.0 - headAlt);
        if (minGroundLift > 0) _pivotCenter += Basis3.Camera.Up * minGroundLift;

        _bodyCenter = Place(new Vec3(0, 20.5, 0.0));

        // 1. Plump pear/egg penguin body (taller & sleeker like turnaround)
        Oval(Place(new Vec3(0, 17.6, 0.0)), _bodyAxes, 16.4 * _wide, 14.8 * _squish, 15.6 * _wide, PartBody);
        Oval(Place(new Vec3(0, 27.0, 0.0)), _bodyAxes, 13.8 * _wide, 11.4 * _squish, 13.4 * _wide, PartBody);

        // 2. Cute pointed penguin tail stub at lower back
        double tailX = Math.Sin(_p.TailWag) * 2.1;
        var tailAxes = _bodyAxes.Turn(Math.Sin(_p.TailWag) * 0.20, -0.52, 0);
        Oval(Place(new Vec3(tailX, 13.0, -14.8)), tailAxes, 4.4 * _wide, 3.6 * _squish, 6.2 * _wide, PartTail);
        Ball(Place(new Vec3(tailX * 1.1, 12.2, -18.0)), (float)(2.4 * _wide), PartTail);

        // 3. 3-toed orange webbed penguin feet
        BuildFoot(isLeft: true, _p.FootOffsetL, _p.FootPitchL);
        BuildFoot(isLeft: false, _p.FootOffsetR, _p.FootPitchR);

        // 4. Tapered plush penguin flipper arms
        BuildFlipper(isLeft: true, _p.FlipperRaiseL, _p.FlipperSwingL);
        BuildFlipper(isLeft: false, _p.FlipperRaiseR, _p.FlipperSwingR);

        // 5. Metallic silver-grey tactical collar + diagonal clasp + O-ring
        BuildCollar();

        // 6. Gently domed teardrop penguin hood (Smooth-Max fused lower + upper peak!)
        _headAxes = _bodyAxes.Turn(_p.Look.X, _p.Look.Y, _p.Look.Z);
        _headCenter = Place(new Vec3(0, 50.8, 0.2));
        // Lower chubby hood wrapping cheeks (plus lower-back drape cleanly covering rear collar)
        Oval(_headCenter, _headAxes, 22.8, 18.8, 21.6, PartHead);
        Oval(_headCenter + _headAxes.Project(0, -4.5, -5.5), _headAxes, 20.5, 14.5, 16.5, PartHead);
        // Upper gently peaked penguin dome (Smooth-Max fused into PartHead!)
        Oval(_headCenter + _headAxes.Project(0, 8.8, -0.8), _headAxes, 16.8, 14.6, 17.2, PartHead);

        // 7. 3D bob hair locks & outward-flicked side/back tufts peeking under the penguin hood!
        BuildHairTufts();

        // 8. Sculpted curved triangular orange penguin beak on top-front of hood
        BuildBeak();

        // 9. Optional 3D held chocolate-chip cookie (during left-drag)
        _cookieRadius = 8.5 * BeanEase.Clamp01(_p.CookieAmount);
        if (_cookieRadius > 1.2)
        {
            _cookiePos = Place(new Vec3(0, 20.5 + _p.CookieTossHeight, 19.6 - _p.CookieTossHeight * 0.16));
            var cookieAxes = _bodyAxes.Turn(_p.CookieSpin * 0.3, 0.35, _p.CookieSpin);
            Oval(_cookiePos, cookieAxes, _cookieRadius, _cookieRadius * 0.88, _cookieRadius * 0.42, PartCookie);
        }
    }

    private void BuildFoot(bool isLeft, Vec3 offset, double pitch)
    {
        double sign = isLeft ? 1.0 : -1.0;
        byte part = isLeft ? PartFootL : PartFootR;
        Vec3 baseLocal = new Vec3(sign * 7.6, 2.7, 2.0) + offset;
        Vec3 heelPos = Place(baseLocal);
        if (isLeft) _footLPos = heelPos; else _footRPos = heelPos;

        // Plump heel/ankle pad
        var footAxes = _bodyAxes.Turn(sign * 0.16, pitch, 0);
        Oval(heelPos, footAxes, 4.4 * _wide, 2.8 * _squish, 5.2 * _wide, part);

        // Three cute fanned webbed toes (-26 deg, 0 deg, +26 deg) fused seamlessly!
        double[] toeAngles = { -0.44, 0.0, 0.44 };
        double[] toeLens = { 5.4, 6.2, 5.4 };
        for (int t = 0; t < 3; t++)
        {
            double ang = sign * 0.14 + toeAngles[t];
            var toeAxes = _bodyAxes.Turn(ang, pitch, 0);
            Vec3 toeLocal = baseLocal + new Vec3(Math.Sin(ang) * toeLens[t], -0.25, Math.Cos(ang) * toeLens[t]);
            Oval(Place(toeLocal), toeAxes, 2.25 * _wide, 2.05 * _squish, 3.6 * _wide, part);
        }
    }

    private void BuildFlipper(bool isLeft, double raise, double swing)
    {
        double sign = isLeft ? 1.0 : -1.0;
        Vec3 shoulderLocal = new(sign * 13.0, 28.8, 0.2);
        Vec3 shoulder = Place(shoulderLocal);

        double elevAngle = -1.26 + raise * 1.56;
        double outHoriz = Math.Cos(elevAngle);
        double outVert = Math.Sin(elevAngle);
        double fwd = Math.Sin(swing) * 0.92;
        Vec3 dirLocal = new(
            sign * Math.Max(0.22, outHoriz * (1.0 - Math.Abs(fwd) * 0.35)),
            outVert,
            fwd);
        dirLocal = dirLocal.Unit(new Vec3(sign * 0.3, -0.95, 0));

        double len = 15.2;
        Vec3 tip = Place(shoulderLocal + dirLocal * len);
        if (isLeft) _flipperLTip = tip; else _flipperRTip = tip;

        byte part = isLeft ? PartFlipperL : PartFlipperR;
        const int steps = 7;
        for (int i = 0; i <= steps; i++)
        {
            double u = i / (double)steps;
            Vec3 q = Vec3.Mix(shoulder, tip, u);
            q += _bodyAxes.Side * (sign * Math.Sin(u * Math.PI) * 0.9);
            float r = (float)(4.8 - 1.75 * u + Math.Sin(u * Math.PI) * 0.75);
            Ball(q, r, part);
        }
    }

    private void BuildCollar()
    {
        // Sleek segmented metallic collar wrapping snugly around the front/sides of the neck (draped neatly by back hood)
        _collarCenter = Place(new Vec3(0, 34.6, 1.8));
        const int segs = 20;
        for (int i = 0; i < segs; i++)
        {
            double ang = i * BeanEase.Tau / segs;
            Vec3 local = new(Math.Sin(ang) * 12.2, 34.6, 1.8 + Math.Cos(ang) * 11.6);
            var segAxes = _bodyAxes.Turn(ang, 0, 0);
            Oval(Place(local), segAxes, 2.65 * _wide, 2.25 * _squish, 2.25 * _wide, PartCollar);
        }

        // Small hanging silver O-ring centered right under the collar front
        double ringSwingX = _p.ScarfSwing * 2.2;
        double ringLiftZ = _p.ScarfLift * 2.0;
        Vec3 ringCenterLocal = new(ringSwingX * 0.6, 29.4 + _p.ScarfLift * 1.4, 14.8 + ringLiftZ);
        const int ringDots = 12;
        for (int i = 0; i < ringDots; i++)
        {
            double a = i * BeanEase.Tau / ringDots;
            Vec3 pt = ringCenterLocal + new Vec3(Math.Cos(a) * 2.55, Math.Sin(a) * 2.55, 0);
            Ball(Place(pt), 0.92f, PartRing);
        }

        // Iconic diagonal metallic clasp bar (top-center -> down-right on viewer's right!)
        Vec3 claspStartLocal = new(-0.5 + ringSwingX * 0.4, 34.2, 15.1 + ringLiftZ * 0.5);
        Vec3 claspEndLocal = new(7.8 + ringSwingX * 1.1, 27.0 + _p.ScarfLift * 2.2, 15.6 + ringLiftZ);
        _claspStart = Place(claspStartLocal);
        _claspEnd = Place(claspEndLocal);
        const int claspSteps = 8;
        for (int i = 0; i <= claspSteps; i++)
        {
            double u = i / (double)claspSteps;
            Vec3 pt = Vec3.Mix(_claspStart, _claspEnd, u);
            Ball(pt, 1.98f, PartClasp);
        }
    }

    private void BuildHairTufts()
    {
        // Smooth tapered dark-brown bob hair strands + delicate outward-flicked wing tips
        for (int s = -1; s <= 1; s += 2)
        {
            // 1. Sleek outward-flicked cheek wing tip poking cleanly past the side of the hood
            Vec3 f0 = _headCenter + _headAxes.Project(s * 18.2, -5.8, 3.0);
            Vec3 f1 = _headCenter + _headAxes.Project(s * 22.0, -7.2, 2.0);
            Vec3 f2 = _headCenter + _headAxes.Project(s * 25.4, -7.4, 0.8);
            DrawHairStrand(f0, f1, f2, 3.1f, 0.95f);

            // 2. Lower bob hair lock hanging neatly below the cheek rim
            Vec3 d0 = _headCenter + _headAxes.Project(s * 17.0, -9.2, 4.2);
            Vec3 d1 = _headCenter + _headAxes.Project(s * 19.6, -13.2, 2.4);
            Vec3 d2 = _headCenter + _headAxes.Project(s * 21.2, -16.4, 1.2);
            DrawHairStrand(d0, d1, d2, 3.0f, 0.95f);

            // 3. Delicate back-lower peeking bob wisp under the hood edge
            Vec3 b0 = _headCenter + _headAxes.Project(s * 17.6, -10.8, -3.5);
            Vec3 b1 = _headCenter + _headAxes.Project(s * 19.2, -14.4, -5.4);
            Vec3 b2 = _headCenter + _headAxes.Project(s * 18.8, -16.8, -6.5);
            DrawHairStrand(b0, b1, b2, 2.75f, 0.9f);
        }
    }

    private void DrawHairStrand(Vec3 p0, Vec3 p1, Vec3 p2, float rStart, float rEnd)
    {
        const int steps = 6;
        for (int i = 0; i <= steps; i++)
        {
            double u = i / (double)steps;
            double iu = 1.0 - u;
            Vec3 pt = p0 * (iu * iu) + p1 * (2.0 * iu * u) + p2 * (u * u);
            float r = (float)(rStart * (1.0 - u) + rEnd * u);
            Ball(pt, r, PartHairTuft);
        }
    }

    private void BuildBeak()
    {
        // Sculpted curved triangular orange penguin beak perched cleanly above the bangs
        var beakAxes = _headAxes.Turn(0, 0.24, 0);
        Oval(_headCenter + _headAxes.Project(0, 14.0, 17.5), beakAxes, 6.2, 3.2, 4.8, PartBeak);
        Oval(_headCenter + _headAxes.Project(0, 12.9, 20.8), beakAxes, 4.1, 2.3, 4.0, PartBeak);
        Oval(_headCenter + _headAxes.Project(0, 11.8, 23.6), beakAxes, 2.0, 1.4, 2.5, PartBeak);
    }

    // --- Fast Unsafe 3D Soft-Rasterizer ---

    private unsafe void Clear()
    {
        if (_dirtyX1 >= _dirtyX0 && _dirtyY1 >= _dirtyY0)
        {
            int x0 = Math.Max(0, _dirtyX0);
            int x1 = Math.Min(_w - 1, _dirtyX1);
            int y0 = Math.Max(0, _dirtyY0);
            int y1 = Math.Min(_h - 1, _dirtyY1);
            int rowSpan = x1 - x0 + 1;
            fixed (byte* pParts = _parts)
            fixed (int* pPix = _pixels)
            {
                for (int y = y0; y <= y1; y++)
                {
                    int off = y * _w + x0;
                    byte* bp = pParts + off;
                    int* ip = pPix + off;
                    int n = rowSpan;
                    while (n >= 8)
                    {
                        *(long*)bp = 0;
                        bp += 8;
                        ip[0] = 0; ip[1] = 0; ip[2] = 0; ip[3] = 0;
                        ip[4] = 0; ip[5] = 0; ip[6] = 0; ip[7] = 0;
                        ip += 8;
                        n -= 8;
                    }
                    while (n-- > 0)
                    {
                        *bp++ = 0;
                        *ip++ = 0;
                    }
                }
            }
        }

        _xMin = _w;
        _yMin = _h;
        _xMax = 0;
        _yMax = 0;
    }

    private void Oval(Vec3 center, Basis3 axes, double a, double b, double c, byte part)
    {
        double ia = 1.0 / a, ib = 1.0 / b, ic = 1.0 / c;
        Vec3 u = axes.Side * ia, v = axes.Up * ib, q = axes.Forward * ic;
        float xx = (float)(u.X * u.X + v.X * v.X + q.X * q.X);
        float yy = (float)(u.Y * u.Y + v.Y * v.Y + q.Y * q.Y);
        float zz = (float)(u.Z * u.Z + v.Z * v.Z + q.Z * q.Z);
        float izz = 1f / zz;
        float xy = (float)(u.X * u.Y + v.X * v.Y + q.X * q.Y);
        float xz = (float)(u.X * u.Z + v.X * v.Z + q.X * q.Z);
        float yz = (float)(u.Y * u.Z + v.Y * v.Z + q.Y * q.Z);
        Span(center, (float)Math.Max(a, Math.Max(b, c)), part,
            xx - xz * xz * izz, yy - yz * yz * izz, 2f * (xy - xz * yz * izz), -xz * izz, -yz * izz, izz);
    }

    private void Ball(Vec3 center, float size, byte part)
    {
        float k = size * size;
        Span(center, size, part, 1f / k, 1f / k, 0f, 0f, 0f, k);
    }

    private static float GetFuseK(byte a, byte b)
    {
        if (a == PartHead && b == PartHead) return 6.2f; // silky teardrop dome fusion!
        if (a == PartBeak && b == PartBeak) return 2.8f; // crisp smooth triangular beak!
        if (a == PartHairTuft && b == PartHairTuft) return 2.4f; // sleek smooth hair strands!
        if ((a == PartFootL && b == PartFootL) || (a == PartFootR && b == PartFootR)) return 1.8f; // 3 webbed toes!
        if (a == PartBody && (b is PartFlipperL or PartFlipperR or PartTail or PartBody)) return 5.2f;
        if (b == PartBody && (a is PartFlipperL or PartFlipperR or PartTail)) return 5.2f;
        return 0f;
    }

    private unsafe void Span(Vec3 center, float r, byte part, float xx, float yy, float xy, float zx, float zy, float zz)
    {
        float cx = (float)((center.X + OriginX) * _samples - 0.5f);
        float cy = (float)((center.Y + OriginY) * _samples - 0.5f);
        int x0 = Math.Max(_outlineRadius + 1, (int)(cx - r * _samples));
        int x1 = Math.Min(_w - _outlineRadius - 2, (int)(cx + r * _samples));
        int y0 = Math.Max(_outlineRadius + 1, (int)(cy - r * _samples));
        int y1 = Math.Min(_h - _outlineRadius - 2, (int)(cy + r * _samples));
        if (x0 > x1 || y0 > y1) return;

        if (x0 < _xMin) _xMin = x0;
        if (x1 > _xMax) _xMax = x1;
        if (y0 < _yMin) _yMin = y0;
        if (y1 > _yMax) _yMax = y1;

        float k = 1f / _samples;
        float rZ = (float)Math.Sqrt(zz);
        float cz = (float)center.Z;
        float inv2xx = 0.5f / xx;
        float fourXX = 4f * xx;
        bool mayFuse = part is PartBody or PartHead or PartBeak or PartHairTuft or PartFlipperL or PartFlipperR or PartTail or PartFootL or PartFootR;

        fixed (byte* pParts = _parts)
        fixed (float* pDepth = _depth)
        {
            if (!mayFuse)
            {
                for (int y = y0; y <= y1; y++)
                {
                    float dy = (y - cy) * k;
                    float line = 1f - yy * dy * dy;
                    float skew = dy * xy;
                    float disc = skew * skew + fourXX * line;
                    if (disc <= 0f) continue;
                    float half = (float)Math.Sqrt(disc) * inv2xx;
                    float mid = -skew * inv2xx;
                    int rx0 = Math.Max(x0, (int)Math.Ceiling(cx + (mid - half) * _samples));
                    int rx1 = Math.Min(x1, (int)Math.Floor(cx + (mid + half) * _samples));
                    if (rx0 > rx1) continue;

                    float z0 = cz + dy * zy;
                    int row = y * _w;
                    byte* bp = pParts + row + rx0;
                    float* dp = pDepth + row + rx0;
                    float dx = (rx0 - cx) * k;
                    for (int x = rx0; x <= rx1; x++, dx += k, bp++, dp++)
                    {
                        float inside = line - dx * (xx * dx + skew);
                        if (inside <= 0f) continue;
                        float zBase = z0 + dx * zx;
                        byte old = *bp;
                        if (old != 0 && zBase + rZ <= *dp) continue;
                        float z = zBase + (float)Math.Sqrt(inside * zz);
                        if (old != 0 && z <= *dp) continue;
                        *bp = part;
                        *dp = z;
                    }
                }
            }
            else
            {
                for (int y = y0; y <= y1; y++)
                {
                    float dy = (y - cy) * k;
                    float line = 1f - yy * dy * dy;
                    float skew = dy * xy;
                    float disc = skew * skew + fourXX * line;
                    if (disc <= 0f) continue;
                    float half = (float)Math.Sqrt(disc) * inv2xx;
                    float mid = -skew * inv2xx;
                    int rx0 = Math.Max(x0, (int)Math.Ceiling(cx + (mid - half) * _samples));
                    int rx1 = Math.Min(x1, (int)Math.Floor(cx + (mid + half) * _samples));
                    if (rx0 > rx1) continue;

                    float z0 = cz + dy * zy;
                    int row = y * _w;
                    byte* bp = pParts + row + rx0;
                    float* dp = pDepth + row + rx0;
                    float dx = (rx0 - cx) * k;
                    for (int x = rx0; x <= rx1; x++, dx += k, bp++, dp++)
                    {
                        float inside = line - dx * (xx * dx + skew);
                        if (inside <= 0f) continue;
                        float zBase = z0 + dx * zx;
                        byte old = *bp;
                        if (old != 0)
                        {
                            float zOld = *dp;
                            float fuseK = GetFuseK(part, old);
                            if (zBase + rZ <= (fuseK > 0f ? zOld - fuseK : zOld)) continue;
                            float z = zBase + (float)Math.Sqrt(inside * zz);
                            if (fuseK > 0f)
                            {
                                float diff = z - zOld;
                                float adiff = diff < 0 ? -diff : diff;
                                if (adiff < fuseK)
                                {
                                    float f = (fuseK - adiff) / fuseK;
                                    *dp = (diff > 0 ? z : zOld) + f * f * (fuseK * 0.25f);
                                    if (diff > 0) *bp = part;
                                    continue;
                                }
                            }
                            if (z <= zOld) continue;
                            *bp = part;
                            *dp = z;
                        }
                        else
                        {
                            *bp = part;
                            *dp = zBase + (float)Math.Sqrt(inside * zz);
                        }
                    }
                }
            }
        }
    }

    private unsafe void Soften()
    {
        int d = _softD;
        int left = Math.Max(0, _xMin - d - 1);
        int right = Math.Min(_w - 1, _xMax + d);
        int top = Math.Max(0, _yMin - d - 1);
        int bottom = Math.Min(_h - 1, _yMax + d);
        int fullArea = (2 * d + 1) * (2 * d + 1);
        int low = (int)(0.472 * fullArea);
        int up = _w * (d + 1);
        int down = _w * d;

        fixed (byte* pParts = _parts)
        fixed (float* pDepth = _depth)
        fixed (int* pInt = _integral)
        {
            int* topRow = pInt + top * _w + left;
            for (int c = right - left + 1; c > 0; c--) *topRow++ = 0;

            for (int y = top + 1; y <= bottom; y++)
            {
                int sum = 0;
                int rowOff = y * _w;
                int* cur = pInt + rowOff + left;
                int* prev = cur - _w;
                byte* bp = pParts + rowOff + left + 1;
                *cur++ = 0;
                prev++;
                for (int x = left + 1; x <= right; x++, cur++, prev++, bp++)
                {
                    if (*bp != 0) sum++;
                    *cur = sum + *prev;
                }
            }

            for (int y = _yMin; y <= _yMax; y++)
            {
                int row = y * _w;
                for (int x = _xMin, i = row + _xMin; x <= _xMax; x++, i++)
                {
                    int score = pInt[i + down + d] - pInt[i + down - d - 1] - pInt[i - up + d] + pInt[i - up - d - 1];
                    if (score == fullArea && pParts[i] != 0) continue;
                    if (score < low)
                    {
                        pParts[i] = 0;
                        continue;
                    }
                    if (pParts[i] != 0) continue;
                    for (int n = 1; n <= d; n++)
                    {
                        int j = pParts[i + n] != 0 ? i + n
                              : pParts[i + _w * n] != 0 ? i + _w * n
                              : pParts[i - n] != 0 ? i - n
                              : i - _w * n;
                        if (pParts[j] == 0) continue;
                        pParts[i] = pParts[j];
                        pDepth[i] = pDepth[j];
                        break;
                    }
                }
            }
        }
    }

    private unsafe void Outline(int color)
    {
        fixed (byte* pParts = _parts)
        fixed (int* pPix = _pixels)
        {
            for (int y = _yMin; y <= _yMax; y++)
            {
                int row = y * _w;
                byte* pr = pParts + row;
                for (int x = _xMin; x <= _xMax;)
                {
                    if (pr[x] == 0)
                    {
                        x++;
                        continue;
                    }
                    int lo = x;
                    while (x <= _xMax && pr[x] != 0) x++;
                    for (int j = -_outlineRadius; j <= _outlineRadius; j++)
                    {
                        int d = _rim[j < 0 ? -j : j];
                        int* dst = pPix + row + j * _w + lo - d;
                        int* end = pPix + row + j * _w + x + d;
                        while (dst < end) *dst++ = color;
                    }
                }
            }
        }
    }

    // --- Shading & Facial Features ---

    private int ShadeHood(int baseColor, double shade) =>
        shade > 0
            ? Blend(baseColor, _hoodHi, shade * 0.46)
            : Blend(baseColor, _hoodLo, -shade * 0.30);

    private int ShadeHair(double shade) =>
        shade > 0
            ? Blend(_hairColor, _hairHi, shade * 0.44)
            : Blend(_hairColor, _hairLo, -shade * 0.32);

    private int ShadeBelly(double shade) =>
        shade > 0
            ? Blend(_bellyColor, Rgb(0xffffff), shade * 0.24)
            : Blend(_bellyColor, _bellyLo, -shade * 0.32);

    private int ShadeBeak(double shade) =>
        shade > 0
            ? Blend(_beakColor, _beakHi, shade * 0.46)
            : Blend(_beakColor, _beakLo, -shade * 0.34);

    private int ShadeBody(double qx, double qy, double qz, double shade)
    {
        Vec3 rel = new(qx - _bodyCenter.X, qy - _bodyCenter.Y, qz - _bodyCenter.Z);
        double lx = rel.Dot(_bodyAxes.Side) / _wide;
        double ly = rel.Dot(_bodyAxes.Up) / _squish;
        double lz = rel.Dot(_bodyAxes.Forward) / _wide;

        // Large plump egg-shaped white penguin belly matching turnaround
        if (lz > 1.8)
        {
            double eggWidth = 11.4 * (1.0 - 0.14 * BeanEase.Clamp((ly - 1.0) / 14.0, -0.5, 1.0));
            double nx = lx / eggWidth;
            double ny = (ly + 1.0) / 13.0;
            double d = nx * nx + ny * ny;
            if (d < 1.0)
            {
                double edge = BeanEase.Ramp(d, 0.87, 1.0);
                int belly = ShadeBelly(shade);
                if (edge > 0.01)
                    return Blend(belly, ShadeHood(_hoodColor, shade), edge);
                return belly;
            }
        }

        return ShadeHood(_hoodColor, shade);
    }

    private int ShadeCollar(double qx, double qy, double qz, byte id, double shade)
    {
        // Metallic silver-grey specular shading
        int col = shade > 0.16
            ? Blend(_metalBase, _metalHi, BeanEase.Clamp01((shade - 0.05) * 1.45))
            : shade > 0
                ? Blend(_metalBase, _metalHi, shade * 0.55)
                : Blend(_metalBase, _metalLo, -shade * 0.65);

        if (id == PartCollar)
        {
            Vec3 rel = new(qx - _collarCenter.X, qy - _collarCenter.Y, qz - _collarCenter.Z);
            double lx = rel.Dot(_bodyAxes.Side);
            double ly = rel.Dot(_bodyAxes.Up);
            double lz = rel.Dot(_bodyAxes.Forward);
            double ang = Math.Atan2(lx, lz);
            // Segmented dark mechanical notches around the collar + central horizontal groove
            double seg = Math.Abs(Math.Sin(ang * 6.0));
            if (Math.Abs(ly) < 0.72 || seg > 0.94)
                col = Blend(col, _metalGroove, 0.78);
        }
        else if (id == PartClasp)
        {
            // Dark recessed center slot along the diagonal silver clasp bar!
            Vec3 axis = (_claspEnd - _claspStart);
            double lenSq = Math.Max(1.0, axis.LengthSquared);
            Vec3 rel = new(qx - _claspStart.X, qy - _claspStart.Y, qz - _claspStart.Z);
            double t = rel.Dot(axis) / lenSq;
            if (t > 0.16 && t < 0.84)
            {
                Vec3 closest = _claspStart + axis * t;
                double dx = qx - closest.X, dy = qy - closest.Y;
                if (dx * dx + dy * dy < 0.58)
                    col = _metalGroove;
            }
        }

        return col;
    }

    private int ShadeCookie(double qx, double qy, double qz, double shade)
    {
        double invR = 1.0 / Math.Max(1.0, _cookieRadius);
        double rx = (qx - _cookiePos.X) * invR;
        double ry = (qy - _cookiePos.Y) * invR;
        double rz = (qz - _cookiePos.Z) * invR;
        double lx = rx * _bodyAxes.Side.X + ry * _bodyAxes.Side.Y + rz * _bodyAxes.Side.Z;
        double ly = rx * _bodyAxes.Up.X + ry * _bodyAxes.Up.Y + rz * _bodyAxes.Up.Z;

        double ca = Math.Cos(_p.CookieSpin), sa = Math.Sin(_p.CookieSpin);
        double cx = lx * ca - ly * sa;
        double cy = lx * sa + ly * ca;

        int col = Rgb(0xe2a858);
        double r2 = cx * cx + cy * cy;
        if (r2 > 0.65) col = Blend(col, Rgb(0xc48234), BeanEase.Ramp(r2, 0.65, 1.0) * 0.65);

        double[] chipX = { -0.35, 0.34, 0.02, -0.28, 0.32 };
        double[] chipY = { 0.28, 0.30, -0.04, -0.34, -0.32 };
        for (int i = 0; i < chipX.Length; i++)
        {
            double dx = cx - chipX[i], dy = cy - chipY[i];
            if (dx * dx + dy * dy < 0.028)
            {
                col = Rgb(0x4a2c1c);
                break;
            }
        }

        return shade > 0
            ? Blend(col, Rgb(0xffe4b3), shade * 0.38)
            : Blend(col, Rgb(0x8a5422), -shade * 0.32);
    }

    private int ShadeHead(double qx, double qy, double qz, double shade)
    {
        Vec3 rel = new(qx - _headCenter.X, qy - _headCenter.Y, qz - _headCenter.Z);
        double tx = rel.Dot(_headAxes.Side);
        double ty = rel.Dot(_headAxes.Up);
        double tz = rel.Dot(_headAxes.Forward);

        // 1. Slightly tilted oval fake penguin eyes on the upper domed hood flanking the orange beak!
        if (tz > 4.5 && ty > 11.2)
        {
            double ex = Math.Abs(tx) - 8.4;
            double ey = ty - 17.0;
            // Tilt outward by ~26 degrees matching turnaround
            double ca = 0.898, sa = 0.438;
            double rx = ex * ca + ey * sa;
            double ry = -ex * sa + ey * ca;
            double oval = (rx * rx) / (2.9 * 2.9) + (ry * ry) / (4.0 * 4.0);
            if (oval < 1.0)
            {
                double px = (rx + 0.2) / 1.45;
                double py = (ry + 0.2) / 2.05;
                if (px * px + py * py < 1.0)
                    return Rgb(0x1b1c22);
                return Blend(Rgb(0xfafafd), _bellyLo, Math.Max(0, -shade * 0.22));
            }
        }

        // 2. Signature Asymmetric Cyan-Blue & White Hairpin on viewer's LEFT temple (tx < 0)
        if (tz > 3.5 && tx < -7.0 && tx > -19.5 && ty > 0.0 && ty < 13.0)
        {
            int clipCol = ShadeAsymmetricHairpin(tx, ty);
            if (clipCol != 0) return clipCol;
        }

        // 3. Large curved penguin hood opening revealing Gugu's chibi face & straight bob bangs
        if (tz > 3.5)
        {
            double fx = tx / 17.0;
            double fy = (ty + 3.0) / 14.8;
            double openDist = fx * fx + fy * fy;
            if (openDist < 1.0)
            {
                double rimShade = BeanEase.Ramp(openDist, 0.84, 1.0);

                // Straight bob bangs across forehead with two subtle cute air-bang parting notches + sleek side locks
                double notchL = Math.Exp(-Math.Pow((tx + 5.6) / 1.05, 2)) * 2.2;
                double notchR = Math.Exp(-Math.Pow((tx - 6.0) / 1.05, 2)) * 2.0;
                double bangEdge = 2.45
                    + notchL + notchR
                    - 0.35 * Math.Cos(tx * 0.45)
                    + (Math.Abs(tx) > 11.6 ? -11.5 * BeanEase.Ramp(Math.Abs(tx), 11.6, 15.4) : 0.0);

                bool isBangs = ty > bangEdge;
                if (isBangs)
                {
                    int hair = ShadeHair(shade);
                    double sheenY = 6.0 - 0.015 * tx * tx;
                    double sheenDist = Math.Abs(ty - sheenY);
                    if (sheenDist < 1.4 && Math.Abs(tx) < 11.5)
                        hair = Blend(hair, _hairHi, (1.0 - sheenDist / 1.4) * 0.42);

                    double strand = Math.Abs(Math.Sin(tx * 0.72));
                    if (strand > 0.94 && ty < 8.0)
                        hair = Blend(hair, _hairLo, 0.35);

                    return rimShade > 0.01 ? Blend(hair, ShadeHood(_hoodColor, shade), rimShade) : hair;
                }

                // Smooth warm peach-cream chibi face skin
                int faceCol = shade > 0
                    ? Blend(_skinColor, Rgb(0xffffff), shade * 0.18)
                    : Blend(_skinColor, _skinLo, -shade * 0.34);

                double bangShadow = BeanEase.Ramp(bangEdge - ty, 1.35, 0.0);
                if (bangShadow > 0.01)
                    faceCol = Blend(faceCol, _skinLo, bangShadow * 0.32);

                double blushStrength = _p.Deadpan > 0.35
                    ? 0.0
                    : BeanEase.Clamp01(_p.Blush + _p.Happy * 0.42 + _p.Laugh * 0.48 + _p.Pout * 0.65 + _p.Whimper * 0.45);
                if (blushStrength > 0.02)
                {
                    double blushRx = _p.Pout > 0.35 ? 4.4 : 3.4;
                    double blushRy = _p.Pout > 0.35 ? 2.8 : 1.85;
                    double bx = (Math.Abs(tx) - (_p.Pout > 0.35 ? 9.4 : 10.1)) / blushRx;
                    double by = (ty + 7.4) / blushRy;
                    double bd = bx * bx + by * by;
                    if (bd < 1.0)
                    {
                        double k = (1.0 - bd) * (1.0 - bd) * blushStrength * (_p.Pout > 0.35 ? 0.78 : 0.56);
                        faceCol = Blend(faceCol, _blushColor, k);
                    }
                }

                // Expressive eyebrows peeking below bangs (angry V-brows for Pout, sad / \ for Whimper)
                if (_p.Pout > 0.35 && Math.Abs(ty - 0.6) < 2.1)
                {
                    double browU = Math.Abs(tx) - 6.6;
                    double targetY = 0.7 + browU * 0.34; // slopes down inward toward nose
                    if (Math.Abs(browU) < 2.6 && Math.Abs(ty - targetY) < 0.56)
                        faceCol = _eyeColor;
                }
                else if (_p.Whimper > 0.35 && Math.Abs(ty - 0.8) < 2.1)
                {
                    double browU = Math.Abs(tx) - 6.6;
                    double targetY = 1.0 - browU * 0.32; // slopes down outward (sad!)
                    if (Math.Abs(browU) < 2.4 && Math.Abs(ty - targetY) < 0.50)
                        faceCol = _eyeColor;
                }
                else if (_p.Dizzy < 0.2 && _p.Squeeze < 0.3 && _p.Deadpan < 0.3 && Math.Abs(ty - 1.2) < 0.75)
                {
                    double browX = Math.Abs(tx) - 6.8;
                    if (Math.Abs(browX) < 1.8 && Math.Abs(ty - (1.3 - browX * browX * 0.06)) < 0.38)
                        faceCol = Blend(faceCol, _hairColor, 0.52);
                }

                // --- Glossy Plump Vertical-Oval Bean Eyes (豆豆眼) ---
                double gazeShiftX = BeanEase.Clamp(_p.GazeX, -1, 1) * 1.45;
                double gazeShiftY = BeanEase.Clamp(_p.GazeY, -1, 1) * 0.90;
                double eyeCenterX = (tx >= 0 ? 6.6 : -6.6) + gazeShiftX;
                double eyeCenterY = -3.7 + gazeShiftY;
                double eu = tx - eyeCenterX;
                double ev = ty - eyeCenterY;

                if (Math.Abs(eu) < 4.9 && Math.Abs(ev) < 5.4)
                {
                    int eyePixel = ShadeBeanEye(eu, ev, tx >= 0);
                    if (eyePixel != 0)
                        faceCol = eyePixel;
                }

                // --- Cute Tiny Centered Smile / Open Mouth ---
                double mx = tx - gazeShiftX * 0.35;
                double my = ty + 8.8;
                if (Math.Abs(mx) < 4.4 && Math.Abs(my) < 3.6)
                {
                    int mouthPixel = ShadeMouth(mx, my);
                    if (mouthPixel != 0)
                        faceCol = mouthPixel;
                }

                return rimShade > 0.01 ? Blend(faceCol, ShadeHood(_hoodColor, shade), rimShade) : faceCol;
            }
        }

        return ShadeHood(_hoodColor, shade);
    }

    private int ShadeAsymmetricHairpin(double tx, double ty)
    {
        // Local coordinates centered on viewer-left upper temple clip (-13.0, 6.2)
        double x = tx + 13.0;
        double y = ty - 6.2;

        // 1. Main cyan-blue rounded clip bar tilted '\' (top-left (-0.42,+0.91) to bottom-right (+0.42,-0.91))
        double u1 = x * 0.42 - y * 0.91;
        double v1 = x * 0.91 + y * 0.42;
        double du1 = Math.Max(0, Math.Abs(u1) - 3.6);
        double d1 = Math.Sqrt(du1 * du1 + v1 * v1);
        if (d1 < 1.28)
        {
            if (d1 > 0.92) return _hairpinEdge;
            if (Math.Abs(u1) < 2.2 && Math.Abs(v1) < 0.30) return _hairpinEdge;
            return v1 > 0.22 ? _hairpinHi : _hairpinColor;
        }

        // 2. Shorter white crossing clip bar sticking out on the left side tilted '/' (angle ~+32 deg)
        double wx = x + 1.5;
        double wy = y + 0.8;
        double u2 = wx * 0.85 + wy * 0.52;
        double v2 = -wx * 0.52 + wy * 0.85;
        double du2 = Math.Max(0, Math.Abs(u2) - 2.1);
        double d2 = Math.Sqrt(du2 * du2 + v2 * v2);
        if (d2 < 0.92)
        {
            if (d2 > 0.65) return Rgb(0x7c8696);
            return Rgb(0xf7f9fc);
        }

        return 0;
    }

    private int ShadeBeanEye(double u, double v, bool isRightViewerSide)
    {
        // 0a. Comical Deadpan Dots (flat matte pure black round dots, zero shine!)
        if (_p.Deadpan > 0.35)
        {
            double d2 = u * u + (v + 0.3) * (v + 0.3);
            return d2 < 2.25 * 2.25 ? _eyeColor : 0;
        }

        // 0b. Angry Pouting half-lidded glaring eyes (slanted flat top lid + sclera + iris)
        if (_p.Pout > 0.35)
        {
            double sx = isRightViewerSide ? u : -u;
            double lidY = 0.35 + sx * 0.26;
            if (v > lidY)
            {
                return Math.Abs(v - lidY) < 0.65 && Math.Abs(u) < 3.1 ? _eyeColor : 0;
            }
            double ellP = (u * u) / (3.0 * 3.0) + ((v + 0.8) * (v + 0.8)) / (2.5 * 2.5);
            if (ellP < 1.0)
            {
                if (Math.Abs(v - lidY) < 0.55) return _eyeColor;
                double id2 = u * u + (v + 0.7) * (v + 0.7);
                if (id2 < 1.75 * 1.75)
                    return (u + 0.55) * (u + 0.55) + (v + 0.1) * (v + 0.1) < 0.38 ? Rgb(0xffffff) : _eyeColor;
                return Rgb(0xfaf8f5);
            }
            return 0;
        }

        // 0c. Teary-Eyed Whimpering (watery shimmering blue-white tear pool + cheek teardrop!)
        if (_p.Whimper > 0.35)
        {
            double rxW = 2.95, ryW = 4.05;
            double ellW = (u * u) / (rxW * rxW) + (v * v) / (ryW * ryW);
            if (ellW < 1.0)
            {
                double gx = (u + 0.85) / 0.95, gy = (v - 1.25) / 1.15;
                if (gx * gx + gy * gy < 1.0) return Rgb(0xffffff);
                if (v < -0.55 + Math.Sin(_p.Phase * 10.0 + u) * 0.28)
                {
                    double sh = BeanEase.Ramp(-v, 0.5, 3.6);
                    return Blend(Rgb(0xa6e1ff), Rgb(0xf2fbff), sh * 0.75);
                }
                return _eyeColor;
            }
            // Glistening falling tear bead below outer eye corner
            double dxT = u - (isRightViewerSide ? 1.8 : -1.8);
            double dyT = v + 4.35;
            if (dxT * dxT + dyT * dyT * 0.75 < 1.05)
                return dyT > 0.1 ? Rgb(0xffffff) : Rgb(0xb2e6ff);
            return 0;
        }

        // 1. Dizzy spiral eyes (@ @)
        if (_p.Dizzy > 0.15)
        {
            double d2 = u * u + v * v;
            if (d2 < 12.96)
            {
                double d = Math.Sqrt(d2);
                double ang = Math.Atan2(v, u) + (isRightViewerSide ? 1 : -1) * (_p.Phase * BeanEase.Tau);
                if (Math.Cos(ang - d * 2.8) > 0.14) return _eyeColor;
            }
            return 0;
        }

        // 2. Expressive squeeze eyes (> <)
        if (_p.Squeeze > 0.35)
        {
            double sx = isRightViewerSide ? u : -u;
            if (sx >= -1.6 && sx <= 2.4)
            {
                double targetY = (sx + 1.45) * 0.64;
                if (Math.Abs(Math.Abs(v) - targetY) < 0.82)
                    return _eyeColor;
            }
            return 0;
        }

        // 3. Golden starry eyes (★ ★) with crisp warm amber outline
        if (_p.Starry > 0.35)
        {
            double ang = Math.Atan2(v, u) + Math.PI * 0.5;
            double d = Math.Sqrt(u * u + v * v);
            double starR = 2.75 + 1.25 * Math.Cos(5.0 * ang);
            if (d < starR + 0.55)
            {
                if (d >= starR - 0.15) return Rgb(0xc77d14);
                if (d < starR * 0.42) return Rgb(0xfffde6);
                return Rgb(0xffca3a);
            }
            return 0;
        }

        // 4. Joyful laugh / Happy curved eyes (◠ ◠) or sleeping/blinking closed eyes (◡ ◡)
        if (_p.Laugh > 0.35 || _p.Happy > 0.55 || _p.EyeOpen < 0.22)
        {
            if (Math.Abs(u) < 3.2)
            {
                double curveDir = (_p.Laugh > 0.35 || _p.Happy > 0.55) ? 1.0 : -0.75;
                double arcY = (1.05 - 2.0 * (u * u) / 10.2) * curveDir;
                if (Math.Abs(v - arcY) < 0.86)
                    return _eyeColor;
            }
            return 0;
        }

        // 5. Concept-accurate plump glossy vertical-oval warm-espresso bean eyes (豆豆眼!)
        double openScale = BeanEase.Clamp(_p.EyeOpen, 0.25, 1.08);
        double rx = 2.82;
        double ry = 3.92 * openScale;
        double ell = (u * u) / (rx * rx) + (v * v) / (ry * ry);
        if (ell < 1.0)
        {
            // Crisp upper-left white highlight oval dot
            double gx = (u + 0.85) / 0.88;
            double gy = (v - 1.22 * openScale) / (1.08 * openScale);
            if (gx * gx + gy * gy < 1.0) return Rgb(0xffffff);

            // Soft warm espresso lower gradient inside the bean eye (gives that juicy vinyl toy charm!)
            double lowGrad = BeanEase.Ramp(-v / ry, 0.05, 0.88);
            return lowGrad > 0.01 ? Blend(_eyeColor, _eyeWarm, lowGrad * 0.65) : _eyeColor;
        }

        return 0;
    }

    private int ShadeMouth(double mx, double my)
    {
        // 1. Comical Deadpan flat horizontal line (—)
        if (_p.Deadpan > 0.35)
            return Math.Abs(mx) < 2.2 && Math.Abs(my) < 0.48 ? _eyeColor : 0;

        // 2. Angry Pouting )( puffed cheek mouth
        if (_p.Pout > 0.35)
        {
            if (Math.Abs(my) < 1.45)
            {
                double sideX = Math.Abs(mx) - 1.35;
                if (Math.Abs(sideX - my * my * 0.28) < 0.48) return _eyeColor;
            }
            return Math.Abs(mx) < 0.9 && Math.Abs(my) < 0.40 ? _eyeColor : 0;
        }

        // 3. Teary Whimpering downturned wavy sad mouth (⌒)
        if (_p.Whimper > 0.35)
        {
            if (Math.Abs(mx) < 2.4)
            {
                double arch = 0.65 - 0.14 * mx * mx;
                if (Math.Abs(my - arch) < 0.62) return _mouthColor;
                if (Math.Abs(my - arch) < 0.92) return _eyeColor;
            }
            return 0;
        }

        // 4. Legendary '><' cat-smile 'ω' mouth
        if (_p.Squeeze > 0.35)
        {
            if (Math.Abs(mx) < 2.9)
            {
                double lobe = Math.Abs(mx) - 1.35;
                double catY = 0.45 * (lobe * lobe) - 0.45;
                if (Math.Abs(my - catY) < 0.52) return _eyeColor;
            }
            return 0;
        }

        // 5. Joyful Beaming Laugh wide open 'D' mouth with bright pink tongue
        if (_p.Laugh > 0.35)
        {
            if (my <= 1.0 && Math.Abs(mx) < 2.9)
            {
                double d = (mx * mx) / (2.85 * 2.85) + ((my - 0.85) * (my - 0.85)) / (2.7 * 2.7);
                if (d < 1.0)
                {
                    if (d > 0.74 || my > 0.55) return _eyeColor;
                    return my < -0.55 ? Rgb(0xffa6b0) : _mouthColor;
                }
            }
            return 0;
        }

        if (_p.MouthOpen > 0.12)
        {
            double rx = 1.65 + _p.MouthOpen * 1.15;
            double ry = 1.20 + _p.MouthOpen * 1.55;
            double d = (mx * mx) / (rx * rx) + ((my + 0.3) * (my + 0.3)) / (ry * ry);
            if (d < 1.0)
            {
                if (d > 0.68) return _eyeColor;
                return my < -0.5 ? Rgb(0xff9aa8) : _mouthColor;
            }
            return 0;
        }

        // Sweet tiny gentle upward curve like concept turnaround
        if (Math.Abs(mx) < 2.2)
        {
            double smileArc = 0.58 * (mx * mx) / 4.8 - 0.36;
            if (_p.Happy > 0.4) smileArc *= 1.45;
            if (Math.Abs(my - smileArc) < 0.56)
                return Rgb(0x7c4e4b);
        }
        return 0;
    }

    private int Pigment(double qx, double qy, double qz, byte id, double shade) => id switch
    {
        PartBody => ShadeBody(qx, qy, qz, shade),
        PartHead => ShadeHead(qx, qy, qz, shade),
        PartBeak or PartFootL or PartFootR => ShadeBeak(shade),
        PartCollar or PartClasp or PartRing => ShadeCollar(qx, qy, qz, id, shade),
        PartHairTuft => ShadeHair(shade),
        PartCookie => ShadeCookie(qx, qy, qz, shade),
        _ => ShadeHood(_hoodColor, shade)
    };

    private static double CreaseWeight(byte a, byte b, float dz)
    {
        if (b == 0 || a == b) return 0;
        if ((a == PartCollar && b is PartClasp or PartRing) || (b == PartCollar && a is PartClasp or PartRing))
            return BeanEase.Ramp(dz, 1.2, 3.6) * 0.72;
        if (a == PartBeak || b == PartBeak) return BeanEase.Ramp(dz, 1.4, 4.2) * 0.68;
        if (a == PartCookie || b == PartCookie) return BeanEase.Ramp(dz, 1.5, 4.2) * 0.85;
        return BeanEase.Ramp(dz, 3.6, 7.0) * 0.72;
    }

    private unsafe void PaintRows(int yStart, int yEnd, int gap, int gapW, float k, float nz)
    {
        fixed (byte* pParts = _parts)
        fixed (float* pDepth = _depth)
        fixed (int* pPix = _pixels)
        {
            for (int row = yStart; row <= yEnd; row++)
            {
                double qy = (row + 0.5) * k - OriginY;
                int rowOff = row * _w;
                byte* bp = pParts + rowOff + _xMin;
                float* dp = pDepth + rowOff + _xMin;
                int* ip = pPix + rowOff + _xMin;
                double qx = (_xMin + 0.5) * k - OriginX;
                for (int x = _xMin; x <= _xMax; x++, qx += k, bp++, dp++, ip++)
                {
                    byte id = *bp;
                    if (id == 0) continue;
                    float zc = *dp;
                    float zl = (bp[-1] != 0 && Math.Abs(dp[-1] - zc) < 4.5f) ? dp[-1] : zc;
                    float zr = (bp[1] != 0 && Math.Abs(dp[1] - zc) < 4.5f) ? dp[1] : zc;
                    float zu = (bp[-_w] != 0 && Math.Abs(dp[-_w] - zc) < 4.5f) ? dp[-_w] : zc;
                    float zd = (bp[_w] != 0 && Math.Abs(dp[_w] - zc) < 4.5f) ? dp[_w] : zc;
                    float dzx = zr - zl;
                    float dzy = zd - zu;
                    float inv = 1f / (float)Math.Sqrt(dzx * dzx + dzy * dzy + nz * nz);
                    double shade = (0.24f * dzx + 0.58f * dzy + 0.78f * nz) * inv - 0.55;
                    int color = Pigment(qx, qy, zc, id, shade);

                    if (id != PartBody)
                    {
                        byte n1 = bp[gap], n2 = bp[-gap], n3 = bp[gapW], n4 = bp[-gapW];
                        if (n1 != id || n2 != id || n3 != id || n4 != id)
                        {
                            double cw = 0, t;
                            if (n1 != id) { t = CreaseWeight(id, n1, zc - dp[gap]); if (t > cw) cw = t; }
                            if (n2 != id) { t = CreaseWeight(id, n2, zc - dp[-gap]); if (t > cw) cw = t; }
                            if (n3 != id) { t = CreaseWeight(id, n3, zc - dp[gapW]); if (t > cw) cw = t; }
                            if (n4 != id) { t = CreaseWeight(id, n4, zc - dp[-gapW]); if (t > cw) cw = t; }
                            if (cw > 0.02) color = Blend(color, _seamColor, cw);
                        }
                    }
                    *ip = color;
                }
            }
        }
    }

    private static unsafe void StampSoftEllipse(int* dstBase, int side, float cx, float cy, float rx, float ry, int maxAlpha)
    {
        if (rx < 1f || ry < 1f || maxAlpha <= 0) return;
        int x0 = Math.Max(0, (int)Math.Floor(cx - rx));
        int x1 = Math.Min(side - 1, (int)Math.Ceiling(cx + rx));
        int y0 = Math.Max(0, (int)Math.Floor(cy - ry));
        int y1 = Math.Min(side - 1, (int)Math.Ceiling(cy + ry));
        if (x0 > x1 || y0 > y1) return;

        float invRx2 = 1f / (rx * rx);
        float invRy2 = 1f / (ry * ry);
        for (int y = y0; y <= y1; y++)
        {
            float dy = (y + 0.5f) - cy;
            float dy2 = dy * dy * invRy2;
            if (dy2 >= 1f) continue;
            float maxDx = rx * (float)Math.Sqrt(1f - dy2);
            int rx0 = Math.Max(x0, (int)Math.Floor(cx - maxDx));
            int rx1 = Math.Min(x1, (int)Math.Ceiling(cx + maxDx));
            int* dst = dstBase + y * side + rx0;
            for (int x = rx0; x <= rx1; x++, dst++)
            {
                float dx = (x + 0.5f) - cx;
                float r2 = dx * dx * invRx2 + dy2;
                if (r2 >= 1f) continue;
                float fall = 1f - r2;
                int sa = (int)(maxAlpha * fall * fall + 0.5f);
                if (sa <= 0) continue;
                int sr = (42 * sa + 127) / 255;
                int sg = (34 * sa + 127) / 255;
                int sb = (38 * sa + 127) / 255;
                int bg = *dst;
                if (bg == 0)
                {
                    *dst = (sa << 24) | (sr << 16) | (sg << 8) | sb;
                }
                else
                {
                    int isa = 255 - sa;
                    int da = Math.Min(255, sa + ((((bg >> 24) & 255) * isa + 127) / 255));
                    int dr = Math.Min(255, sr + ((((bg >> 16) & 255) * isa + 127) / 255));
                    int dg = Math.Min(255, sg + ((((bg >> 8) & 255) * isa + 127) / 255));
                    int db = Math.Min(255, sb + (((bg & 255) * isa + 127) / 255));
                    *dst = (da << 24) | (dr << 16) | (dg << 8) | db;
                }
            }
        }
    }

    private unsafe void ShadowDirect(int* pDstBase, int side, float drawX, float drawY, float unit)
    {
        double alt = Math.Max(0, _bodyCenter.Dot(Basis3.Camera.Up) - 18.0);
        double shrink = 1.0 / (1.0 + alt * 0.015);
        int bodyAlpha = Math.Max(8, (int)Math.Round(28 * shrink));
        float cx = drawX + (float)(_bodyCenter.X + alt * 0.14) * unit;
        float cy = drawY + (float)(Basis3.Below * (_bodyCenter.Dot(Basis3.Camera.Forward) + alt * 0.06) + 2.0) * unit;
        StampSoftEllipse(pDstBase, side, cx, cy, (float)(20.5 * shrink) * unit, (float)(7.4 * shrink) * unit, bodyAlpha);

        int footAlpha = Math.Max(6, (int)Math.Round(20 * shrink));
        foreach (var foot in new[] { _footLPos, _footRPos })
        {
            if (foot.Dot(Basis3.Camera.Up) > 14) continue;
            float fx = drawX + (float)foot.X * unit;
            float fy = drawY + (float)(Basis3.Below * foot.Dot(Basis3.Camera.Forward) + 1.5) * unit;
            StampSoftEllipse(pDstBase, side, fx, fy, 7.8f * unit, 3.3f * unit, footAlpha);
        }
    }

    // Zero-copy direct desktop render into premultiplied ARGB DIBSection
    public unsafe void DrawDirect(IntPtr dibPixels, int side, Graphics g, float drawX, float drawY, float unit, int skin, BeanPosture pose, double clock)
    {
        _p = pose;
        _skin = Math.Clamp(skin, 0, SkinCount - 1);
        _clock = clock;
        Clear();
        LoadPalette();
        SolveAndBuild();

        ShadowDirect((int*)dibPixels, side, drawX, drawY, unit);

        if (_xMin <= _xMax && _yMin <= _yMax)
        {
            Soften();
            Outline(_borderColor);
            int pad = _outlineRadius + _softD + 2;
            _dirtyX0 = _xMin - pad;
            _dirtyX1 = _xMax + pad;
            _dirtyY0 = _yMin - pad;
            _dirtyY1 = _yMax + pad;

            float k = 1f / _samples;
            int gap = Math.Max(1, (int)Math.Round(0.6 * _samples));
            int gapW = gap * _w;
            float nz = 2f * k;
            int spanY = _yMax - _yMin + 1;
            int area = spanY * (_xMax - _xMin + 1);
            if (area >= 9000 && Environment.ProcessorCount >= 4)
            {
                int chunks = Math.Min(4, Math.Max(1, spanY / 12));
                int step = (spanY + chunks - 1) / chunks;
                Parallel.For(0, chunks, c =>
                {
                    int ys = _yMin + c * step;
                    int ye = Math.Min(_yMax, ys + step - 1);
                    if (ys <= ye) PaintRows(ys, ye, gap, gapW, k, nz);
                });
            }
            else
            {
                PaintRows(_yMin, _yMax, gap, gapW, k, nz);
            }

            int sxMin = Math.Max(0, _xMin - _outlineRadius - 2);
            int syMin = Math.Max(0, _yMin - _outlineRadius - 2);
            int sxMax = Math.Min(_w - 2, _xMax + _outlineRadius + 2);
            int syMax = Math.Min(_h - 2, _yMax + _outlineRadius + 2);

            float scaleToScreen = unit / _samples;
            int dx0 = Math.Max(0, (int)Math.Floor(drawX + (sxMin - OriginX * _samples) * scaleToScreen));
            int dy0 = Math.Max(0, (int)Math.Floor(drawY + (syMin - OriginY * _samples) * scaleToScreen));
            int dx1 = Math.Min(side - 1, (int)Math.Ceiling(drawX + (sxMax - OriginX * _samples) * scaleToScreen));
            int dy1 = Math.Min(side - 1, (int)Math.Ceiling(drawY + (syMax - OriginY * _samples) * scaleToScreen));

            if (dx0 <= dx1 && dy0 <= dy1)
            {
                double invScale = _samples / (double)unit;
                int stepX16 = (int)Math.Round(invScale * 65536.0);
                double baseSx = (dx0 + 0.5 - drawX) * invScale + OriginX * _samples - 0.5;
                double baseSy = (dy0 + 0.5 - drawY) * invScale + OriginY * _samples - 0.5;
                int startSx16 = (int)Math.Round(baseSx * 65536.0);
                int maxSx = _w - 2;
                int maxSy = _h - 2;

                fixed (int* pSrc = _pixels)
                {
                    int* pDstBase = (int*)dibPixels;
                    for (int dy = dy0; dy <= dy1; dy++)
                    {
                        int sy16 = (int)Math.Round((baseSy + (dy - dy0) * invScale) * 65536.0);
                        int sy = sy16 >> 16;
                        if (sy < 0 || sy > maxSy) continue;
                        int fy = (sy16 >> 8) & 255;
                        int ify = 256 - fy;
                        int* row0 = pSrc + sy * _w;
                        int* row1 = row0 + _w;
                        int* dst = pDstBase + dy * side + dx0;
                        int sx16 = startSx16;
                        for (int dx = dx0; dx <= dx1; dx++, sx16 += stepX16, dst++)
                        {
                            int sx = sx16 >> 16;
                            if (sx < 0 || sx > maxSx) continue;
                            int c00 = row0[sx], c10 = row0[sx + 1], c01 = row1[sx], c11 = row1[sx + 1];
                            if ((c00 | c10 | c01 | c11) == 0) continue;

                            int fx = (sx16 >> 8) & 255;
                            int ifx = 256 - fx;
                            int w00 = (ifx * ify) >> 8;
                            int w10 = (fx * ify) >> 8;
                            int w01 = (ifx * fy) >> 8;
                            int w11 = (fx * fy) >> 8;

                            int sa = (((c00 >> 24) & 255) * w00 + ((c10 >> 24) & 255) * w10 + ((c01 >> 24) & 255) * w01 + ((c11 >> 24) & 255) * w11 + 128) >> 8;
                            if (sa == 0) continue;
                            int sr = (((c00 >> 16) & 255) * w00 + ((c10 >> 16) & 255) * w10 + ((c01 >> 16) & 255) * w01 + ((c11 >> 16) & 255) * w11 + 128) >> 8;
                            int sg = (((c00 >> 8) & 255) * w00 + ((c10 >> 8) & 255) * w10 + ((c01 >> 8) & 255) * w01 + ((c11 >> 8) & 255) * w11 + 128) >> 8;
                            int sb = ((c00 & 255) * w00 + (c10 & 255) * w10 + (c01 & 255) * w01 + (c11 & 255) * w11 + 128) >> 8;

                            if (sa >= 255)
                            {
                                *dst = unchecked((int)0xff000000) | (sr << 16) | (sg << 8) | sb;
                            }
                            else
                            {
                                int bg = *dst;
                                if (bg == 0)
                                {
                                    *dst = (sa << 24) | (sr << 16) | (sg << 8) | sb;
                                }
                                else
                                {
                                    int isa = 255 - sa;
                                    int da = Math.Min(255, sa + ((((bg >> 24) & 255) * isa + 127) / 255));
                                    int dr = Math.Min(255, sr + ((((bg >> 16) & 255) * isa + 127) / 255));
                                    int dg = Math.Min(255, sg + ((((bg >> 8) & 255) * isa + 127) / 255));
                                    int db = Math.Min(255, sb + (((bg & 255) * isa + 127) / 255));
                                    *dst = (da << 24) | (dr << 16) | (dg << 8) | db;
                                }
                            }
                        }
                    }
                }
            }
        }

        if (_p.PetrifyAmount > 0.02)
            BeanGuguAccentDrawer.ApplyPetrifyTint(dibPixels, side, _p.PetrifyAmount);

        if (BeanGuguAccentDrawer.HasAnyAccent(_p))
        {
            g.ResetTransform();
            g.TranslateTransform(drawX, drawY);
            g.ScaleTransform(unit, unit);
            DrawAccents(g);
        }
    }
}
