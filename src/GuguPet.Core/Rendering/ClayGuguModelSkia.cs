using SkiaSharp;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace GuguPet.CursorPet;

// Real-time pure-C# 3D mesh renderer for the Hunyuan 3D 11k quad low-poly Clay Gugu (.glb).
// Features:
//   - Embedded 11,234-triangle quad-retopologized figurine with baked 1024x1024 PBR albedo + 512x512 metallic/roughness
//   - Zero external NuGet or GPU-driver dependencies (~1ms/frame watertight 2x-SSAA software rasterizer)
//   - Procedural soft-bone skinning (head look, flipper raise/swing/slap, alternating foot waddle, tail wag, squash/roll)
//   - Dynamic texture-mapped facial expressions on Hero Front UV chart (blink, happy ^ ^, squeeze > <, starry, dizzy @ @, GUGA! mouth)
//   - 4 live color themes (Classic / Moonlight / Sakura / Glacier) + 3D held chocolate-chip cookie + shared comic accents
internal sealed class ClayGuguModel : IBeanRenderer
{
    private const float MeshScale = 75.5f / 1.1526f; // Matches BeanGuguModel (~75.5 model units tall)
    private const int FacePatchX0 = 104;
    private const int FacePatchY0 = 208;
    private const int FacePatchW = 196;
    private const int FacePatchH = 114;

    // Pixel-exact measured Hero-Front UV coordinates of eyes & mouth on the 1024x1024 baked atlas
    private const float EyeLX = 146.5f, EyeLY = 248.5f;
    private const float EyeRX = 255.5f, EyeRY = 248.5f;
    private const float MouthX = 201.0f, MouthY = 297.5f;

    private sealed class SharedAsset
    {
        public readonly Vector3[] BasePos;
        public readonly Vector3[] BaseNrm;
        public readonly Vector2[] Uvs;
        public readonly int[] Indices;
        public readonly float[] WHead, WFlipL, WFlipR, WFootL, WFootR, WTail;

        public readonly int TexSize;
        public readonly int MrSize;
        public readonly int[] BaseAlbedo;
        public readonly int[] MrPixels;
        public readonly int[][] SkinAlbedos; // [0..3] lazily built

        public SharedAsset()
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("GuguPet.Assets.gugu_clay_11k.glb")
                ?? throw new InvalidOperationException("Missing embedded resource GuguPet.Assets.gugu_clay_11k.glb");
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            byte[] data = ms.ToArray();

            uint len = BitConverter.ToUInt32(data, 8);
            int off = 12;
            JsonDocument? json = null;
            byte[]? bin = null;
            while (off < len)
            {
                int clen = BitConverter.ToInt32(data, off);
                string ctype = Encoding.ASCII.GetString(data, off + 4, 4);
                off += 8;
                if (ctype == "JSON") json = JsonDocument.Parse(new ReadOnlyMemory<byte>(data, off, clen));
                else if (ctype.StartsWith("BIN", StringComparison.Ordinal)) bin = data.AsSpan(off, clen).ToArray();
                off += clen;
            }
            if (json is null || bin is null) throw new InvalidDataException("Invalid embedded gugu_clay_11k.glb");

            using (json)
            {
                var root = json.RootElement;
                var accs = root.GetProperty("accessors");
                var bvs = root.GetProperty("bufferViews");
                var prim = root.GetProperty("meshes")[0].GetProperty("primitives")[0];
                var attrs = prim.GetProperty("attributes");

                BasePos = ReadVec3(accs[attrs.GetProperty("POSITION").GetInt32()], bvs, bin, MeshScale);
                BaseNrm = ReadVec3(accs[attrs.GetProperty("NORMAL").GetInt32()], bvs, bin, 1f);
                for (int i = 0; i < BaseNrm.Length; i++)
                {
                    float l = BaseNrm[i].Length();
                    if (l > 1e-6f) BaseNrm[i] /= l;
                }
                Uvs = ReadVec2(accs[attrs.GetProperty("TEXCOORD_0").GetInt32()], bvs, bin);
                Indices = ReadIndices(accs[prim.GetProperty("indices").GetInt32()], bvs, bin);

                var imgs = root.GetProperty("images");
                BaseAlbedo = DecodeImage(ExtractBufferView(imgs[0], bvs, bin), out TexSize);
                MrPixels = DecodeImage(ExtractBufferView(imgs[1], bvs, bin), out MrSize);
            }

            // Precompute procedural soft-bone skinning weights in model units (Y in [0..75.5]).
            // Crucially, Left & Right flippers are isolated via topological mesh-graph BFS from each
            // flipper tip up to the exact shoulder loop (x*sign >= 13.23, y <= 32.1), so ZERO torso
            // or belly vertices ever receive flipper weight (completely eliminating armpit webbing!).
            int vc = BasePos.Length;
            WHead = new float[vc];
            WFlipL = new float[vc];
            WFlipR = new float[vc];
            WFootL = new float[vc];
            WFootR = new float[vc];
            WTail = new float[vc];

            // Build welded vertex connectivity graph (original quad mesh has 5,798 unique welded positions)
            var weldMap = new Dictionary<(int, int, int), int>(vc);
            var weldId = new int[vc];
            var wPosList = new List<Vector3>(6000);
            for (int i = 0; i < vc; i++)
            {
                var p = BasePos[i];
                var key = ((int)MathF.Round(p.X * 80f), (int)MathF.Round(p.Y * 80f), (int)MathF.Round(p.Z * 80f));
                if (!weldMap.TryGetValue(key, out int wid))
                {
                    wid = wPosList.Count;
                    weldMap[key] = wid;
                    wPosList.Add(p);
                }
                weldId[i] = wid;
            }
            int nw = wPosList.Count;
            var adj = new List<int>[nw];
            for (int i = 0; i < nw; i++) adj[i] = new List<int>(6);
            for (int t = 0; t < Indices.Length; t += 3)
            {
                int a = weldId[Indices[t]], b = weldId[Indices[t + 1]], c = weldId[Indices[t + 2]];
                if (!adj[a].Contains(b)) adj[a].Add(b);
                if (!adj[a].Contains(c)) adj[a].Add(c);
                if (!adj[b].Contains(a)) adj[b].Add(a);
                if (!adj[b].Contains(c)) adj[b].Add(c);
                if (!adj[c].Contains(a)) adj[c].Add(a);
                if (!adj[c].Contains(b)) adj[c].Add(b);
            }

            float[] ComputeFlipperWeights(float sign)
            {
                // Locate flipper tip seed (outermost |X| in mid-body band)
                int seed = -1;
                float bestX = -1e9f;
                for (int i = 0; i < nw; i++)
                {
                    var p = wPosList[i];
                    if (p.Y > 14f && p.Y < 24f && p.X * sign > bestX)
                    {
                        bestX = p.X * sign;
                        seed = i;
                    }
                }

                var inFlipper = new bool[nw];
                var boundary = new List<int>();
                if (seed >= 0)
                {
                    var q = new Queue<int>();
                    inFlipper[seed] = true;
                    q.Enqueue(seed);
                    while (q.Count > 0)
                    {
                        int u = q.Dequeue();
                        foreach (int v in adj[u])
                        {
                            if (inFlipper[v]) continue;
                            var pv = wPosList[v];
                            // Stop right at the anatomical shoulder crease (never cross into torso/belly!)
                            if (pv.X * sign < 13.23f || pv.Y > 32.1f || pv.Y < 10.5f)
                            {
                                boundary.Add(v);
                                continue;
                            }
                            inFlipper[v] = true;
                            q.Enqueue(v);
                        }
                    }
                }

                // Multi-source BFS inward from the shoulder ring to compute smooth geodesic hop distance (0 at torso -> 1 on flipper)
                var distFromShoulder = new int[nw];
                Array.Fill(distFromShoulder, -1);
                var bq = new Queue<int>();
                foreach (int b in boundary)
                {
                    if (distFromShoulder[b] == 0) continue;
                    distFromShoulder[b] = 0;
                    bq.Enqueue(b);
                }
                while (bq.Count > 0)
                {
                    int u = bq.Dequeue();
                    int nextD = distFromShoulder[u] + 1;
                    foreach (int v in adj[u])
                    {
                        if (!inFlipper[v] || distFromShoulder[v] >= 0) continue;
                        distFromShoulder[v] = nextD;
                        bq.Enqueue(v);
                    }
                }

                var weights = new float[vc];
                for (int i = 0; i < vc; i++)
                {
                    int wid = weldId[i];
                    if (!inFlipper[wid]) continue;
                    int d = distFromShoulder[wid];
                    weights[i] = d switch
                    {
                        <= 0 => 0f,
                        1 => 0.42f,
                        2 => 0.82f,
                        _ => 1.0f
                    };
                }
                return weights;
            }

            WFlipL = ComputeFlipperWeights(1f);
            WFlipR = ComputeFlipperWeights(-1f);

            for (int i = 0; i < vc; i++)
            {
                var p = BasePos[i];
                WHead[i] = Smoothstep(33.8f, 40.0f, p.Y);

                float footY = Smoothstep(7.2f, 4.0f, p.Y);
                WFootL[i] = footY * Smoothstep(-0.6f, 1.4f, p.X);
                WFootR[i] = footY * Smoothstep(-0.6f, 1.4f, -p.X);

                WTail[i] = Smoothstep(5.5f, 9.5f, p.Y) * Smoothstep(22.0f, 16.5f, p.Y) * Smoothstep(12.2f, 16.5f, -p.Z);
            }

