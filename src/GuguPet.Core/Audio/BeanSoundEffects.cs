namespace GuguPet.CursorPet;

/// <summary>
/// Pure-C# cross-platform procedural PCM16 WAV penguin sound synthesizer (zero external files).
/// </summary>
public static class BeanSoundEffects
{
    private const int SampleRate = 22050;

    public static Dictionary<string, byte[]> BuildProceduralFallbackClips()
    {
        var raw = BuildProceduralClipsByLegacyName();
        return new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["guga_call"] = raw["guga"],
            ["click_pat"] = raw["pat"],
            ["click_tap"] = raw["tap"],
            ["click_both"] = raw["both"],
            ["drag_cookie"] = raw["cookie"],
            ["pet_drag"] = raw["pickup"],
            ["roll"] = raw["roll"],
            ["head_pat"] = raw["happy"],
            ["belly_poke"] = raw["poke"],
            ["jump"] = raw["jump"],
            ["land"] = raw["land"],
            ["angry_pout"] = raw["pout"],
            ["stretch_yawn"] = raw["stretch"],
            ["task_complete"] = raw["happy"],
            ["task_waiting"] = raw["waiting"],
            ["task_interrupted"] = raw["interrupted"],
            ["task_failed"] = raw["failed"],
            ["pomodoro_done"] = raw["pomodoro"],
            ["dizzy"] = raw["dizzy"],
            ["cookie_eat"] = raw["cookie"],
            ["music_guitar"] = raw["guitar"],
            ["music_drums"] = raw["drums"]
        };
    }

    private static Dictionary<string, byte[]> BuildProceduralClipsByLegacyName()
    {
        var clips = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        clips["guga"] = Synthesize(0.32, (t, dur) =>
        {
            double s1 = t < 0.13 ? Env(t, 0.015, 0.13) * Chirp(t, 520, 680, 0.13) : 0;
            double t2 = t - 0.145;
            double s2 = t2 >= 0 && t2 < 0.165 ? Env(t2, 0.012, 0.165) * Chirp(t2, 640, 880, 0.165) : 0;
            return (s1 * 0.72 + s2 * 0.85) * 0.48;
        });

        clips["pat"] = Synthesize(0.095, (t, dur) =>
        {
            double e = Math.Exp(-t * 42.0) * Math.Min(1.0, t / 0.004);
            double freq = 260 + 190 * Math.Exp(-t * 35.0);
            return e * (Math.Sin(2 * Math.PI * freq * t) * 0.75 + Math.Sin(4 * Math.PI * freq * t) * 0.25) * 0.55;
        });

        clips["tap"] = Synthesize(0.095, (t, dur) =>
        {
            double e = Math.Exp(-t * 44.0) * Math.Min(1.0, t / 0.004);
            double freq = 340 + 230 * Math.Exp(-t * 38.0);
            return e * (Math.Sin(2 * Math.PI * freq * t) * 0.75 + Math.Sin(4 * Math.PI * freq * t) * 0.25) * 0.52;
        });

        clips["both"] = Synthesize(0.14, (t, dur) =>
        {
            double e1 = Math.Exp(-t * 34.0) * Math.Min(1.0, t / 0.004);
            double t2 = t - 0.032;
            double e2 = t2 > 0 ? Math.Exp(-t2 * 30.0) * Math.Min(1.0, t2 / 0.004) : 0;
            double w1 = Math.Sin(2 * Math.PI * (320 + 180 * Math.Exp(-t * 30)) * t);
            double w2 = t2 > 0 ? Math.Sin(2 * Math.PI * (480 + 200 * Math.Exp(-t2 * 28)) * t2) : 0;
            return (e1 * w1 * 0.55 + e2 * w2 * 0.65) * 0.52;
        });

        clips["roll"] = Synthesize(0.24, (t, dur) =>
        {
            double u = t / dur;
            double e = Math.Sin(u * Math.PI);
            double freq = 290 + 260 * Math.Sin(u * Math.PI);
            return e * e * Math.Sin(2 * Math.PI * freq * t) * 0.34;
        });

        clips["happy"] = Synthesize(0.30, (t, dur) =>
        {
            double n1 = t < 0.11 ? Env(t, 0.01, 0.11) * Math.Sin(2 * Math.PI * 659.25 * t) : 0;
            double t2 = t - 0.085;
            double n2 = t2 >= 0 && t2 < 0.11 ? Env(t2, 0.01, 0.11) * Math.Sin(2 * Math.PI * 783.99 * t2) : 0;
            double t3 = t - 0.17;
            double n3 = t3 >= 0 && t3 < 0.13 ? Env(t3, 0.01, 0.13) * Math.Sin(2 * Math.PI * 1046.5 * t3) : 0;
            return (n1 + n2 + n3) * 0.34;
        });

        clips["dizzy"] = Synthesize(0.38, (t, dur) =>
        {
            double u = t / dur;
            double e = Env(t, 0.015, dur);
            double wobble = 540 - 260 * u + Math.Sin(t * 48.0) * 55.0;
            return e * Math.Sin(2 * Math.PI * wobble * t) * 0.38;
        });

        clips["cookie"] = Synthesize(0.11, (t, dur) =>
        {
            double e = Math.Exp(-t * 36.0) * Math.Min(1.0, t / 0.005);
            double freq = 420 + 360 * (t / dur);
            return e * Math.Sin(2 * Math.PI * freq * t) * 0.36;
        });

        clips["pomodoro"] = Synthesize(0.56, (t, dur) =>
        {
            double n1 = t < 0.24 ? Math.Exp(-t * 9.0) * Math.Min(1.0, t / 0.008) * (Math.Sin(2 * Math.PI * 880.0 * t) * 0.72 + Math.Sin(2 * Math.PI * 1760.0 * t) * 0.28) : 0;
            double t2 = t - 0.16;
            double n2 = t2 >= 0 ? Math.Exp(-t2 * 7.0) * Math.Min(1.0, t2 / 0.008) * (Math.Sin(2 * Math.PI * 1174.66 * t2) * 0.72 + Math.Sin(2 * Math.PI * 2349.32 * t2) * 0.28) : 0;
            return (n1 + n2) * 0.42;
        });

        clips["pickup"] = Synthesize(0.13, (t, dur) =>
        {
            double e = Env(t, 0.008, dur);
            return e * Chirp(t, 290, 540, dur) * 0.38;
        });

        clips["jump"] = Synthesize(0.155, (t, dur) =>
        {
            double e = Env(t, 0.008, dur);
            return e * Chirp(t, 310, 680, dur) * 0.35;
        });

        clips["land"] = Synthesize(0.095, (t, dur) =>
        {
            double e = Math.Exp(-t * 36.0) * Math.Min(1.0, t / 0.004);
            double freq = 220 - 105 * (t / dur);
            return e * (Math.Sin(2 * Math.PI * freq * t) * 0.82 + Math.Sin(4 * Math.PI * freq * t) * 0.18) * 0.44;
        });

        clips["poke"] = Synthesize(0.175, (t, dur) =>
        {
            double u = t / dur;
            double e = Env(t, 0.008, dur);
            double freq = 420 + 190 * Math.Sin(u * Math.PI) + 45 * Math.Sin(u * Math.PI * 3.0);
            return e * (Math.Sin(2 * Math.PI * freq * t) * 0.78 + Math.Sin(4 * Math.PI * freq * t) * 0.22) * 0.36;
        });

        clips["pout"] = Synthesize(0.21, (t, dur) =>
        {
            double s1 = t < 0.095 ? Env(t, 0.008, 0.095) * Chirp(t, 310, 220, 0.095) : 0;
            double t2 = t - 0.105;
            double s2 = t2 >= 0 && t2 < 0.10 ? Env(t2, 0.008, 0.10) * Chirp(t2, 260, 185, 0.10) : 0;
            return (s1 + s2) * 0.36;
        });

        clips["stretch"] = Synthesize(0.32, (t, dur) =>
        {
            double u = t / dur;
            double e = Math.Sin(u * Math.PI);
            double freq = 330 + 170 * Math.Sin(u * Math.PI);
            return e * e * (Math.Sin(2 * Math.PI * freq * t) * 0.8 + Math.Sin(4 * Math.PI * freq * t) * 0.2) * 0.28;
        });

        clips["waiting"] = Synthesize(0.28, (t, dur) =>
        {
            double n1 = t < 0.13 ? Env(t, 0.01, 0.13) * Math.Sin(2 * Math.PI * 523.25 * t) : 0;
            double t2 = t - 0.11;
            double n2 = t2 >= 0 && t2 < 0.17 ? Env(t2, 0.01, 0.17) * Math.Sin(2 * Math.PI * 659.25 * t2) : 0;
            return (n1 + n2) * 0.30;
        });

        clips["interrupted"] = Synthesize(0.25, (t, dur) =>
        {
            double n1 = t < 0.12 ? Env(t, 0.01, 0.12) * Math.Sin(2 * Math.PI * 587.33 * t) : 0;
            double t2 = t - 0.10;
            double n2 = t2 >= 0 && t2 < 0.15 ? Env(t2, 0.01, 0.15) * Math.Sin(2 * Math.PI * 493.88 * t2) : 0;
            return (n1 + n2) * 0.28;
        });

        clips["failed"] = Synthesize(0.32, (t, dur) =>
        {
            double n1 = t < 0.15 ? Env(t, 0.01, 0.15) * Math.Sin(2 * Math.PI * 523.25 * t) : 0;
            double t2 = t - 0.13;
            double n2 = t2 >= 0 && t2 < 0.19 ? Env(t2, 0.01, 0.19) * Math.Sin(2 * Math.PI * 392.00 * t2) : 0;
            return (n1 + n2) * 0.30;
        });

        clips["guitar"] = Synthesize(0.34, (t, dur) =>
        {
            double n1 = Math.Exp(-t * 10.0) * Math.Min(1.0, t / 0.004) * (Math.Sin(2 * Math.PI * 261.63 * t) * 0.7 + Math.Sin(4 * Math.PI * 261.63 * t) * 0.3);
            double t2 = t - 0.032;
            double n2 = t2 > 0 ? Math.Exp(-t2 * 10.5) * Math.Min(1.0, t2 / 0.004) * (Math.Sin(2 * Math.PI * 329.63 * t2) * 0.7 + Math.Sin(4 * Math.PI * 329.63 * t2) * 0.3) : 0;
            double t3 = t - 0.064;
            double n3 = t3 > 0 ? Math.Exp(-t3 * 11.0) * Math.Min(1.0, t3 / 0.004) * (Math.Sin(2 * Math.PI * 392.00 * t3) * 0.7 + Math.Sin(4 * Math.PI * 392.00 * t3) * 0.3) : 0;
            return (n1 * 0.42 + n2 * 0.38 + n3 * 0.38) * 0.36;
        });

        clips["drums"] = Synthesize(0.24, (t, dur) =>
        {
            double e1 = Math.Exp(-t * 28.0) * Math.Min(1.0, t / 0.003);
            double f1 = 135 + 75 * Math.Exp(-t * 32.0);
            double b1 = e1 * Math.Sin(2 * Math.PI * f1 * t);
            double t2 = t - 0.11;
            double b2 = 0;
            if (t2 > 0)
            {
                double e2 = Math.Exp(-t2 * 30.0) * Math.Min(1.0, t2 / 0.003);
                double f2 = 180 + 95 * Math.Exp(-t2 * 36.0);
                b2 = e2 * Math.Sin(2 * Math.PI * f2 * t2);
            }
            return (b1 * 0.55 + b2 * 0.55) * 0.45;
        });
        return clips;
    }

    private static double Env(double t, double attack, double dur)
    {
        if (t < 0 || t >= dur) return 0;
        double a = t < attack ? t / attack : 1.0;
        double r = (dur - t) / Math.Max(0.01, dur - attack);
        return a * Math.Pow(Math.Clamp(r, 0, 1), 1.35);
    }

    private static double Chirp(double t, double f0, double f1, double dur)
    {
        double u = Math.Clamp(t / dur, 0, 1);
        double phase = 2.0 * Math.PI * (f0 * t + 0.5 * (f1 - f0) * t * u);
        return Math.Sin(phase) * 0.78 + Math.Sin(phase * 2.0) * 0.22;
    }

    private static byte[] Synthesize(double seconds, Func<double, double, double> fn)
    {
        int sampleCount = Math.Max(64, (int)(SampleRate * seconds));
        int dataBytes = sampleCount * 2;
        byte[] wav = new byte[44 + dataBytes];

        WriteAscii(wav, 0, "RIFF");
        WriteInt32(wav, 4, 36 + dataBytes);
        WriteAscii(wav, 8, "WAVE");
        WriteAscii(wav, 12, "fmt ");
        WriteInt32(wav, 16, 16);
        WriteInt16(wav, 20, 1);
        WriteInt16(wav, 22, 1);
        WriteInt32(wav, 24, SampleRate);
        WriteInt32(wav, 28, SampleRate * 2);
        WriteInt16(wav, 32, 2);
        WriteInt16(wav, 34, 16);
        WriteAscii(wav, 36, "data");
        WriteInt32(wav, 40, dataBytes);

        for (int i = 0; i < sampleCount; i++)
        {
            double t = i / (double)SampleRate;
            double v = Math.Clamp(fn(t, seconds), -0.98, 0.98);
            short pcm = (short)Math.Round(v * 32000.0);
            int off = 44 + i * 2;
            wav[off] = (byte)(pcm & 0xff);
            wav[off + 1] = (byte)((pcm >> 8) & 0xff);
        }
        return wav;
    }

    private static void WriteAscii(byte[] b, int off, string s)
    {
        for (int i = 0; i < s.Length; i++) b[off + i] = (byte)s[i];
    }

    private static void WriteInt32(byte[] b, int off, int v)
    {
        b[off] = (byte)(v & 0xff);
        b[off + 1] = (byte)((v >> 8) & 0xff);
        b[off + 2] = (byte)((v >> 16) & 0xff);
        b[off + 3] = (byte)((v >> 24) & 0xff);
    }

    private static void WriteInt16(byte[] b, int off, short v)
    {
        b[off] = (byte)(v & 0xff);
        b[off + 1] = (byte)((v >> 8) & 0xff);
    }
}