            SkinAlbedos = new int[BeanGuguModel.SkinCount][];
            SkinAlbedos[BeanGuguModel.SkinClassic] = BaseAlbedo;
        }

        public int[] GetSkinAlbedo(int skin)
        {
            skin = Math.Clamp(skin, 0, BeanGuguModel.SkinCount - 1);
            var existing = SkinAlbedos[skin];
            if (existing is not null) return existing;

            lock (SkinAlbedos)
            {
                if (SkinAlbedos[skin] is not null) return SkinAlbedos[skin];
                SkinAlbedos[skin] = BuildRecoloredSkin(skin);
                return SkinAlbedos[skin];
            }
        }

        private int[] BuildRecoloredSkin(int skin)
        {
            // Target clay hood color (preserving shading/lighting variance of the original charcoal suit)
            (float tr, float tg, float tb) = skin switch
            {
                BeanGuguModel.SkinMoonlight => (234f, 238f, 246f),
                BeanGuguModel.SkinSakura => (234f, 144f, 172f),
                BeanGuguModel.SkinGlacier => (86f, 158f, 204f),
                _ => (52f, 56f, 64f)
            };

            int[] dst = new int[BaseAlbedo.Length];
            int n = TexSize;
            for (int y = 0; y < n; y++)
            {
                bool inFaceY = y >= 152 && y <= 315;
                int row = y * n;
                for (int x = 0; x < n; x++)
                {
                    int c = BaseAlbedo[row + x];
                    int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;

                    // Keep face/bangs area untouched inside Hero Front chart
                    bool inFaceBox = inFaceY && x >= 118 && x <= 286;
                    // Original penguin suit is cool/neutral slate charcoal: B >= R - 1, low-to-mid brightness
                    // Dark espresso hair is warmer (R > B + 4); silver collar is brighter (> 108)
                    int maxC = Math.Max(r, Math.Max(g, b));
                    int minC = Math.Min(r, Math.Min(g, b));
                    bool isCharcoalSuit = !inFaceBox &&
                                          maxC <= 96 && minC >= 14 &&
                                          (b - r) >= -1 && (r - b) <= 3 &&
                                          (maxC - minC) <= 22;

                    if (isCharcoalSuit)
                    {
                        float shade = Math.Clamp((r * 0.299f + g * 0.587f + b * 0.114f) / 48.0f, 0.52f, 1.38f);
                        int nr = Math.Clamp((int)(tr * shade), 0, 255);
                        int ng = Math.Clamp((int)(tg * shade), 0, 255);
                        int nb = Math.Clamp((int)(tb * shade), 0, 255);
                        dst[row + x] = unchecked((int)0xFF000000) | (nr << 16) | (ng << 8) | nb;
                    }
                    else
                    {
                        dst[row + x] = c;
                    }
                }
            }
            return dst;
        }

        private static byte[] ExtractBufferView(JsonElement img, JsonElement bvs, byte[] bin)
        {
            var bv = bvs[img.GetProperty("bufferView").GetInt32()];
            int bo = bv.TryGetProperty("byteOffset", out var bop) ? bop.GetInt32() : 0;
            int bl = bv.GetProperty("byteLength").GetInt32();
            return bin.AsSpan(bo, bl).ToArray();
        }

        private static int[] DecodeImage(byte[] bytes, out int size)
        {
            using var raw = SKBitmap.Decode(bytes)
                ?? throw new InvalidDataException("Failed to decode embedded GLB texture.");
            size = raw.Width;
            using var copy = new SKBitmap(new SKImageInfo(raw.Width, raw.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            using (var canvas = new SKCanvas(copy))
                canvas.DrawBitmap(raw, 0, 0);
            int[] px = new int[copy.Width * copy.Height];
            Marshal.Copy(copy.GetPixels(), px, 0, px.Length);
            return px;
        }

        private static int GetByteOffset(JsonElement acc, JsonElement bvs)
        {
            var bv = bvs[acc.GetProperty("bufferView").GetInt32()];
            int bo = bv.TryGetProperty("byteOffset", out var bop) ? bop.GetInt32() : 0;
            int ao = acc.TryGetProperty("byteOffset", out var aop) ? aop.GetInt32() : 0;
            return bo + ao;
        }

        private static Vector3[] ReadVec3(JsonElement acc, JsonElement bvs, byte[] bin, float scale)
        {
            int cnt = acc.GetProperty("count").GetInt32();
            int off = GetByteOffset(acc, bvs);
            var arr = new Vector3[cnt];
            for (int i = 0; i < cnt; i++)
                arr[i] = new Vector3(
                    BitConverter.ToSingle(bin, off + i * 12) * scale,
                    BitConverter.ToSingle(bin, off + i * 12 + 4) * scale,
                    BitConverter.ToSingle(bin, off + i * 12 + 8) * scale);
            return arr;
        }

        private static Vector2[] ReadVec2(JsonElement acc, JsonElement bvs, byte[] bin)
        {
            int cnt = acc.GetProperty("count").GetInt32();
            int off = GetByteOffset(acc, bvs);
            var arr = new Vector2[cnt];
            for (int i = 0; i < cnt; i++)
                arr[i] = new Vector2(
                    BitConverter.ToSingle(bin, off + i * 8),
                    BitConverter.ToSingle(bin, off + i * 8 + 4));
            return arr;
        }

        private static int[] ReadIndices(JsonElement acc, JsonElement bvs, byte[] bin)
        {
            int cnt = acc.GetProperty("count").GetInt32();
            int ct = acc.GetProperty("componentType").GetInt32();
            int off = GetByteOffset(acc, bvs);
            var arr = new int[cnt];
            if (ct == 5123)
                for (int i = 0; i < cnt; i++) arr[i] = BitConverter.ToUInt16(bin, off + i * 2);
            else
                for (int i = 0; i < cnt; i++) arr[i] = (int)BitConverter.ToUInt32(bin, off + i * 4);
            return arr;
        }
    }

    private static readonly Lazy<SharedAsset> AssetSingleton = new(() => new SharedAsset());

    private readonly SharedAsset _asset;
    private readonly Vector3[] _xPos;
    private readonly Vector3[] _xNrm;
    private readonly int[] _workAlbedo;

    private int[] _ssColor = Array.Empty<int>();
    private float[] _ssDepth = Array.Empty<float>();
    private int _ssSide;
    private int _loadedSkin = -1;
    private int _exprHash = int.MinValue;

    // Reusable tiny SkiaSharp bitmap for crisp dynamic face expression drawing on the 196x114 face patch
    private readonly SKBitmap _faceBmp;
    private readonly SKCanvas _faceG;
    private readonly int[] _faceBuf = new int[FacePatchW * FacePatchH];

    private static readonly Vector3 KeyLight = Vector3.Normalize(new Vector3(0.30f, -0.58f, 0.76f));  // Y-down screen space!
    private static readonly Vector3 FillLight = Vector3.Normalize(new Vector3(-0.56f, -0.18f, 0.81f));
    private static readonly Vector3 ViewDir = new(0f, 0f, 1f);

    public ClayGuguModel()
    {
        _asset = AssetSingleton.Value;
        _xPos = new Vector3[_asset.BasePos.Length];
        _xNrm = new Vector3[_asset.BaseNrm.Length];
        _workAlbedo = new int[_asset.BaseAlbedo.Length];
        _faceBmp = new SKBitmap(new SKImageInfo(FacePatchW, FacePatchH, SKColorType.Bgra8888, SKAlphaType.Premul));
        _faceG = new SKCanvas(_faceBmp);
    }

    public void Dispose()
    {
        _faceG.Dispose();
        _faceBmp.Dispose();
    }

    private static float Smoothstep(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public unsafe void DrawDirect(
        IntPtr dibPixels, int side, SKCanvas g,
        float drawX, float drawY, float unit, int skin, BeanPosture pose, double clock)
    {
        if (dibPixels == IntPtr.Zero || side <= 0) return;

        // 1. Update working albedo skin + dynamic face expression patch if changed
        int clampedSkin = Math.Clamp(skin, 0, BeanGuguModel.SkinCount - 1);
        if (clampedSkin != _loadedSkin)
        {
            Array.Copy(_asset.GetSkinAlbedo(clampedSkin), _workAlbedo, _workAlbedo.Length);
            _loadedSkin = clampedSkin;
            _exprHash = int.MinValue;
        }
        UpdateFaceExpressionPatch(pose, clock);

        // 2. Solve whole-body camera basis + ground floor clamp (exact match with BeanGuguModel!)
        float squish = (float)BeanEase.Clamp(pose.Squish, 0.72, 1.32);
        float wide = 1f / MathF.Sqrt(squish);
        var bodyAxes = Basis3.Camera.Turn(pose.Yaw, pose.Pitch, pose.Roll);
        var pivotCenter = Basis3.Camera.Transform(pose.Offset + Vec3.UnitY * pose.Pivot);

        Vec3 Place(double lx, double ly, double lz) =>
            pivotCenter + bodyAxes.Project(lx * wide, (ly - pose.Pivot) * squish, lz * wide);

        double minGroundLift = 0.0;
        Vec3 hipsTest = Place(0, 18.0, 0);
        double hipsAlt = hipsTest.Dot(Basis3.Camera.Up) - pose.Offset.Y;
        if (hipsAlt < 14.0) minGroundLift = Math.Max(minGroundLift, 14.0 - hipsAlt);
        Vec3 headTest = Place(0, 52.0, 0.2);
        double headAlt = headTest.Dot(Basis3.Camera.Up) - pose.Offset.Y;
        if (headAlt < 21.5) minGroundLift = Math.Max(minGroundLift, 21.5 - headAlt);
        if (minGroundLift > 0) pivotCenter += Basis3.Camera.Up * minGroundLift;

        // 3. Draw soft ground shadow under Gugu's feet
        double altitude = Math.Max(0, pose.Offset.Y);
        float shadowScale = (float)Math.Max(0.45, 1.0 - altitude * 0.022);
        int shadowAlpha = (int)Math.Round(66 * shadowScale * shadowScale);
        if (shadowAlpha > 4)
        {
            float shRx = 20.5f * wide * shadowScale * unit;
            float shRy = 7.2f * shadowScale * unit;
            float shCx = drawX + (float)(pose.Offset.X * unit);
            float shCy = drawY + 2.5f * unit;
            g.Save();
            g.ResetMatrix();
            using var shShader = SKShader.CreateRadialGradient(
                new SKPoint(0f, 0f),
                1f,
                new[] { new SKColor(28, 24, 34, (byte)Math.Clamp(shadowAlpha, 0, 255)), new SKColor(28, 24, 34, 0) },
                new[] { 0f, 1f },
                SKShaderTileMode.Clamp,
                SKMatrix.CreateScaleTranslation(Math.Max(1f, shRx), Math.Max(1f, shRy), shCx, shCy));
            using var shPaint = new SKPaint { IsAntialias = true, Shader = shShader };
            g.DrawOval(SKRect.Create(shCx - shRx, shCy - shRy, shRx * 2f, shRy * 2f), shPaint);
            g.Restore();
            g.Flush();
        }

        // 4. Prepare 2x SSAA supersampled raster buffer (1x when already huge > 340px)
        int ss = side <= 340 ? 2 : 1;
        int ssSide = side * ss;
        if (_ssSide != ssSide)
        {
            _ssSide = ssSide;
            _ssColor = new int[ssSide * ssSide];
            _ssDepth = new float[ssSide * ssSide];
        }
        Array.Clear(_ssColor, 0, _ssColor.Length);
        Array.Fill(_ssDepth, -1e9f);

        // 5. Transform all 11k vertices with procedural soft-bone skinning!
        TransformVertices(pose, bodyAxes, pivotCenter, squish, wide, drawX * ss, drawY * ss, unit * ss, out int minX, out int maxX, out int minY, out int maxY);

        // 6. Rasterize watertight textured triangles with studio clay shading + collar metallic sheen
        RasterizeMesh(ssSide);

        // 7. Optional 3D carried / tossed chocolate-chip cookie
        if (pose.CookieAmount > 0.05)
        {
            Vec3 cookieLocal = Place(0, 23.0 + pose.CookieTossHeight, 21.0 - pose.CookieTossHeight * 0.16);
            float cookieRad = (float)(8.6 * BeanEase.Clamp01(pose.CookieAmount) * unit * ss);
            RasterizeCookie(
                ssSide,
                (float)(drawX * ss + cookieLocal.X * unit * ss),
                (float)(drawY * ss + cookieLocal.Y * unit * ss),
                (float)cookieLocal.Z,
                cookieRad,
                (float)pose.CookieSpin,
                ref minX, ref maxX, ref minY, ref maxY);
        }

        // 8. Downsample (2x2 box AA or 1x copy) & alpha-composite into premultiplied dibPixels
        CompositeToDib(dibPixels, side, ss, ssSide, minX, maxX, minY, maxY);

        if (pose.PetrifyAmount > 0.02)
            BeanGuguAccentDrawer.ApplyPetrifyTint(dibPixels, side, pose.PetrifyAmount);

        // 9. Draw comic accents, Tier-2 FX, accessories & Pomodoro badge
        if (BeanGuguAccentDrawer.HasAnyAccent(pose))
        {
            double dRL = pose.FlipperRaiseL - 0.16;
            double dRR = pose.FlipperRaiseR - 0.16;
            Vec3 bodyCenter = Place(0, 22.5, 0);
            Vec3 headCenter = Place(0, 52.0, 0.5);
            Vec3 flipLTip = Place(17.5 + Math.Sin(dRL) * 7.5, 20.5 + Math.Sin(dRL) * 11.5, 2.5 + Math.Sin(pose.FlipperSwingL) * 9.5);
            Vec3 flipRTip = Place(-(17.5 + Math.Sin(dRR) * 7.5), 20.5 + Math.Sin(dRR) * 11.5, 2.5 + Math.Sin(pose.FlipperSwingR) * 9.5);

            g.Save();
            g.ResetMatrix();
            g.Translate(drawX, drawY);
            g.Scale(unit, unit);
            BeanGuguAccentDrawer.Draw(g, pose, clock, headCenter, bodyCenter, flipLTip, flipRTip);
            g.Restore();
            g.Flush();
        }
    }

    private void TransformVertices(
        in BeanPosture pose, in Basis3 bodyAxes, in Vec3 pivotCenter,
        float squish, float wide, float ox, float oy, float scale,
        out int minX, out int maxX, out int minY, out int maxY)
    {
        var basePos = _asset.BasePos;
        var baseNrm = _asset.BaseNrm;
        var wHead = _asset.WHead;
        var wFlipL = _asset.WFlipL;
        var wFlipR = _asset.WFlipR;
        var wFootL = _asset.WFootL;
        var wFootR = _asset.WFootR;
        var wTail = _asset.WTail;

        // Precompute soft-bone rotation trig once per frame
        float dRaiseL = (float)((pose.FlipperRaiseL - 0.16) * 0.68);
        float swingL = (float)(pose.FlipperSwingL * 0.62);
        float cRL = MathF.Cos(dRaiseL), sRL = MathF.Sin(dRaiseL);
        float cSL = MathF.Cos(swingL), sSL = MathF.Sin(swingL);

        float dRaiseR = (float)((pose.FlipperRaiseR - 0.16) * 0.68);
        float swingR = (float)(pose.FlipperSwingR * 0.62);
        float cRR = MathF.Cos(-dRaiseR), sRR = MathF.Sin(-dRaiseR);
        float cSR = MathF.Cos(swingR), sSR = MathF.Sin(swingR);

        float hYaw = (float)BeanEase.Clamp(pose.Look.X, -0.55, 0.55);
        float hNod = (float)BeanEase.Clamp(pose.Look.Y, -0.35, 0.35);
        float hTilt = (float)BeanEase.Clamp(pose.Look.Z, -0.35, 0.35);
        bool moveHead = MathF.Abs(hYaw) > 0.002f || MathF.Abs(hNod) > 0.002f || MathF.Abs(hTilt) > 0.002f;
        float cHY = MathF.Cos(hYaw), sHY = MathF.Sin(hYaw);
        float cHN = MathF.Cos(hNod), sHN = MathF.Sin(hNod);
        float cHT = MathF.Cos(hTilt), sHT = MathF.Sin(hTilt);

        var footOffL = new Vector3((float)pose.FootOffsetL.X, (float)pose.FootOffsetL.Y, (float)pose.FootOffsetL.Z);
        var footOffR = new Vector3((float)pose.FootOffsetR.X, (float)pose.FootOffsetR.Y, (float)pose.FootOffsetR.Z);
        float tailDx = (float)(Math.Sin(pose.TailWag) * 2.5);
        float pivotY = (float)pose.Pivot;

        // Whole-body camera basis vectors in float for inner loop speed
        float sx = (float)bodyAxes.Side.X, sy = (float)bodyAxes.Side.Y, sz = (float)bodyAxes.Side.Z;
        float ux = (float)bodyAxes.Up.X, uy = (float)bodyAxes.Up.Y, uz = (float)bodyAxes.Up.Z;
        float fx = (float)bodyAxes.Forward.X, fy = (float)bodyAxes.Forward.Y, fz = (float)bodyAxes.Forward.Z;
        float pcx = (float)pivotCenter.X, pcy = (float)pivotCenter.Y, pcz = (float)pivotCenter.Z;

        float fMinX = float.MaxValue, fMaxX = float.MinValue;
        float fMinY = float.MaxValue, fMaxY = float.MinValue;

        int n = basePos.Length;
        for (int i = 0; i < n; i++)
        {
            var p = basePos[i];
            var nr = baseNrm[i];

            // Feet stepping
            float fl = wFootL[i];
            if (fl > 0.001f) p += footOffL * fl;
            float fr = wFootR[i];
            if (fr > 0.001f) p += footOffR * fr;

            // Tail wag
            float tw = wTail[i];
            if (tw > 0.001f) p.X += tailDx * tw;

            // Left flipper (+X) raise + swing around anatomical shoulder joint (13.3, 28.4, -1.0)
            float wl = wFlipL[i];
            if (wl > 0.001f)
            {
                float rx = p.X - 13.3f, ry = p.Y - 28.4f, rz = p.Z + 1.0f;
                float x1 = rx * cRL - ry * sRL;
                float y1 = rx * sRL + ry * cRL;
                float y2 = y1 * cSL + rz * sSL;
                float z2 = rz * cSL - y1 * sSL;
                p.X += (13.3f + x1 - p.X) * wl;
                p.Y += (28.4f + y2 - p.Y) * wl;
                p.Z += (-1.0f + z2 - p.Z) * wl;

                float nx1 = nr.X * cRL - nr.Y * sRL;
                float ny1 = nr.X * sRL + nr.Y * cRL;
                float ny2 = ny1 * cSL + nr.Z * sSL;
                float nz2 = nr.Z * cSL - ny1 * sSL;
                nr.X += (nx1 - nr.X) * wl;
                nr.Y += (ny2 - nr.Y) * wl;
                nr.Z += (nz2 - nr.Z) * wl;
            }

            // Right flipper (-X) raise + swing around anatomical shoulder joint (-13.3, 28.4, -1.0)
            float wr = wFlipR[i];
            if (wr > 0.001f)
            {
                float rx = p.X + 13.3f, ry = p.Y - 28.4f, rz = p.Z + 1.0f;
                float x1 = rx * cRR - ry * sRR;
                float y1 = rx * sRR + ry * cRR;
                float y2 = y1 * cSR + rz * sSR;
                float z2 = rz * cSR - y1 * sSR;
                p.X += (-13.3f + x1 - p.X) * wr;
                p.Y += (28.4f + y2 - p.Y) * wr;
                p.Z += (-1.0f + z2 - p.Z) * wr;

                float nx1 = nr.X * cRR - nr.Y * sRR;
                float ny1 = nr.X * sRR + nr.Y * cRR;
                float ny2 = ny1 * cSR + nr.Z * sSR;
                float nz2 = nr.Z * cSR - ny1 * sSR;
                nr.X += (nx1 - nr.X) * wr;
                nr.Y += (ny2 - nr.Y) * wr;
                nr.Z += (nz2 - nr.Z) * wr;
            }

            // Head relative look rotation around neck pivot (0, 36.2, 0)
            float wh = wHead[i];
            if (moveHead && wh > 0.001f)
            {
                float rx = p.X, ry = p.Y - 36.2f, rz = p.Z;
                // Tilt (around Z), Nod (around X), Yaw (around Y)
                float x1 = rx * cHT - ry * sHT;
                float y1 = rx * sHT + ry * cHT;
                float y2 = y1 * cHN - rz * sHN;
                float z2 = y1 * sHN + rz * cHN;
                float x3 = x1 * cHY + z2 * sHY;
                float z3 = -x1 * sHY + z2 * cHY;
                p.X += (x3 - p.X) * wh;
                p.Y += (36.2f + y2 - p.Y) * wh;
                p.Z += (z3 - p.Z) * wh;

                float nx1 = nr.X * cHT - nr.Y * sHT;
                float ny1 = nr.X * sHT + nr.Y * cHT;
                float ny2 = ny1 * cHN - nr.Z * sHN;
                float nz2 = ny1 * sHN + nr.Z * cHN;
                float nx3 = nx1 * cHY + nz2 * sHY;
                float nz3 = -nx1 * sHY + nz2 * cHY;
                nr.X += (nx3 - nr.X) * wh;
                nr.Y += (ny2 - nr.Y) * wh;
                nr.Z += (nz3 - nr.Z) * wh;
            }

            // Whole-body elastic squish & camera projection
            float lx = p.X * wide;
            float ly = (p.Y - pivotY) * squish;
            float lz = p.Z * wide;

            float wx = pcx + sx * lx + ux * ly + fx * lz;
            float wy = pcy + sy * lx + uy * ly + fy * lz;
            float wz = pcz + sz * lx + uz * ly + fz * lz;

            float scrX = ox + wx * scale;
            float scrY = oy + wy * scale;
            _xPos[i] = new Vector3(scrX, scrY, wz);

            if (scrX < fMinX) fMinX = scrX; if (scrX > fMaxX) fMaxX = scrX;
            if (scrY < fMinY) fMinY = scrY; if (scrY > fMaxY) fMaxY = scrY;

            // Transform normal into screen space
            float tnx = sx * nr.X + ux * nr.Y + fx * nr.Z;
            float tny = sy * nr.X + uy * nr.Y + fy * nr.Z;
            float tnz = sz * nr.X + uz * nr.Y + fz * nr.Z;
            float nl = MathF.Sqrt(tnx * tnx + tny * tny + tnz * tnz);
            float invNl = nl > 1e-6f ? 1f / nl : 1f;
            _xNrm[i] = new Vector3(tnx * invNl, tny * invNl, tnz * invNl);
        }

        minX = Math.Max(0, (int)MathF.Floor(fMinX) - 2);
        maxX = Math.Min(_ssSide - 1, (int)MathF.Ceiling(fMaxX) + 2);
        minY = Math.Max(0, (int)MathF.Floor(fMinY) - 2);
        maxY = Math.Min(_ssSide - 1, (int)MathF.Ceiling(fMaxY) + 2);
    }

    private unsafe void RasterizeMesh(int ssSide)
    {
        var indices = _asset.Indices;
        var uvs = _asset.Uvs;
        int triCount = indices.Length / 3;
        int texSize = _asset.TexSize;
        int mrSize = _asset.MrSize;
        int texMask = texSize - 1;
        int mrMask = mrSize - 1;
        float texMaxF = texSize - 1.001f;
        float mrMaxF = mrSize - 1.001f;

        float klx = KeyLight.X, kly = KeyLight.Y, klz = KeyLight.Z;
        float flx = FillLight.X, fly = FillLight.Y, flz = FillLight.Z;
        var halfV = Vector3.Normalize(KeyLight + ViewDir);
        float hvx = halfV.X, hvy = halfV.Y, hvz = halfV.Z;

        fixed (int* pColor = _ssColor)
        fixed (float* pDepth = _ssDepth)
        fixed (int* pAlbedo = _workAlbedo)
        fixed (int* pMr = _asset.MrPixels)
        {
            for (int t = 0; t < triCount; t++)
            {
                int i0 = indices[t * 3], i1 = indices[t * 3 + 1], i2 = indices[t * 3 + 2];
                var s0 = _xPos[i0]; var s1 = _xPos[i1]; var s2 = _xPos[i2];

                float area = (s1.X - s0.X) * (s2.Y - s0.Y) - (s1.Y - s0.Y) * (s2.X - s0.X);
                if (area >= -1e-4f) continue; // Backface cull in Y-down screen space

                int x0 = (int)MathF.Floor(MathF.Min(s0.X, MathF.Min(s1.X, s2.X)));
                int x1 = (int)MathF.Ceiling(MathF.Max(s0.X, MathF.Max(s1.X, s2.X)));
                int y0 = (int)MathF.Floor(MathF.Min(s0.Y, MathF.Min(s1.Y, s2.Y)));
                int y1 = (int)MathF.Ceiling(MathF.Max(s0.Y, MathF.Max(s1.Y, s2.Y)));

                if (x1 < 0 || y1 < 0 || x0 >= ssSide || y0 >= ssSide) continue;
                if (x0 < 0) x0 = 0; if (y0 < 0) y0 = 0;
                if (x1 >= ssSide) x1 = ssSide - 1; if (y1 >= ssSide) y1 = ssSide - 1;

                float invA = 1f / area;
                var uv0 = uvs[i0]; var uv1 = uvs[i1]; var uv2 = uvs[i2];
                var n0 = _xNrm[i0]; var n1 = _xNrm[i1]; var n2 = _xNrm[i2];

                // Edge equation increments for fast inner loop
                float e0dx = -(s2.Y - s1.Y) * invA, e0dy = (s2.X - s1.X) * invA;
                float e1dx = -(s0.Y - s2.Y) * invA, e1dy = (s0.X - s2.X) * invA;

                float px0 = x0 + 0.5f, py0 = y0 + 0.5f;
                float w0Row = ((s2.X - s1.X) * (py0 - s1.Y) - (s2.Y - s1.Y) * (px0 - s1.X)) * invA;
                float w1Row = ((s0.X - s2.X) * (py0 - s2.Y) - (s0.Y - s2.Y) * (px0 - s2.X)) * invA;

                for (int y = y0; y <= y1; y++, w0Row += e0dy, w1Row += e1dy)
                {
                    float w0 = w0Row, w1 = w1Row;
                    int rowOff = y * ssSide;
                    for (int x = x0; x <= x1; x++, w0 += e0dx, w1 += e1dx)
                    {
                        float w2 = 1f - w0 - w1;
                        if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f) continue;

                        float z = s0.Z * w0 + s1.Z * w1 + s2.Z * w2;
                        int idx = rowOff + x;
                        if (z <= pDepth[idx]) continue;
                        pDepth[idx] = z;

                        float u = uv0.X * w0 + uv1.X * w1 + uv2.X * w2;
                        float v = uv0.Y * w0 + uv1.Y * w1 + uv2.Y * w2;

                        // Fast bilinear sample on 1024x1024 albedo
                        float fx = Math.Clamp(u, 0f, 1f) * texMaxF;
                        float fy = Math.Clamp(v, 0f, 1f) * texMaxF;
                        int tx0 = (int)fx, ty0 = (int)fy;
                        int tx1 = Math.Min(tx0 + 1, texMask), ty1 = Math.Min(ty0 + 1, texMask);
                        int fx8 = (int)((fx - tx0) * 256f), fy8 = (int)((fy - ty0) * 256f);
                        int ifx8 = 256 - fx8, ify8 = 256 - fy8;
                        int m00 = (ifx8 * ify8) >> 8, m10 = (fx8 * ify8) >> 8;
                        int m01 = (ifx8 * fy8) >> 8, m11 = (fx8 * fy8) >> 8;

                        int c00 = pAlbedo[ty0 * texSize + tx0], c10 = pAlbedo[ty0 * texSize + tx1];
                        int c01 = pAlbedo[ty1 * texSize + tx0], c11 = pAlbedo[ty1 * texSize + tx1];

                        float cr = (((c00 >> 16) & 255) * m00 + ((c10 >> 16) & 255) * m10 + ((c01 >> 16) & 255) * m01 + ((c11 >> 16) & 255) * m11) * (1f / 256f);
                        float cg = (((c00 >> 8) & 255) * m00 + ((c10 >> 8) & 255) * m10 + ((c01 >> 8) & 255) * m01 + ((c11 >> 8) & 255) * m11) * (1f / 256f);
                        float cb = ((c00 & 255) * m00 + (c10 & 255) * m10 + (c01 & 255) * m01 + (c11 & 255) * m11) * (1f / 256f);

                        // Nearest metallic/roughness lookup (512x512)
                        int mx = Math.Min((int)(Math.Clamp(u, 0f, 1f) * mrMaxF), mrMask);
                        int my = Math.Min((int)(Math.Clamp(v, 0f, 1f) * mrMaxF), mrMask);
                        int mrC = pMr[my * mrSize + mx];
                        float rough = Math.Clamp(((mrC >> 8) & 255) * (1f / 255f), 0.14f, 0.96f);
                        float metal = (mrC & 255) * (1f / 255f);

                        // Smooth interpolated clay lighting + gentle rim + metallic collar sheen
                        float nx = n0.X * w0 + n1.X * w1 + n2.X * w2;
                        float ny = n0.Y * w0 + n1.Y * w1 + n2.Y * w2;
                        float nz = n0.Z * w0 + n1.Z * w1 + n2.Z * w2;
                        float invNl = 1f / MathF.Max(1e-5f, MathF.Sqrt(nx * nx + ny * ny + nz * nz));
                        nx *= invNl; ny *= invNl; nz *= invNl;

                        float ndl = MathF.Max(0f, nx * klx + ny * kly + nz * klz);
                        float ndf = MathF.Max(0f, nx * flx + ny * fly + nz * flz);
                        float fres = 1f - MathF.Max(0f, nz);
                        float rim = fres * fres * 0.14f;
                        float diff = 0.67f + 0.32f * ndl + 0.11f * ndf + rim;

                        float ndh = MathF.Max(0f, nx * hvx + ny * hvy + nz * hvz);
                        float spec = MathF.Pow(ndh, 7f + (1f - rough) * 34f) * (0.06f + 0.36f * metal + 0.14f * (1f - rough)) * 255f;

                        int r = Math.Clamp((int)(cr * diff + spec), 0, 255);
                        int g = Math.Clamp((int)(cg * diff + spec), 0, 255);
                        int b = Math.Clamp((int)(cb * diff + spec), 0, 255);
                        pColor[idx] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
                    }
                }
            }
        }
    }

    private void RasterizeCookie(int ssSide, float cx, float cy, float cz, float rad, float spin, ref int minX, ref int maxX, ref int minY, ref int maxY)
    {
        if (rad < 2f) return;
        int x0 = Math.Max(0, (int)MathF.Floor(cx - rad - 2));
        int x1 = Math.Min(ssSide - 1, (int)MathF.Ceiling(cx + rad + 2));
        int y0 = Math.Max(0, (int)MathF.Floor(cy - rad - 2));
        int y1 = Math.Min(ssSide - 1, (int)MathF.Ceiling(cy + rad + 2));
        minX = Math.Min(minX, x0); maxX = Math.Max(maxX, x1);
        minY = Math.Min(minY, y0); maxY = Math.Max(maxY, y1);

        float cs = MathF.Cos(spin), sn = MathF.Sin(spin);
        // 5 chocolate chip positions in normalized cookie disk space
        ReadOnlySpan<(float x, float y, float r)> chips = stackalloc (float, float, float)[]
        {
            (-0.42f, -0.32f, 0.18f), (0.36f, -0.36f, 0.17f), (0.04f, 0.06f, 0.19f),
            (-0.38f, 0.36f, 0.16f), (0.40f, 0.34f, 0.16f)
        };

        for (int y = y0; y <= y1; y++)
        {
            float dy = (y + 0.5f - cy) / rad;
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x + 0.5f - cx) / rad;
                float r2 = dx * dx + dy * dy;
                if (r2 > 1.0f) continue;

                float dz = MathF.Sqrt(MathF.Max(0f, 1f - r2));
                float z = cz + dz * 5.0f;
                int idx = y * ssSide + x;
                if (z <= _ssDepth[idx]) continue;
                _ssDepth[idx] = z;

                float rx = dx * cs - dy * sn;
                float ry = dx * sn + dy * cs;
                bool isChip = false;
                for (int k = 0; k < chips.Length; k++)
                {
                    float cdx = rx - chips[k].x, cdy = ry - chips[k].y;
                    if (cdx * cdx + cdy * cdy < chips[k].r * chips[k].r) { isChip = true; break; }
                }

                float ndl = MathF.Max(0f, dx * 0.3f - dy * 0.55f + dz * 0.78f);
                float shade = 0.68f + 0.36f * ndl;
                if (r2 > 0.78f) shade *= 0.80f; // crispy toasted biscuit rim

                int r, g, b;
                if (isChip) { r = (int)(74 * shade); g = (int)(44 * shade); b = (int)(28 * shade); }
                else { r = (int)(234 * shade); g = (int)(172 * shade); b = (int)(92 * shade); }
                _ssColor[idx] = unchecked((int)0xFF000000) | (Math.Clamp(r, 0, 255) << 16) | (Math.Clamp(g, 0, 255) << 8) | Math.Clamp(b, 0, 255);
            }
        }
    }

    private unsafe void CompositeToDib(IntPtr dibPixels, int side, int ss, int ssSide, int ssMinX, int ssMaxX, int ssMinY, int ssMaxY)
    {
        if (ssMinX > ssMaxX || ssMinY > ssMaxY) return;
        int dx0 = Math.Max(0, ssMinX / ss);
        int dy0 = Math.Max(0, ssMinY / ss);
        int dx1 = Math.Min(side - 1, ssMaxX / ss);
        int dy1 = Math.Min(side - 1, ssMaxY / ss);

        fixed (int* pSrc = _ssColor)
        {
            int* pDstBase = (int*)dibPixels;
            if (ss == 2)
            {
                for (int y = dy0; y <= dy1; y++)
                {
                    int* row0 = pSrc + (y * 2) * ssSide;
                    int* row1 = row0 + ssSide;
                    int* dst = pDstBase + y * side + dx0;
                    for (int x = dx0; x <= dx1; x++, dst++)
                    {
                        int sx = x * 2;
                        int c0 = row0[sx], c1 = row0[sx + 1], c2 = row1[sx], c3 = row1[sx + 1];
                        if ((c0 | c1 | c2 | c3) == 0) continue;

                        int a0 = (c0 >> 24) & 255, a1 = (c1 >> 24) & 255, a2 = (c2 >> 24) & 255, a3 = (c3 >> 24) & 255;
                        int sa = (a0 + a1 + a2 + a3 + 2) >> 2;
                        if (sa == 0) continue;

                        // Premultiplied average directly (since filled subpixels have a=255 and empty have 0)
                        int sr = (((c0 >> 16) & 255) + ((c1 >> 16) & 255) + ((c2 >> 16) & 255) + ((c3 >> 16) & 255) + 2) >> 2;
                        int sg = (((c0 >> 8) & 255) + ((c1 >> 8) & 255) + ((c2 >> 8) & 255) + ((c3 >> 8) & 255) + 2) >> 2;
                        int sb = ((c0 & 255) + (c1 & 255) + (c2 & 255) + (c3 & 255) + 2) >> 2;

                        if (sa >= 255)
                        {
                            *dst = unchecked((int)0xFF000000) | (sr << 16) | (sg << 8) | sb;
                        }
                        else
                        {
                            int bg = *dst;
                            if (bg == 0)
                                *dst = (sa << 24) | (sr << 16) | (sg << 8) | sb;
                            else
                            {
                                int isa = 255 - sa;
                                int da = Math.Min(255, sa + (((bg >> 24) & 255) * isa + 127) / 255);
                                int dr = Math.Min(255, sr + (((bg >> 16) & 255) * isa + 127) / 255);
                                int dg = Math.Min(255, sg + (((bg >> 8) & 255) * isa + 127) / 255);
                                int db = Math.Min(255, sb + ((bg & 255) * isa + 127) / 255);
                                *dst = (da << 24) | (dr << 16) | (dg << 8) | db;
                            }
                        }
                    }
                }
            }
            else
            {
                for (int y = dy0; y <= dy1; y++)
                {
                    int* src = pSrc + y * ssSide + dx0;
                    int* dst = pDstBase + y * side + dx0;
                    for (int x = dx0; x <= dx1; x++, src++, dst++)
                    {
                        int c = *src;
                        if (c != 0) *dst = c;
                    }
                }
            }
        }
    }


    private static SKColor Argb(int a, int r, int g, int b) =>
        new((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255), (byte)Math.Clamp(a, 0, 255));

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

    private static void DrawArc(SKCanvas g, SKRect rect, float startDeg, float sweepDeg, SKPaint paint)
    {
        using var path = new SKPath();
        path.AddArc(rect, startDeg, sweepDeg);
        g.DrawPath(path, paint);
    }

    private static void DrawPoly(SKCanvas g, SKPoint[] pts, SKPaint paint, bool close = false)
    {
        using var path = new SKPath();
        path.MoveTo(pts[0]);
        for (int i = 1; i < pts.Length; i++) path.LineTo(pts[i]);
        if (close) path.Close();
        g.DrawPath(path, paint);
    }

    // --- Dynamic Texture-Mapped Facial Expressions (matched to official Gugu character sheet!) ---
    private void UpdateFaceExpressionPatch(in BeanPosture p, double clock)
    {
        int laughQ = p.Laugh > 0.28 ? 1 : 0;
        int happyQ = p.Happy > 0.28 ? 1 : 0;
        int squeezeQ = p.Squeeze > 0.28 ? 1 : 0;
        int deadpanQ = p.Deadpan > 0.28 ? 1 : 0;
        int poutQ = p.Pout > 0.28 ? 1 : 0;
        int whimperQ = p.Whimper > 0.28 ? (1 + ((int)(clock * 8) & 3)) : 0;
        int dizzyQ = p.Dizzy > 0.28 ? (1 + ((int)(clock * 12) & 7)) : 0;
        int starryQ = p.Starry > 0.28 ? (1 + ((int)(clock * 8) & 3)) : 0;
        int eyeOpenQ = (int)Math.Round(BeanEase.Clamp01(p.EyeOpen) * 6.0);
        int mouthQ = (int)Math.Round(BeanEase.Clamp01(p.MouthOpen) * 4.0);
        int blushQ = p.Blush > 0.60 ? 1 : 0;

        int hash = laughQ | (happyQ << 1) | (squeezeQ << 2) | (deadpanQ << 3) | (poutQ << 4) |
                   (whimperQ << 5) | (dizzyQ << 8) | (starryQ << 12) | (eyeOpenQ << 15) | (mouthQ << 19) | (blushQ << 22);
        if (hash == _exprHash) return;
        _exprHash = hash;

        int texSize = _asset.TexSize;
        var baseSkin = _asset.GetSkinAlbedo(_loadedSkin);
        for (int y = 0; y < FacePatchH; y++)
            Array.Copy(baseSkin, (FacePatchY0 + y) * texSize + FacePatchX0, _faceBuf, y * FacePatchW, FacePatchW);

        bool needDraw = laughQ > 0 || happyQ > 0 || squeezeQ > 0 || deadpanQ > 0 || poutQ > 0 ||
                        whimperQ > 0 || dizzyQ > 0 || starryQ > 0 || eyeOpenQ < 5 || mouthQ > 0 || blushQ > 0;
        if (!needDraw)
        {
            for (int y = 0; y < FacePatchH; y++)
                Array.Copy(_faceBuf, y * FacePatchW, _workAlbedo, (FacePatchY0 + y) * texSize + FacePatchX0, FacePatchW);
            return;
        }

        void EraseEyeRegion(float cx, float cy, float rxEye, float ryEye, float maxYFrac = 1.0f)
        {
            int yMin = Math.Max(1, (int)MathF.Floor(cy - ryEye));
            int yMax = Math.Min(FacePatchH - 2, (int)MathF.Ceiling(cy - ryEye + ryEye * 2f * maxYFrac));
            int xMin = Math.Max(2, (int)MathF.Floor(cx - rxEye));
            int xMax = Math.Min(FacePatchW - 3, (int)MathF.Ceiling(cx + rxEye));

            for (int y = yMin; y <= yMax; y++)
            {
                float dy = (y - cy) / ryEye;
                if (dy * dy >= 1f) continue;
                int xSpan = (int)MathF.Ceiling(rxEye * MathF.Sqrt(1f - dy * dy));
                int xL = Math.Max(1, (int)MathF.Round(cx) - xSpan - 2);
                int xR = Math.Min(FacePatchW - 2, (int)MathF.Round(cx) + xSpan + 2);
                int cL = _faceBuf[y * FacePatchW + xL];
                int cR = _faceBuf[y * FacePatchW + xR];
                if (((cL >> 16) & 255) < 195) cL = cR;
                if (((cR >> 16) & 255) < 195) cR = cL;
                int rL = (cL >> 16) & 255, gL = (cL >> 8) & 255, bL = cL & 255;
                int rR = (cR >> 16) & 255, gR = (cR >> 8) & 255, bR = cR & 255;
                float denom = Math.Max(1f, xR - xL);

                for (int x = xMin; x <= xMax; x++)
                {
                    float dx = (x - cx) / rxEye;
                    float dist = MathF.Sqrt(dx * dx + dy * dy);
                    if (dist >= 1.0f) continue;
                    float alpha = dist < 0.84f ? 1f : (1f - dist) / 0.16f;
                    float t = Math.Clamp((x - xL) / denom, 0f, 1f);
                    float sr = rL + (rR - rL) * t;
                    float sg = gL + (gR - gL) * t;
                    float sb = bL + (bR - bL) * t;
                    int orig = _faceBuf[y * FacePatchW + x];
                    int nr = (int)MathF.Round(((orig >> 16) & 255) * (1f - alpha) + sr * alpha);
                    int ng = (int)MathF.Round(((orig >> 8) & 255) * (1f - alpha) + sg * alpha);
                    int nb = (int)MathF.Round((orig & 255) * (1f - alpha) + sb * alpha);
                    _faceBuf[y * FacePatchW + x] = unchecked((int)0xFF000000) | (nr << 16) | (ng << 8) | nb;
                }
            }
        }

        void EraseMouthRegion(float cx, float cy)
        {
            int yMin = Math.Max(2, (int)MathF.Floor(cy - 9f));
            int yMax = Math.Min(FacePatchH - 3, (int)MathF.Ceiling(cy + 9f));
            int xMin = Math.Max(2, (int)MathF.Floor(cx - 24f));
            int xMax = Math.Min(FacePatchW - 3, (int)MathF.Ceiling(cx + 24f));
            for (int x = xMin; x <= xMax; x++)
            {
                int cT = _faceBuf[(yMin - 1) * FacePatchW + x];
                int cB = _faceBuf[(yMax + 1) * FacePatchW + x];
                int rT = (cT >> 16) & 255, gT = (cT >> 8) & 255, bT = cT & 255;
                int rB = (cB >> 16) & 255, gB = (cB >> 8) & 255, bB = cB & 255;
                float denom = Math.Max(1f, yMax - yMin);
                for (int y = yMin; y <= yMax; y++)
                {
                    float dx = (x - cx) / 24f, dy = (y - cy) / 9f;
                    float dist = MathF.Sqrt(dx * dx + dy * dy);
                    if (dist >= 1.0f) continue;
                    float alpha = dist < 0.78f ? 1f : (1f - dist) / 0.22f;
                    float t = (y - yMin) / denom;
                    int orig = _faceBuf[y * FacePatchW + x];
                    int nr = (int)MathF.Round(((orig >> 16) & 255) * (1f - alpha) + (rT + (rB - rT) * t) * alpha);
                    int ng = (int)MathF.Round(((orig >> 8) & 255) * (1f - alpha) + (gT + (gB - gT) * t) * alpha);
                    int nb = (int)MathF.Round((orig & 255) * (1f - alpha) + (bT + (bB - bT) * t) * alpha);
                    _faceBuf[y * FacePatchW + x] = unchecked((int)0xFF000000) | (nr << 16) | (ng << 8) | nb;
                }
            }
        }

        float lx = EyeLX - FacePatchX0, ly = EyeLY - FacePatchY0;
        float rx = EyeRX - FacePatchX0, ry = EyeRY - FacePatchY0;
        float mx = MouthX - FacePatchX0, my = MouthY - FacePatchY0;

        bool eraseFullEyes = dizzyQ > 0 || poutQ > 0 || deadpanQ > 0 || laughQ > 0 || happyQ > 0 || squeezeQ > 0 ||
                             (eyeOpenQ < 5 && eyeOpenQ / 6.0f < 0.25f);
        bool eraseMouth = laughQ > 0 || squeezeQ > 0 || deadpanQ > 0 || poutQ > 0 || whimperQ > 0 || mouthQ > 0;

        if (eraseFullEyes)
        {
            EraseEyeRegion(lx, ly, 20.5f, 29.5f);
            EraseEyeRegion(rx, ry, 20.5f, 29.5f);
        }
        else if (eyeOpenQ < 5)
        {
            float closedFrac = 1f - eyeOpenQ / 6.0f;
            EraseEyeRegion(lx, ly, 20.5f, 29.5f, closedFrac);
            EraseEyeRegion(rx, ry, 20.5f, 29.5f, closedFrac);
        }
        if (deadpanQ > 0)
        {
            EraseEyeRegion(lx - 13f, ly + 36f, 22f, 14f);
            EraseEyeRegion(rx + 13f, ry + 36f, 22f, 14f);
        }
        if (eraseMouth)
            EraseMouthRegion(mx, my);

        Marshal.Copy(_faceBuf, 0, _faceBmp.GetPixels(), _faceBuf.Length);

        SKColor inkCol = Argb(255, 52, 26, 20);
        SKColor browCol = Argb(255, 62, 38, 30);

        void DrawSoftRadialBlush(float cx, float cy, float w, float h, SKColor centerCol)
        {
            using var shader = SKShader.CreateRadialGradient(
                new SKPoint(0f, 0f),
                1f,
                new[] { centerCol, centerCol.WithAlpha(0) },
                new[] { 0f, 1f },
                SKShaderTileMode.Clamp,
                SKMatrix.CreateScaleTranslation(Math.Max(1f, w * 0.5f), Math.Max(1f, h * 0.5f), cx, cy));
            using var paint = new SKPaint { IsAntialias = true, Shader = shader };
            _faceG.DrawOval(SKRect.Create(cx - w * 0.5f, cy - h * 0.5f, w, h), paint);
        }

        // --- 1. Angry Pouting Pout ---
        if (poutQ > 0)
        {
            DrawSoftRadialBlush(lx - 11f, ly + 35f, 54f, 40f, Argb(165, 246, 118, 112));
            DrawSoftRadialBlush(rx + 11f, ry + 35f, 54f, 40f, Argb(165, 246, 118, 112));

            void DrawGlareEye(float ex, float ey, int side)
            {
                using var scl = Fill(Argb(255, 248, 246, 244));
                var eyeRect = SKRect.Create(ex - 16f, ey - 8f, 32f, 22f);
                _faceG.DrawOval(eyeRect, scl);

                using var irisBr = Fill(Argb(255, 66, 56, 58));
                using var pupilBr = Fill(Argb(255, 34, 24, 24));
                _faceG.DrawOval(SKRect.Create(ex - 9.5f, ey - 7f, 19f, 19f), irisBr);
                _faceG.DrawOval(SKRect.Create(ex - 5.5f, ey - 3f, 11f, 11f), pupilBr);
                using var hiBr = Fill(SKColors.White);
                _faceG.DrawOval(SKRect.Create(ex - 5f, ey - 4.5f, 4.5f, 4.5f), hiBr);

                int skinPx = _faceBuf[Math.Clamp((int)(ey - 16), 0, FacePatchH - 1) * FacePatchW + Math.Clamp((int)mx, 0, FacePatchW - 1)];
                using var lidBr = Fill(Argb(255, (skinPx >> 16) & 255, (skinPx >> 8) & 255, skinPx & 255));
                float yOut = ey - 10f, yIn = ey - 1f;
                SKPoint[] lidPoly = side < 0
                    ? new[] { new SKPoint(ex - 19f, ey - 24f), new SKPoint(ex + 19f, ey - 24f), new SKPoint(ex + 19f, yIn), new SKPoint(ex - 19f, yOut) }
                    : new[] { new SKPoint(ex - 19f, ey - 24f), new SKPoint(ex + 19f, ey - 24f), new SKPoint(ex + 19f, yOut), new SKPoint(ex - 19f, yIn) };
                DrawPoly(_faceG, lidPoly, lidBr, close: true);

                using var lashPen = Stroke(inkCol, 5.4f, SKStrokeCap.Round);
                if (side < 0) _faceG.DrawLine(ex - 16f, yOut, ex + 16f, yIn, lashPen);
                else _faceG.DrawLine(ex - 16f, yIn, ex + 16f, yOut, lashPen);

                using var rimPen = Stroke(Argb(145, 78, 52, 46), 1.8f);
                DrawArc(_faceG, eyeRect, 15f, 150f, rimPen);

                using var browPen = Stroke(browCol, 4.8f, SKStrokeCap.Round);
                if (side < 0) _faceG.DrawLine(ex - 14f, ey - 21f, ex + 15f, ey - 11f, browPen);
                else _faceG.DrawLine(ex - 15f, ey - 11f, ex + 14f, ey - 21f, browPen);
            }
            DrawGlareEye(lx, ly + 4f, -1);
            DrawGlareEye(rx, ry + 4f, 1);

            using var poutPen = Stroke(inkCol, 3.8f, SKStrokeCap.Round);
            DrawArc(_faceG, SKRect.Create(mx - 18f, my - 9f, 13f, 18f), -62f, 124f, poutPen);
            DrawArc(_faceG, SKRect.Create(mx + 5f, my - 9f, 13f, 18f), 118f, 124f, poutPen);
            _faceG.DrawLine(mx - 4f, my, mx + 4f, my, poutPen);
        }
        // --- 2. Teary-Eyed Whimpering ---
        else if (whimperQ > 0)
        {
            DrawSoftRadialBlush(lx - 6f, ly + 33f, 48f, 30f, Argb(115, 248, 124, 122));
            DrawSoftRadialBlush(rx + 6f, ry + 33f, 48f, 30f, Argb(115, 248, 124, 122));
            DrawSoftRadialBlush(mx, ly + 26f, 52f, 20f, Argb(62, 248, 136, 132));

            using var browPen = Stroke(browCol, 4.5f, SKStrokeCap.Round);
            _faceG.DrawLine(lx - 15f, ly - 15f, lx + 12f, ly - 25f, browPen);
            _faceG.DrawLine(rx - 12f, ry - 25f, rx + 15f, ry - 15f, browPen);

            float wobble = MathF.Sin((float)(clock * 11.0)) * 1.4f;
            void DrawTearyEye(float ex, float ey, int side)
            {
                using var poolPath = new SKPath();
                poolPath.AddArc(SKRect.Create(ex - 14.5f, ey - 22f, 29f, 46f), 12f, 156f);
                poolPath.Close();
                using var poolShader = SKShader.CreateLinearGradient(
                    new SKPoint(ex, ey + 2f), new SKPoint(ex, ey + 26f),
                    new[] { Argb(175, 198, 238, 255), Argb(240, 242, 252, 255) },
                    SKShaderTileMode.Clamp);
                using var poolBr = new SKPaint { IsAntialias = true, Shader = poolShader };
                _faceG.DrawPath(poolPath, poolBr);

                using var sparkleBr = Fill(Argb(245, 255, 255, 255));
                _faceG.DrawOval(SKRect.Create(ex - 9f, ey - 14f, 8.5f, 8.5f), sparkleBr);
                _faceG.DrawOval(SKRect.Create(ex + 2f + wobble * 0.4f, ey + 8f, 6.5f, 5.0f), sparkleBr);
                _faceG.DrawOval(SKRect.Create(ex - 8f - wobble * 0.3f, ey + 11f, 5.0f, 4.0f), sparkleBr);

                float tx = ex + side * 11f;
                float ty = ey + 24f + MathF.Abs(wobble) * 1.6f;
                using var dropPath = new SKPath();
                dropPath.MoveTo(tx, ty - 7f);
                dropPath.CubicTo(tx + 6.5f, ty + 1f, tx + 6f, ty + 9f, tx, ty + 9f);
                dropPath.CubicTo(tx - 6f, ty + 9f, tx - 6.5f, ty + 1f, tx, ty - 7f);
                dropPath.Close();
                using var dropFill = Fill(Argb(210, 178, 232, 255));
                using var dropRim = Stroke(Argb(225, 255, 255, 255), 1.6f);
                _faceG.DrawPath(dropPath, dropFill);
                _faceG.DrawPath(dropPath, dropRim);
                _faceG.DrawOval(SKRect.Create(tx - 2.2f, ty + 0.5f, 3.2f, 3.2f), sparkleBr);
            }
            DrawTearyEye(lx, ly, -1);
            DrawTearyEye(rx, ry, 1);

            using var mp = new SKPath();
            float mw = 13f, dy = wobble * 0.45f;
            mp.MoveTo(mx - mw, my + 4f + dy);
            mp.CubicTo(mx - 5f, my - 5f - dy, mx + 5f, my - 5f + dy, mx + mw, my + 4f - dy);
            mp.CubicTo(mx + 5f, my + 2f, mx - 5f, my + 2f, mx - mw, my + 4f + dy);
            mp.Close();
            using var mFill = Fill(Argb(255, 224, 118, 124));
            using var mRim = Stroke(inkCol, 3.0f, SKStrokeCap.Round, SKStrokeJoin.Round);
            _faceG.DrawPath(mp, mFill);
            _faceG.DrawPath(mp, mRim);
        }
        // --- 3. Comical Deadpan Dots ---
        else if (deadpanQ > 0)
        {
            using var dotBr = Fill(Argb(255, 34, 22, 20));
            _faceG.DrawOval(SKRect.Create(lx - 12.5f, ly - 8.5f, 25f, 25f), dotBr);
            _faceG.DrawOval(SKRect.Create(rx - 12.5f, ry - 8.5f, 25f, 25f), dotBr);

            using var mouthPen = Stroke(inkCol, 4.4f, SKStrokeCap.Round);
            _faceG.DrawLine(mx - 12f, my - 1f, mx + 12f, my - 1f, mouthPen);
        }
        // --- 4. Dizzy Spirals (@ @) ---
        else if (dizzyQ > 0)
        {
            using var pen = Stroke(inkCol, 5.2f, SKStrokeCap.Round, SKStrokeJoin.Round);
            DrawSpiral(_faceG, pen, lx, ly + 2f, (float)(clock * 7.5));
            DrawSpiral(_faceG, pen, rx, ry + 2f, (float)(-clock * 7.5));
        }
        // --- 5. Legendary '><' Tight-Shut Eyes + Cat Smile 'ω' ---
        else if (squeezeQ > 0)
        {
            if (blushQ > 0)
            {
                DrawSoftRadialBlush(lx - 10f, ly + 33f, 40f, 24f, Argb(88, 250, 128, 124));
                DrawSoftRadialBlush(rx + 10f, ry + 33f, 40f, 24f, Argb(88, 250, 128, 124));
            }
            using var pen = Stroke(inkCol, 7.2f, SKStrokeCap.Round, SKStrokeJoin.Round);
            DrawPoly(_faceG, new[] { new SKPoint(lx - 12f, ly - 10f), new SKPoint(lx + 11f, ly + 1f), new SKPoint(lx - 12f, ly + 12f) }, pen);
            DrawPoly(_faceG, new[] { new SKPoint(rx + 12f, ry - 10f), new SKPoint(rx - 11f, ry + 1f), new SKPoint(rx + 12f, ry + 12f) }, pen);

            using var catPen = Stroke(inkCol, 4.2f, SKStrokeCap.Round);
            DrawArc(_faceG, SKRect.Create(mx - 15f, my - 9f, 15f, 13f), 8f, 168f, catPen);
            DrawArc(_faceG, SKRect.Create(mx, my - 9f, 15f, 13f), 4f, 168f, catPen);
        }
        // --- 6. Joyful Beaming Laugh ---
        else if (laughQ > 0)
        {
            DrawSoftRadialBlush(lx - 10f, ly + 33f, 44f, 26f, Argb(118, 252, 126, 124));
            DrawSoftRadialBlush(rx + 10f, ry + 33f, 44f, 26f, Argb(118, 252, 126, 124));
            using var slashPen = Stroke(Argb(165, 232, 92, 96), 2.1f, SKStrokeCap.Round);
            for (int k = -1; k <= 1; k++)
            {
                _faceG.DrawLine(lx - 10f + k * 7f, ly + 29f, lx - 14f + k * 7f, ly + 38f, slashPen);
                _faceG.DrawLine(rx + 10f + k * 7f, ry + 29f, rx + 6f + k * 7f, ry + 38f, slashPen);
            }

            using var pen = Stroke(inkCol, 7.6f, SKStrokeCap.Round);
            DrawArc(_faceG, SKRect.Create(lx - 16f, ly - 5f, 32f, 26f), 195f, 150f, pen);
            DrawArc(_faceG, SKRect.Create(rx - 16f, ry - 5f, 32f, 26f), 195f, 150f, pen);

            using var dPath = new SKPath();
            float mw = 15.5f, mh = 18.5f;
            dPath.MoveTo(mx - mw, my - 8f);
            dPath.LineTo(mx + mw, my - 8f);
            dPath.ArcTo(SKRect.Create(mx - mw, my - 8f - mh * 0.45f, mw * 2f, mh * 1.45f), 0f, 180f, false);
            dPath.Close();
            using var mFill = Fill(Argb(255, 218, 92, 102));
            using var tFill = Fill(Argb(255, 255, 166, 174));
            using var mRim = Stroke(inkCol, 3.0f, SKStrokeCap.Round, SKStrokeJoin.Round);
            _faceG.DrawPath(dPath, mFill);
            _faceG.Save();
            _faceG.ClipPath(dPath);
            _faceG.DrawOval(SKRect.Create(mx - 11f, my - 1f, 22f, 14f), tFill);
            _faceG.Restore();
            _faceG.DrawPath(dPath, mRim);
        }
        // --- 7. Soft Happy Eyes (◠ ◠) ---
        else if (happyQ > 0)
        {
            if (blushQ > 0)
            {
                DrawSoftRadialBlush(lx - 10f, ly + 33f, 40f, 24f, Argb(95, 250, 126, 122));
                DrawSoftRadialBlush(rx + 10f, ry + 33f, 40f, 24f, Argb(95, 250, 126, 122));
            }
            using var pen = Stroke(inkCol, 7.2f, SKStrokeCap.Round);
            DrawArc(_faceG, SKRect.Create(lx - 15f, ly - 5f, 30f, 26f), 195f, 150f, pen);
            DrawArc(_faceG, SKRect.Create(rx - 15f, ry - 5f, 30f, 26f), 195f, 150f, pen);
        }
        // --- 8. Blink / Sleep (◡ ◡) ---
        else if (eyeOpenQ < 5)
        {
            float openFrac = eyeOpenQ / 6.0f;
            if (openFrac < 0.25f)
            {
                using var pen = Stroke(inkCol, 6.4f, SKStrokeCap.Round);
                DrawArc(_faceG, SKRect.Create(lx - 14f, ly - 4f, 28f, 22f), 18f, 144f, pen);
                DrawArc(_faceG, SKRect.Create(rx - 14f, ry - 4f, 28f, 22f), 18f, 144f, pen);
            }
            else
            {
                float lidY = ly - 29f + (1f - openFrac) * 56f;
                using var pen = Stroke(inkCol, 5.2f, SKStrokeCap.Round);
                _faceG.DrawLine(lx - 15f, lidY, lx + 15f, lidY, pen);
                _faceG.DrawLine(rx - 15f, lidY, rx + 15f, lidY, pen);
            }
        }
        // --- 9. Starry AI Working Eyes (✨) ---
        else if (starryQ > 0)
        {
            float pulse = 0.88f + 0.18f * MathF.Sin((float)(clock * 9.0));
            DrawSparkle(_faceG, lx + 1f, ly + 2f, 11.5f * pulse);
            DrawSparkle(_faceG, rx + 1f, ry + 2f, 11.5f * pulse);
        }
        else if (blushQ > 0)
        {
            DrawSoftRadialBlush(lx - 10f, ly + 33f, 40f, 24f, Argb(80, 250, 126, 122));
            DrawSoftRadialBlush(rx + 10f, ry + 33f, 40f, 24f, Argb(80, 250, 126, 122));
        }

        if (mouthQ > 0 && laughQ == 0 && squeezeQ == 0 && deadpanQ == 0 && poutQ == 0 && whimperQ == 0)
        {
            float mFrac = mouthQ / 4.0f;
            float mw = 14f + 9f * mFrac;
            float mh = 10f + 10f * mFrac;
            using var mouthFill = Fill(Argb(255, 226, 100, 112));
            using var tongueBr = Fill(Argb(255, 248, 152, 158));
            using var mouthRim = Stroke(inkCol, 3.2f);
            var mr = SKRect.Create(mx - mw * 0.5f, my - mh * 0.45f, mw, mh);
            _faceG.DrawOval(mr, mouthFill);
            _faceG.DrawOval(SKRect.Create(mr.Left + mw * 0.22f, mr.Top + mh * 0.46f, mw * 0.56f, mh * 0.46f), tongueBr);
            _faceG.DrawOval(mr, mouthRim);
        }

        _faceG.Flush();
        Marshal.Copy(_faceBmp.GetPixels(), _faceBuf, 0, _faceBuf.Length);

        for (int y = 0; y < FacePatchH; y++)
            Array.Copy(_faceBuf, y * FacePatchW, _workAlbedo, (FacePatchY0 + y) * texSize + FacePatchX0, FacePatchW);
    }

    private static void DrawSpiral(SKCanvas g, SKPaint pen, float cx, float cy, float phase)
    {
        using var path = new SKPath();
        for (int i = 0; i < 28; i++)
        {
            float u = i / 27f;
            float ang = phase + u * 13.5f;
            float r = 1.8f + u * 13.5f;
            float px = cx + MathF.Cos(ang) * r;
            float py = cy + MathF.Sin(ang) * r;
            if (i == 0) path.MoveTo(px, py);
            else path.LineTo(px, py);
        }
        g.DrawPath(path, pen);
    }

    private static void DrawSparkle(SKCanvas g, float cx, float cy, float r)
    {
        float inner = r * 0.30f;
        SKPoint[] pts =
        {
            new(cx, cy - r), new(cx + inner, cy - inner),
            new(cx + r, cy), new(cx + inner, cy + inner),
            new(cx, cy + r), new(cx - inner, cy + inner),
            new(cx - r, cy), new(cx - inner, cy - inner)
        };
        using var br = Fill(Argb(255, 255, 242, 168));
        DrawPoly(g, pts, br, close: true);
        using var core = Fill(SKColors.White);
        g.DrawOval(SKRect.Create(cx - inner * 0.7f, cy - inner * 0.7f, inner * 1.4f, inner * 1.4f), core);
    }
}